using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

internal sealed class WindowsDuplicationBackend : IDuplicationBackend
{
    private const int DeviceInvalidated = unchecked((int)0x88890004);
    private const int ResourcesInvalidated = unchecked((int)0x88890026);
    private const int ServiceNotRunning = unchecked((int)0x88890010);
    private const int AccessDenied = unchecked((int)0x80070005);
    private const int UnsupportedFormat = unchecked((int)0x88890008);
    private const int EndpointNotFound = unchecked((int)0x80070490);
    private const long BufferDuration = 400_000; // 40 ms requested. WASAPI decides the actual capacity.

    public IDisposable AcquireSession() => new SessionLease();
    public IDuplicationCapture OpenCapture(string endpointId) => Open(new CaptureStream(), endpointId,
        AudioClientStreamFlags.Loopback | AudioClientStreamFlags.EventCallback);
    public IDuplicationRender OpenRender(string endpointId) => Open(new RenderStream(), endpointId, AudioClientStreamFlags.NoPersist);

    private static T Open<T>(T stream, string endpointId, AudioClientStreamFlags flags) where T : Stream
    {
        try
        {
            stream.Initialize(endpointId, flags);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private sealed class SessionLease : IDisposable
    {
        private readonly Mutex mutex = new(false, @"Local\AudioControl.Duplication.3A");

        public SessionLease()
        {
            try
            {
                if (!mutex.WaitOne(0))
                    throw new DuplicationFailure(DuplicationError.Busy);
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

    private abstract class Stream(DuplicationError disconnected, DuplicationError ioError) : IDuplicationStream
    {
        private bool comInitialized;
        private bool started;
        private IMMDevice? device;
        private IAudioClient? client;
        private object? service;

        public DuplicationFormat Format { get; private set; }
        public int Capacity { get; private set; }
        protected IAudioClient Client => client!;
        protected CaptureSignal? Signal { get; private set; }
        protected abstract object OpenService();

        public void Initialize(string endpointId, AudioClientStreamFlags flags)
        {
            Check(CoInitializeEx(0, 0));
            comInitialized = true;
            var enumerator = CreateEnumerator();
            try { CheckStream(enumerator.GetDevice(endpointId, out device)); }
            finally { Release(enumerator); }

            CheckEndpoint();
            if (!DuplicationEngine.EndpointComparer.Equals(endpointId, ReadEndpointId(device!)))
                throw new DuplicationFailure(DuplicationError.UnsupportedEndpoint);

            var iid = typeof(IAudioClient).GUID;
            var activated = device!.Activate(in iid, InProcessServer, 0, out var instance);
            client = ReadService<IAudioClient>(activated, disconnected, instance);
            var formatResult = client.GetMixFormat(out var nativeFormat);
            try
            {
                CheckStream(formatResult);
                Format = ReadFormat(nativeFormat);
                var eventDriven = (flags & AudioClientStreamFlags.EventCallback) != 0;
                // WASAPI chooses the shared event-driven capture period and capacity.
                CheckStream(client.Initialize(AudioClientShareMode.Shared, flags, eventDriven ? 0 : BufferDuration, 0, nativeFormat, 0));
                if (eventDriven)
                {
                    Signal = new();
                    Signal.Register(client);
                }
            }
            finally { Marshal.FreeCoTaskMem(nativeFormat); }

            service = OpenService();
            CheckStream(client.GetBufferSize(out var frames));
            Capacity = checked((int)frames);
        }

        public virtual void Start()
        {
            CheckEndpoint();
            CheckIo(Client.Start());
            started = true;
        }

        public void CheckEndpoint()
        {
            CheckStream(device!.GetState(out var state));
            if (state != DeviceState.Active)
                throw new DuplicationFailure(disconnected);

            CheckStream(((IMMEndpoint)device).GetDataFlow(out var flow));
            if (flow != DataFlow.Render)
                throw new DuplicationFailure(DuplicationError.UnsupportedEndpoint);

            if (client is not null && Format.Supported)
            {
                var result = client.GetMixFormat(out var currentFormat);
                try
                {
                    CheckStream(result);
                    if (ReadFormat(currentFormat) != Format)
                        throw new DuplicationFailure(DuplicationError.FormatChanged);
                }
                catch (DuplicationFailure failure) when (failure.Error == DuplicationError.UnsupportedFormat)
                {
                    throw new DuplicationFailure(DuplicationError.FormatChanged);
                }
                finally { Marshal.FreeCoTaskMem(currentFormat); }
            }
        }

        protected T GetStreamService<T>() => GetService<T>(Client, disconnected);
        private void CheckStream(int result) => WindowsDuplicationBackend.CheckEndpoint(result, disconnected);
        protected void CheckIo(int result) => WindowsDuplicationBackend.CheckEndpoint(result, disconnected, ioError);

        protected virtual void ReleaseAdditionalServices() { }

        public void Dispose()
        {
            try
            {
                // Invalidation can make Stop return a failure. The references still need to go away.
                try
                {
                    if (started)
                        _ = Client.Stop();
                }
                finally
                {
                    try { ReleaseAdditionalServices(); }
                    finally
                    {
                        try
                        {
                            if (service is not null)
                                Release(service);
                        }
                        finally
                        {
                            try
                            {
                                if (client is not null)
                                    Release(client);
                            }
                            finally
                            {
                                if (device is not null)
                                    Release(device);
                            }
                        }
                    }
                }
            }
            finally
            {
                Signal?.Dispose();
                if (comInitialized)
                    CoUninitialize();
            }
        }
    }

    // Each signal belongs to a single capture worker and outlives its audio client.
    internal sealed class CaptureSignal : IDisposable
    {
        private readonly AutoResetEvent ready = new(false);
        private WaitHandle[]? handles;

        public void Register(IAudioClient client) =>
            CheckEndpoint(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), DuplicationError.SourceDisconnected);

        // A missed notification must not stall validation, clock sampling or shutdown.
        public void Wait(CancellationToken token) => WaitHandle.WaitAny(handles ??= [token.WaitHandle, ready], 10);
        public void Dispose() => ready.Dispose();
    }

    private sealed class CaptureStream() : Stream(DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed), IDuplicationCapture
    {
        private IAudioCaptureClient? capture;
        private DuplicationClockSample? packetClock;
        public DuplicationClockSample? ReadClock() => packetClock;
        protected override object OpenService() => capture = GetStreamService<IAudioCaptureClient>();
        public void WaitForPacket(CancellationToken token) => Signal!.Wait(token);

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity) =>
            ReadPacket(capture!, Format, buffer, ref packetClock, out silent, out discontinuity);
    }

    internal static int ReadPacket(IAudioCaptureClient capture, DuplicationFormat format, byte[] buffer,
        ref DuplicationClockSample? packetClock, out bool silent, out bool discontinuity)
    {
        silent = discontinuity = false;
        CheckEndpoint(capture.GetNextPacketSize(out var available), DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
        if (available == 0)
            return 0;

        CheckEndpoint(capture.GetBuffer(out var data, out var frames, out var flags, out var position, out var timestamp),
            DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
        try
        {
            silent = (flags & AudioClientBufferFlags.Silent) != 0;
            if (frames > (uint)(buffer.Length / format.FrameBytes) || (frames != 0 && !silent && data == 0))
                throw new DuplicationFailure(DuplicationError.CaptureFailed);

            discontinuity = (flags & AudioClientBufferFlags.DataDiscontinuity) != 0;
            packetClock = frames > 0 && (flags & AudioClientBufferFlags.TimestampError) == 0
                ? new(position, (ulong)format.SampleRate, timestamp) : null;
            if (frames != 0 && !silent)
                Marshal.Copy(data, buffer, 0, (int)frames * format.FrameBytes);
            return (int)frames;
        }
        finally
        {
            if (frames != 0)
                CheckEndpoint(capture.ReleaseBuffer(frames), DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
        }
    }

    private sealed class RenderStream() : Stream(DuplicationError.DestinationDisconnected, DuplicationError.PlaybackFailed), IDuplicationRender
    {
        private IAudioRenderClient? render;
        private IAudioClock? clock;
        private ulong frequency;
        public double? StreamMaximumMs { get; private set; }

        protected override object OpenService() => render = GetStreamService<IAudioRenderClient>();

        public override void Start()
        {
            CheckEndpoint();
            var frames = (uint)Capacity;
            CheckIo(render!.GetBuffer(frames, out _));
            CheckIo(render.ReleaseBuffer(frames, AudioClientBufferFlags.Silent));
            base.Start();
            if (Client.GetStreamLatency(out var latency) == 0 && latency >= 0)
                StreamMaximumMs = latency / 10_000d;
            var iid = typeof(IAudioClock).GUID;
            var result = Client.GetService(in iid, out var service);
            try
            {
                if (result == 0 && service is IAudioClock acquired && acquired.GetFrequency(out frequency) == 0 && frequency > 0)
                    clock = acquired;
            }
            finally
            {
                if (clock is null && service is not null)
                    Release(service);
            }
        }

        public DuplicationClockSample? ReadClock() =>
            clock is not null && clock.GetPosition(out var position, out var timestamp) == 0
                ? new(position, frequency, timestamp) : null;

        protected override void ReleaseAdditionalServices()
        {
            if (clock is not null)
                Release(clock);
        }

        public int WritableFrames
        {
            get
            {
                CheckIo(Client.GetCurrentPadding(out var padding));
                return Capacity - checked((int)padding);
            }
        }

        public void Render(byte[] buffer, int frames) => RenderCore(buffer, frames, false, null);

        public void RenderGuarded(byte[] buffer, int frames, bool silent, Func<bool> canCommit) =>
            RenderCore(buffer, frames, silent, canCommit);

        private void RenderCore(byte[] buffer, int frames, bool silent, Func<bool>? canCommit)
        {
            CheckIo(render!.GetBuffer((uint)frames, out var data));
            var flags = AudioClientBufferFlags.Silent;
            try
            {
                if (!silent && (canCommit is null || canCommit()))
                {
                    Marshal.Copy(buffer, 0, data, frames * Format.FrameBytes);
                    if (canCommit is null || canCommit())
                        flags = AudioClientBufferFlags.None;
                    else
                    {
                        Array.Clear(buffer, 0, frames * Format.FrameBytes);
                        Marshal.Copy(buffer, 0, data, frames * Format.FrameBytes);
                    }
                }
            }
            finally { CheckIo(render.ReleaseBuffer((uint)frames, flags)); }
        }
    }

    internal static DuplicationFormat ReadFormat(nint format)
    {
        if (format == 0)
            throw new DuplicationFailure(DuplicationError.UnsupportedFormat);

        var tag = (ushort)Marshal.ReadInt16(format);
        var channels = (ushort)Marshal.ReadInt16(format, 2);
        var rate = Marshal.ReadInt32(format, 4);
        var bits = (ushort)Marshal.ReadInt16(format, 14);
        var valid = bits;
        if (tag == 0xfffe)
        {
            if ((ushort)Marshal.ReadInt16(format, 16) < 22)
                throw new DuplicationFailure(DuplicationError.UnsupportedFormat);

            valid = (ushort)Marshal.ReadInt16(format, 18);
            var mask = Marshal.ReadInt32(format, 20);
            var subFormat = Marshal.PtrToStructure<Guid>(format + 24);
            tag = subFormat == new Guid("00000001-0000-0010-8000-00AA00389B71") ? (ushort)1 :
                subFormat == new Guid("00000003-0000-0010-8000-00AA00389B71") ? (ushort)3 : (ushort)0;
            if (mask != 0 && mask != (channels == 1 ? 4 : 3))
                throw new DuplicationFailure(DuplicationError.UnsupportedFormat);
        }

        var result = new DuplicationFormat(rate, channels, bits, valid, tag == 3 ? PcmEncoding.Float : PcmEncoding.Integer);
        if (tag is not (1 or 3) || !result.Supported ||
            Marshal.ReadInt16(format, 12) != result.FrameBytes ||
            Marshal.ReadInt32(format, 8) != rate * result.FrameBytes)
            throw new DuplicationFailure(DuplicationError.UnsupportedFormat);
        return result;
    }

    internal static T GetService<T>(IAudioClient client, DuplicationError disconnected)
    {
        var iid = typeof(T).GUID;
        var result = client.GetService(in iid, out var service);
        return ReadService<T>(result, disconnected, service);
    }

    private static T ReadService<T>(int result, DuplicationError disconnected, object? instance)
    {
        try
        {
            CheckEndpoint(result, disconnected);
            return instance is T service ? service : throw new DuplicationFailure(DuplicationError.InitializationFailed);
        }
        catch
        {
            if (instance is not null)
                Release(instance);
            throw;
        }
    }

    internal static void CheckEndpoint(int result, DuplicationError disconnected,
        DuplicationError other = DuplicationError.InitializationFailed)
    {
        if (result >= 0)
            return;
        var error = result switch
        {
            DeviceInvalidated or ResourcesInvalidated or EndpointNotFound => disconnected,
            ServiceNotRunning => DuplicationError.AudioServiceUnavailable,
            AccessDenied => DuplicationError.AccessDenied,
            UnsupportedFormat => DuplicationError.UnsupportedFormat,
            _ => other
        };
        throw new DuplicationFailure(error, Marshal.GetExceptionForHR(result, new nint(-1)));
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern int CoInitializeEx(nint reserved, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    internal static extern void CoUninitialize();

    // Public Windows SDK contracts in audioclient.h, including preceding unused slots.
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioClient
    {
        [PreserveSig] int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags flags, long duration,
            long periodicity, nint format, nint sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        [PreserveSig] int GetStreamLatency(out long latency);
        [PreserveSig] int GetCurrentPadding(out uint frames);
        void ReservedIsFormatSupported();
        [PreserveSig] int GetMixFormat(out nint format);
        [PreserveSig] int GetDevicePeriod(out long defaultPeriod, out long minimumPeriod);
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void ReservedReset();
        [PreserveSig] int SetEventHandle(nint eventHandle);
        [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("CD63314F-3FBA-4A1B-812C-EF96358728E7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClock
    {
        [PreserveSig] int GetFrequency(out ulong frequency);
        [PreserveSig] int GetPosition(out ulong position, out ulong counterPosition);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IAudioCaptureClient
    {
        [PreserveSig] int GetBuffer(out nint data, out uint frames, out AudioClientBufferFlags flags,
            out ulong devicePosition, out ulong counterPosition);
        [PreserveSig] int ReleaseBuffer(uint frames);
        [PreserveSig] int GetNextPacketSize(out uint frames);
    }

    [ComImport, Guid("F294ACFC-3146-4483-A7BF-ADDCA7C260E2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioRenderClient
    {
        [PreserveSig] int GetBuffer(uint frames, out nint data);
        [PreserveSig] int ReleaseBuffer(uint frames, AudioClientBufferFlags flags);
    }
}
