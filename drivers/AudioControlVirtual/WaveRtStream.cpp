#include "Driver.h"

bool ValidFormat(PKSDATAFORMAT format, bool capture) {
    if (!format || format->FormatSize != sizeof(KSDATAFORMAT_WAVEFORMATEXTENSIBLE) ||
        format->Flags || format->Reserved ||
        !IsEqualGUIDAligned(format->MajorFormat, KSDATAFORMAT_TYPE_AUDIO) ||
        !IsEqualGUIDAligned(format->SubFormat, KSDATAFORMAT_SUBTYPE_PCM) ||
        !IsEqualGUIDAligned(format->Specifier, KSDATAFORMAT_SPECIFIER_WAVEFORMATEX)) return false;
    const auto& wave = reinterpret_cast<PKSDATAFORMAT_WAVEFORMATEXTENSIBLE>(format)->WaveFormatExt;
    const USHORT channels = capture ? 1 : 2;
    return wave.Format.wFormatTag == WAVE_FORMAT_EXTENSIBLE &&
        wave.Format.cbSize == sizeof(WAVEFORMATEXTENSIBLE) - sizeof(WAVEFORMATEX) &&
        wave.Format.nChannels == channels && wave.Format.nSamplesPerSec == 48000 &&
        wave.Format.wBitsPerSample == 16 && wave.Samples.wValidBitsPerSample == 16 &&
        wave.Format.nBlockAlign == channels * 2 && wave.Format.nAvgBytesPerSec == 48000u * channels * 2 &&
        (!format->SampleSize || format->SampleSize == channels * 2u) &&
        wave.dwChannelMask == ULONG(capture ? KSAUDIO_SPEAKER_MONO : KSAUDIO_SPEAKER_STEREO) &&
        IsEqualGUIDAligned(wave.SubFormat, KSDATAFORMAT_SUBTYPE_PCM);
}

