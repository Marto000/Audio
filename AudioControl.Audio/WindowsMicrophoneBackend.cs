using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

// Device positions are frame counters for this stream only. Never extrapolate across an invalid timestamp.
internal struct MicrophoneContinuity
{
    private ulong? next;

    public bool Observe(ulong position, uint frames, bool timestampError)
    {
        if (timestampError || position > ulong.MaxValue - frames)
        {
            next = null;
            return false;
        }
        var gap = next.HasValue && position != next.Value;
        next = position + frames;
        return gap;
    }
}

internal sealed class WindowsMicrophoneBackend : IMicrophoneBackend
{
    internal const string LeaseName = @"Local\AudioControl.Microphone.4A";
    private static readonly Guid Pcm = new("00000001-0000-0010-8000-00AA00389B71");
    private static readonly Guid Float = new("00000003-0000-0010-8000-00AA00389B71");

    public IDisposable Acquire() => new Lease(LeaseName);

    public IMicrophoneStream Open(string endpointId, CancellationToken cancellation)
    {
        var stream = new Stream(cancellation);
        try
        {
            stream.Initialize(endpointId, cancellation);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    internal sealed class Lease : IDisposable
    {
        private readonly Mutex mutex;

        internal Lease(string name)
        {
            mutex = new(false, name);
            try
            {
                if (!mutex.WaitOne(0))
                    throw new MicrophoneFailure(MicrophoneError.Busy);
            }
            catch (AbandonedMutexException) { }
            catch
            {
                mutex.Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            try { mutex.ReleaseMutex(); }
            finally { mutex.Dispose(); }
        }
    }

    private sealed class Stream : IMicrophoneStream
    {
        private readonly AutoResetEvent ready = new(false);
        private readonly WaitHandle[] handles;
        private bool comInitialized;
        private bool started;
        private IMMDevice? device;
        private object? activated;
        private object? service;
        private IAudioClient Client => (IAudioClient)activated!;
        private IAudioCaptureClient Capture => (IAudioCaptureClient)service!;
        private long lastCheck;
        private MicrophoneContinuity continuity;

        public Stream(CancellationToken cancellation)
        {
            try { handles = [ready, cancellation.WaitHandle]; }
            catch { ready.Dispose(); throw; }
        }

        public MicrophoneFormat Format { get; private set; }
        public int Capacity { get; private set; }

        public void Initialize(string endpointId, CancellationToken cancellation)
        {
            Check(CoInitializeEx(0, 0), MicrophoneError.InitializationFailed);
            comInitialized = true;
            var enumerator = CreateEnumerator();
            try { Check(enumerator.GetDevice(endpointId, out device), MicrophoneError.InitializationFailed); }
            finally { Release(enumerator); }

            CheckDevice();
            if (!StringComparer.OrdinalIgnoreCase.Equals(endpointId, ReadEndpointId(device!)))
                throw new MicrophoneFailure(MicrophoneError.Unavailable);

            cancellation.ThrowIfCancellationRequested();
            var iid = typeof(IAudioClient).GUID;
            Check(device!.Activate(in iid, InProcessServer, 0, out activated), MicrophoneError.InitializationFailed);
            if (activated is not IAudioClient)
                throw new MicrophoneFailure(MicrophoneError.InitializationFailed);

            var result = Client.GetMixFormat(out var nativeFormat);
            try
            {
                Check(result, MicrophoneError.InitializationFailed);
                Format = ReadNativeFormat(nativeFormat);
                cancellation.ThrowIfCancellationRequested();
                Check(Client.Initialize(AudioClientShareMode.Shared,
                    AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.NoPersist,
                    0, 0, nativeFormat, 0), MicrophoneError.InitializationFailed);
            }
            finally { Marshal.FreeCoTaskMem(nativeFormat); }

            cancellation.ThrowIfCancellationRequested();
            Check(Client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), MicrophoneError.InitializationFailed);
            Check(Client.GetBufferSize(out var capacity), MicrophoneError.InitializationFailed);
            if (capacity is 0 or > MicrophoneEngine.MaximumFrames)
                throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);
            Capacity = (int)capacity;
            iid = typeof(IAudioCaptureClient).GUID;
            Check(Client.GetService(in iid, out service), MicrophoneError.InitializationFailed);
            if (service is not IAudioCaptureClient)
                throw new MicrophoneFailure(MicrophoneError.InitializationFailed);
        }

        public void Start(CancellationToken cancellation)
        {
            CheckDevice();
            CheckFormat();
            cancellation.ThrowIfCancellationRequested();
            Check(Client.Start(), MicrophoneError.InitializationFailed);
            started = true;
            lastCheck = Stopwatch.GetTimestamp();
        }

        public void Wait(CancellationToken cancellation)
        {
            _ = WaitHandle.WaitAny(handles, 250);
            cancellation.ThrowIfCancellationRequested();
        }

        public MicrophonePacket Read(byte[] buffer)
        {
            // Validate even while draining a continuous sequence of packets without returning to Wait.
            if (Stopwatch.GetElapsedTime(lastCheck) >= TimeSpan.FromSeconds(1))
            {
                CheckDevice();
                CheckFormat();
                lastCheck = Stopwatch.GetTimestamp();
            }
            Check(Capture.GetNextPacketSize(out var available), MicrophoneError.CaptureFailed);
            if (available == 0)
                return default;

            Check(Capture.GetBuffer(out var data, out var frames, out var flags, out var position, out var timestamp),
                MicrophoneError.CaptureFailed);
            if (frames == 0)
                return default;

            try
            {
                var count = (int)Math.Min(frames, int.MaxValue);
                var silent = (flags & AudioClientBufferFlags.Silent) != 0;
                var timestampError = (flags & AudioClientBufferFlags.TimestampError) != 0;
                var discontinuity = continuity.Observe(position, frames, timestampError) ||
                    (flags & AudioClientBufferFlags.DataDiscontinuity) != 0;
                if (frames > Capacity || (!silent && data == 0))
                    return new(count, 0, Discontinuity: discontinuity, Occupied: Capacity);

                var bytes = silent ? 0 : count * Format.FrameBytes;
                if (bytes > buffer.Length)
                    return new(count, 0, Discontinuity: discontinuity, Occupied: Capacity);
                if (bytes != 0)
                    Marshal.Copy(data, buffer, 0, bytes);
                return new(count, bytes, silent, discontinuity, (int)Math.Min(available, (uint)Capacity), timestampError,
                    timestampError || timestamp == 0 ? null : new(position, (ulong)Format.SampleRate, timestamp));
            }
            finally { Check(Capture.ReleaseBuffer(frames), MicrophoneError.CaptureFailed); }
        }

        private void CheckDevice()
        {
            Check(device!.GetState(out var state), MicrophoneError.Unavailable);
            if (state != DeviceState.Active)
                throw new MicrophoneFailure(state == DeviceState.Disabled ? MicrophoneError.Disabled : MicrophoneError.Unavailable);
            Check(((IMMEndpoint)device).GetDataFlow(out var flow), MicrophoneError.Unavailable);
            if (flow != DataFlow.Capture)
                throw new MicrophoneFailure(MicrophoneError.Unavailable);
        }

        private void CheckFormat()
        {
            var result = Client.GetMixFormat(out var format);
            try
            {
                Check(result, MicrophoneError.CaptureFailed);
                if (ReadNativeFormat(format) != Format)
                    throw new MicrophoneFailure(MicrophoneError.FormatChanged);
            }
            catch (MicrophoneFailure failure) when (failure.Error == MicrophoneError.UnsupportedFormat)
            {
                throw new MicrophoneFailure(MicrophoneError.FormatChanged, failure.Code);
            }
            finally { Marshal.FreeCoTaskMem(format); }
        }

        public void Dispose()
        {
            try
            {
                if (started)
                {
                    var result = Client.Stop();
                    if (result is not (unchecked((int)0x88890004) or unchecked((int)0x88890026) or unchecked((int)0x88890010)))
                        Check(result, MicrophoneError.ReleaseFailed);
                }
            }
            finally
            {
                try { if (service is not null) Release(service); }
                finally
                {
                    try { if (activated is not null) Release(activated); }
                    finally
                    {
                        try { if (device is not null) Release(device); }
                        finally
                        {
                            if (comInitialized)
                                CoUninitialize();
                            ready.Dispose();
                        }
                    }
                }
            }
        }
    }

    private static MicrophoneFormat ReadNativeFormat(nint pointer)
    {
        if (pointer == 0)
            throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);

        Span<byte> data = stackalloc byte[40];
        var length = (ushort)Marshal.ReadInt16(pointer) == 0xfffe &&
            (ushort)Marshal.ReadInt16(pointer, 16) >= 22 ? 40 : 18;
        for (var index = 0; index < length; index++)
            data[index] = Marshal.ReadByte(pointer, index);
        return ParseFormat(data[..length]);
    }