class Stream;
static Stream* ActiveStreams[2];
class Stream final : public IMiniportWaveRTStreamNotification,
                     public IMiniportWaveRTInputStream, public IMiniportWaveRTOutputStream {
    LONG refs = 1;
    PPORTWAVERTSTREAM port;
    const bool capture;
    const ULONG packetBytes;
    PMDL mdl = nullptr;
    uint8_t* buffer = nullptr;
    ULONG size = 0, allocated = 0, packets = 0;
    PKEVENT events[4]{};
    KTIMER timer{};
    KDPC dpc{};
    KSSTATE state = KSSTATE_STOP;
    bool ticking = false, notificationMode = false, eos = false;
    uint64_t epoch = 0, basePackets = 0, completed = 0, readPackets = 0, packetQpc = 0;
    uint64_t qpcFrequency = 0;

    _Function_class_(KDEFERRED_ROUTINE)
    _IRQL_requires_(DISPATCH_LEVEL)
    static void Tick(PKDPC, PVOID context, PVOID, PVOID) {
        auto self = static_cast<Stream*>(context);
        KeAcquireSpinLockAtDpcLevel(&Gate);
        self->Advance();
        KeReleaseSpinLockFromDpcLevel(&Gate);
    }
    void Advance() {
        if (state != KSSTATE_RUN || !ticking || !buffer || !packets) return;
        ULONG64 qpc;
        const uint64_t now = KeQueryInterruptTimePrecise(&qpc);
        if (now < epoch) {
            if (capture) Ring.Invalidate();
            return;
        }
        const uint64_t elapsed = now - epoch;
        const uint64_t due = basePackets + elapsed / ac::Period;
        if (due <= completed) return;
        const uint64_t missed = due - completed - 1;
        if (capture) {
            Ring.SetRunning(Started && Powered && !Quiescing);
            if (missed) RtlZeroMemory(buffer, size);
            Ring.Capture(buffer + ((due - 1) % packets) * packetBytes, now, missed);
            CapturePosition = due * ac::Frames;
        }
        // Render data is consumed by advancing the clock. It is never read by the miniport.
        const uint64_t delta = elapsed % ac::Period + ac::Period;
        const uint64_t ticks = delta * (qpcFrequency / 10000000) + delta * (qpcFrequency % 10000000) / 10000000;
        packetQpc = qpc >= ticks ? qpc - ticks : 0;
        completed = due;
        for (auto event : events) if (event) KeSetEvent(event, IO_NO_INCREMENT, FALSE);
    }
    void StopTimer() {
        ticking = false;
        KeCancelTimer(&timer);
        KeRemoveQueueDpc(&dpc);
    }
    NTSTATUS Allocate(ULONG count, ULONG requested, bool notify, PMDL* output, ULONG* actual,
                      ULONG* offset, MEMORY_CACHING_TYPE* cache) {
        *output = nullptr; *actual = *offset = 0; *cache = MmCached;
        if (!requested || count < 1 || count > (notify ? 2u : 4u) || requested > packetBytes * count)
            return STATUS_INVALID_PARAMETER;
        const ULONG actualBytes = packetBytes * count;
        ULONG rounded = ROUND_TO_PAGES(actualBytes);
        PHYSICAL_ADDRESS high;
        high.QuadPart = MAXLONGLONG;
        auto pages = port->AllocatePagesForMdl(high, rounded);
        if (!pages) return STATUS_INSUFFICIENT_RESOURCES;
        if (MmGetMdlByteCount(pages) != rounded || MmGetMdlByteOffset(pages) != 0) {
            port->FreePagesFromMdl(pages);
            return STATUS_INSUFFICIENT_RESOURCES;
        }
        auto mapped = static_cast<uint8_t*>(MmMapLockedPagesSpecifyCache(pages, KernelMode, MmCached,
            nullptr, FALSE, NormalPagePriority | MdlMappingNoExecute));
        if (!mapped) { port->FreePagesFromMdl(pages); return STATUS_INSUFFICIENT_RESOURCES; }
        RtlZeroMemory(mapped, rounded);
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        if (mdl || state == KSSTATE_RUN || !Started || !Powered || Quiescing) {
            KeReleaseSpinLock(&Gate, irql);
            MmUnmapLockedPages(mapped, pages);
            port->FreePagesFromMdl(pages);
            return STATUS_INVALID_DEVICE_STATE;
        }
        mdl = pages; buffer = mapped; size = actualBytes; allocated = rounded; packets = count; notificationMode = notify;
        KeReleaseSpinLock(&Gate, irql);
        *output = pages; *actual = actualBytes;
        return STATUS_SUCCESS;
    }
    void Free(PMDL pages) {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        if (!pages || pages != mdl) { KeReleaseSpinLock(&Gate, irql); return; }
        StopTimer();
        state = KSSTATE_STOP;
        if (capture) { Ring.SetRunning(false); CapturePosition = 0; }
        auto mapped = buffer;
        auto bytes = allocated;
        mdl = nullptr; buffer = nullptr; size = allocated = packets = 0;
        completed = basePackets = readPackets = 0; eos = notificationMode = false;
        KeReleaseSpinLock(&Gate, irql);
        RtlSecureZeroMemory(mapped, bytes);
        MmUnmapLockedPages(mapped, pages);
        port->FreePagesFromMdl(pages);
    }
public:
    Stream(PPORTWAVERTSTREAM stream, bool isCapture) :
        port(stream), capture(isCapture), packetBytes(ac::Frames * (isCapture ? 2 : 4)) {

        KeInitializeTimerEx(&timer, NotificationTimer);
        KeInitializeDpc(&dpc, Tick, this);
        LARGE_INTEGER frequency;
        KeQueryPerformanceCounter(&frequency);
        qpcFrequency = static_cast<uint64_t>(frequency.QuadPart);
    }
    ~Stream() {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        StopTimer();
        if (capture) Ring.SetRunning(false);
        ActiveStreams[capture ? 1 : 0] = nullptr;
        KeReleaseSpinLock(&Gate, irql);
        SetState(KSSTATE_STOP);
        KeFlushQueuedDpcs(); // Object lifetime ends only after all executing DPCs return.
        Free(mdl);

        KeAcquireSpinLock(&Gate, &irql);
        StreamInUse[capture ? 1 : 0] = false;
        KeReleaseSpinLock(&Gate, irql);
    }
    NTSTATUS QueryInterface(REFIID id, PVOID* out) override {
        *out = nullptr;
        if (IsEqualGUIDAligned(id, IID_IUnknown) || IsEqualGUIDAligned(id, IID_IMiniportWaveRTStream) ||
            IsEqualGUIDAligned(id, IID_IMiniportWaveRTStreamNotification))
            *out = static_cast<IMiniportWaveRTStreamNotification*>(this);
        else if (capture && IsEqualGUIDAligned(id, IID_IMiniportWaveRTInputStream))
            *out = static_cast<IMiniportWaveRTInputStream*>(this);
        else if (!capture && IsEqualGUIDAligned(id, IID_IMiniportWaveRTOutputStream))
            *out = static_cast<IMiniportWaveRTOutputStream*>(this);
        else return STATUS_NOINTERFACE;
        AddRef();
        return STATUS_SUCCESS;
    }
    ULONG AddRef() override { return ULONG(InterlockedIncrement(&refs)); }
    ULONG Release() override {
        LONG remaining = InterlockedDecrement(&refs);
        if (!remaining) { this->~Stream(); ExFreePoolWithTag(this, PoolTag); }
        return ULONG(remaining);
    }
    NTSTATUS SetFormat(PKSDATAFORMAT format) override {
        return ValidFormat(format, capture) ? STATUS_SUCCESS : STATUS_NO_MATCH;
    }
    NTSTATUS SetState(KSSTATE next) override {
        if (next < KSSTATE_STOP || next > KSSTATE_RUN) return STATUS_INVALID_PARAMETER;
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        if (next == KSSTATE_RUN && (!buffer || !Started || !Powered || Quiescing)) {
            KeReleaseSpinLock(&Gate, irql); return STATUS_INVALID_DEVICE_STATE;
        }
        if (next != state) {
            if (state == KSSTATE_RUN) {
                StopTimer();
                if (capture) Ring.SetRunning(false);
            }
            if (next == KSSTATE_STOP) {
                completed = basePackets = readPackets = packetQpc = 0; eos = false;
                if (capture) CapturePosition = 0;
                if (buffer) RtlZeroMemory(buffer, allocated);
            }
            state = next;
            if (next == KSSTATE_RUN) SetAvailabilityLocked(true);
        }
        KeReleaseSpinLock(&Gate, irql);
        return STATUS_SUCCESS;
    }
    // All callers hold Gate; PortCls owns the stream and notification event references.
    void ScrubLocked() {
        ac::ScrubCapture(buffer, allocated, completed, readPackets);
    }
    void SetAvailabilityLocked(bool available) {
        if (!available) {
            StopTimer();
            if (capture) Ring.SetRunning(false);
            if (buffer) RtlZeroMemory(buffer, allocated);
            readPackets = completed;
        } else if (state == KSSTATE_RUN && buffer && !ticking) {
            basePackets = completed;
            epoch = Now();
            if (capture) Ring.SetRunning(true);
            LARGE_INTEGER due; due.QuadPart = -static_cast<LONGLONG>(ac::Period);
            ticking = true;
            KeSetTimerEx(&timer, due, 10, &dpc);
        }
    }
    NTSTATUS GetPosition(PKSAUDIO_POSITION position) override {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        const uint64_t bytes = size ? (completed % packets) * packetBytes : 0;
        position->PlayOffset = bytes;
        position->WriteOffset = bytes;
        KeReleaseSpinLock(&Gate, irql);
        return STATUS_SUCCESS;
    }
    NTSTATUS AllocateAudioBuffer(ULONG requested, PMDL* output, ULONG* actual, ULONG* offset,
                                 MEMORY_CACHING_TYPE* cache) override {
        const ULONG count = requested / packetBytes + (requested % packetBytes != 0);
        return Allocate(count, requested, false, output, actual, offset, cache);
    }
    void FreeAudioBuffer(PMDL pages, ULONG) override { Free(pages); }
    NTSTATUS AllocateBufferWithNotification(ULONG count, ULONG requested, PMDL* output, ULONG* actual,
                                            ULONG* offset, MEMORY_CACHING_TYPE* cache) override {
        return Allocate(count, requested, true, output, actual, offset, cache);
    }
    void FreeBufferWithNotification(PMDL pages, ULONG) override { Free(pages); }
    void GetHWLatency(KSRTAUDIO_HWLATENCY* latency) override { RtlZeroMemory(latency, sizeof(*latency)); }
    NTSTATUS GetPositionRegister(KSRTAUDIO_HWREGISTER*) override { return STATUS_NOT_SUPPORTED; }
    NTSTATUS GetClockRegister(KSRTAUDIO_HWREGISTER*) override { return STATUS_NOT_SUPPORTED; }
    NTSTATUS RegisterNotificationEvent(PKEVENT event) override {
        if (!event) return STATUS_INVALID_PARAMETER;
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        NTSTATUS status = STATUS_INSUFFICIENT_RESOURCES;
        PKEVENT* freeSlot = nullptr;
        for (auto& entry : events) {
            if (entry == event) { status = STATUS_OBJECT_NAME_COLLISION; break; }
            if (!entry && !freeSlot) freeSlot = &entry;
        }
        if (status != STATUS_OBJECT_NAME_COLLISION && freeSlot) {
            *freeSlot = event; status = STATUS_SUCCESS;
        }
        KeReleaseSpinLock(&Gate, irql);
        return status;
    }
    NTSTATUS UnregisterNotificationEvent(PKEVENT event) override {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        NTSTATUS status = STATUS_NOT_FOUND;
        for (auto& entry : events) if (event && entry == event) { entry = nullptr; status = STATUS_SUCCESS; break; }
        KeReleaseSpinLock(&Gate, irql);
        return status;
    }
    NTSTATUS GetReadPacket(ULONG* number, DWORD* flags, ULONG64* qpc, BOOL* more) override {
        *number = *flags = 0; *qpc = 0; *more = FALSE;
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        NTSTATUS status = STATUS_DEVICE_NOT_READY;
        if (capture && Ring.armed) Ring.Observe(Now());
        if (!notificationMode) status = STATUS_NOT_SUPPORTED;
        else if (capture && state >= KSSTATE_PAUSE && completed > readPackets && buffer) {
            *number = ULONG(completed - 1);
            *qpc = packetQpc;
            readPackets = completed;
            status = STATUS_SUCCESS;
        }
        KeReleaseSpinLock(&Gate, irql);
        return status;
    }
    NTSTATUS SetWritePacket(ULONG number, DWORD flags, ULONG eosLength) override {
        if (capture || (flags & ~KSSTREAM_HEADER_OPTIONSF_ENDOFSTREAM) ||
            ((flags & KSSTREAM_HEADER_OPTIONSF_ENDOFSTREAM) && (eosLength > packetBytes || eosLength % 4)))
            return STATUS_INVALID_PARAMETER;
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        NTSTATUS status;
        const ULONG expected = ULONG(completed) + (state == KSSTATE_RUN ? 1u : 0u);
        const LONG delta = static_cast<LONG>(number - expected);
        if (!notificationMode) status = STATUS_NOT_SUPPORTED;
        else if (!buffer || state < KSSTATE_PAUSE || eos) status = STATUS_INVALID_DEVICE_STATE;
        else if (delta < 0) status = STATUS_DATA_LATE_ERROR;
        else if (delta > 0) status = STATUS_DATA_OVERRUN;
        else {
            eos = (flags & KSSTREAM_HEADER_OPTIONSF_ENDOFSTREAM) != 0;
            status = STATUS_SUCCESS;
        }
        KeReleaseSpinLock(&Gate, irql);
        return status;
    }
    NTSTATUS GetOutputStreamPresentationPosition(KSAUDIO_PRESENTATION_POSITION* position) override {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        position->u64PositionInBlocks = completed * ac::Frames;
        position->u64QPCPosition = uint64_t(KeQueryPerformanceCounter(nullptr).QuadPart);
        KeReleaseSpinLock(&Gate, irql);
        return capture ? STATUS_INVALID_DEVICE_REQUEST : STATUS_SUCCESS;
    }
    NTSTATUS GetPacketCount(ULONG* count) override {
        KIRQL irql;
        KeAcquireSpinLock(&Gate, &irql);
        *count = ULONG(completed);
        KeReleaseSpinLock(&Gate, irql);
        return capture ? STATUS_INVALID_DEVICE_REQUEST : STATUS_SUCCESS;
    }
};