    internal static MicrophoneFormat ParseFormat(ReadOnlySpan<byte> data)
    {
        if (data.Length < 18)
            throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);

        var tag = BinaryPrimitives.ReadUInt16LittleEndian(data);
        var channels = BinaryPrimitives.ReadUInt16LittleEndian(data[2..]);
        var rate = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        var average = BinaryPrimitives.ReadInt32LittleEndian(data[8..]);
        var alignment = BinaryPrimitives.ReadUInt16LittleEndian(data[12..]);
        var bits = BinaryPrimitives.ReadUInt16LittleEndian(data[14..]);
        var valid = bits;
        uint mask = 0;
        if (tag == 0xfffe)
        {
            if (data.Length < 40 || BinaryPrimitives.ReadUInt16LittleEndian(data[16..]) < 22)
                throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);
            valid = BinaryPrimitives.ReadUInt16LittleEndian(data[18..]);
            mask = BinaryPrimitives.ReadUInt32LittleEndian(data[20..]);
            if (mask != 0 && (System.Numerics.BitOperations.PopCount(mask) != channels || (mask & ~0x3ffffu) != 0))
                throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);
            var subtype = new Guid(data[24..40]);
            tag = subtype == Pcm ? (ushort)1 : subtype == Float ? (ushort)3 : (ushort)0;
        }

        var format = new MicrophoneFormat(rate, channels, bits, valid, tag == 3, mask);
        if (tag is not (1 or 3) || !format.Supported || alignment != format.FrameBytes ||
            average != rate * format.FrameBytes)
            throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);
        return format;
    }

    private static void Check(int result, MicrophoneError fallback)
    {
        if (result >= 0)
            return;

        var error = result switch
        {
            unchecked((int)0x80070005) => MicrophoneError.AccessDenied,
            unchecked((int)0x88890004) or unchecked((int)0x80070490) => MicrophoneError.Unavailable,
            unchecked((int)0x88890026) => MicrophoneError.FormatChanged,
            unchecked((int)0x88890008) => MicrophoneError.UnsupportedFormat,
            unchecked((int)0x88890010) => MicrophoneError.AudioServiceUnavailable,
            _ => fallback
        };
        throw new MicrophoneFailure(error, result);
    }
}