// Placement construction into explicitly non-executable pool.
_Use_decl_annotations_ void* operator new(size_t, void* address) noexcept { return address; }
NTSTATUS CreateStream(PPORTWAVERTSTREAM port, bool capture, PKSDATAFORMAT format, PMINIPORTWAVERTSTREAM* out) {
    *out = nullptr;
    if (!ValidFormat(format, capture)) return STATUS_NO_MATCH;
    KIRQL irql;
    KeAcquireSpinLock(&Gate, &irql);
    auto& busy = StreamInUse[capture ? 1 : 0];
    if (busy || !Started || !Powered || Quiescing) { KeReleaseSpinLock(&Gate, irql); return STATUS_DEVICE_BUSY; }
    busy = true;
    KeReleaseSpinLock(&Gate, irql);
    auto memory = ExAllocatePool2(POOL_FLAG_NON_PAGED, sizeof(Stream), PoolTag);
    if (!memory) {
        KeAcquireSpinLock(&Gate, &irql); busy = false; KeReleaseSpinLock(&Gate, irql);
        return STATUS_INSUFFICIENT_RESOURCES;
    }
    auto stream = new(memory) Stream(port, capture);
    KeAcquireSpinLock(&Gate, &irql);
    if (!Started || !Powered || Quiescing) {
        KeReleaseSpinLock(&Gate, irql);
        stream->Release();
        return STATUS_DEVICE_NOT_READY;
    }
    ActiveStreams[capture ? 1 : 0] = stream;
    KeReleaseSpinLock(&Gate, irql);
    *out = static_cast<IMiniportWaveRTStreamNotification*>(stream);
    return STATUS_SUCCESS;
}


void operator delete(void* address, size_t) noexcept {
    if (address) ExFreePoolWithTag(address, PoolTag);
}

void ac::RevokeCaptureLocked() {
    if (auto capture = ActiveStreams[1]) capture->ScrubLocked();
}

void UpdateStreamsLocked(bool available) {
    for (auto stream : ActiveStreams) if (stream) stream->SetAvailabilityLocked(available);
}
