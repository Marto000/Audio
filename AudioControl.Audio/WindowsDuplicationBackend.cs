using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

internal sealed class WindowsDuplicationBackend : IDuplicationBackend
{
    private const int DeviceInvalidated = unchecked((int)0x88890004);
    private const int UnsupportedFormat = unchecked((int)0x88890008);
    private const int EndpointNotFound = unchecked((int)0x80070490);
    private const long BufferDuration = 400_000; // 40 ms, requested. WASAPI decides the actual capacity.

    public IDuplicationStream Open(DuplicationRequest request, CancellationToken token)
    {
        var stream = new Stream();
        try
        {
            stream.Initialize(request, token);
            return stream;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    private sealed class Stream : IDuplicationStream
    {
        private Mutex? mutex;
        private bool ownsMutex;
        private bool comInitialized;
        private IMMDeviceEnumerator? enumerator;
        private IMMDevice? source;
        private IMMDevice? destination;
        private IAudioClient? captureClient;
        private IAudioClient? renderClient;
        private IAudioCaptureClient? capture;
        private IAudioRenderClient? render;
        private bool captureStarted;
        private bool renderStarted;

        public DuplicationFormat SourceFormat { get; private set; }
        public DuplicationFormat DestinationFormat { get; private set; }
        public int CaptureCapacity { get; private set; }
        public int RenderCapacity { get; private set; }

        public void Initialize(DuplicationRequest request, CancellationToken token)
        {
            mutex = new Mutex(false, @"Local\AudioControl.Duplication.3A");
            try { ownsMutex = mutex.WaitOne(0); }
            catch (AbandonedMutexException) { ownsMutex = true; }
            if (!ownsMutex)
                throw new DuplicationFailure(DuplicationError.Busy);

            token.ThrowIfCancellationRequested();
            Check(CoInitializeEx(0, 0));
            comInitialized = true;
            enumerator = CreateEnumerator();
            CheckEndpoint(enumerator.GetDevice(request.SourceId, out source), DuplicationError.SourceDisconnected);
            CheckEndpoint(enumerator.GetDevice(request.DestinationId, out destination), DuplicationError.DestinationDisconnected);
            CheckEndpoints();
            if (StringComparer.OrdinalIgnoreCase.Equals(ReadEndpointId(source), ReadEndpointId(destination)))
                throw new DuplicationFailure(DuplicationError.SameEndpoint);

            token.ThrowIfCancellationRequested();
            captureClient = OpenClient(source, DuplicationError.SourceDisconnected);
            SourceFormat = InitializeClient(captureClient, AudioClientStreamFlags.Loopback, DuplicationError.SourceDisconnected);
            capture = GetService<IAudioCaptureClient>(captureClient, DuplicationError.SourceDisconnected);
            CheckEndpoint(captureClient.GetBufferSize(out var captureFrames), DuplicationError.SourceDisconnected);
            CaptureCapacity = checked((int)captureFrames);

            token.ThrowIfCancellationRequested();
            renderClient = OpenClient(destination, DuplicationError.DestinationDisconnected);
            DestinationFormat = InitializeClient(renderClient, AudioClientStreamFlags.NoPersist, DuplicationError.DestinationDisconnected);
            render = GetService<IAudioRenderClient>(renderClient, DuplicationError.DestinationDisconnected);
            CheckEndpoint(renderClient.GetBufferSize(out var renderFrames), DuplicationError.DestinationDisconnected);
            RenderCapacity = checked((int)renderFrames);
        }

        public void Start(CancellationToken token)
        {
            CheckEndpoints();
            token.ThrowIfCancellationRequested();
            var frames = (uint)RenderCapacity;
            CheckEndpoint(render!.GetBuffer(frames, out _), DuplicationError.DestinationDisconnected, DuplicationError.PlaybackFailed);
            CheckEndpoint(render.ReleaseBuffer(frames, AudioClientBufferFlags.Silent),
                DuplicationError.DestinationDisconnected, DuplicationError.PlaybackFailed);
            CheckEndpoint(captureClient!.Start(), DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
            captureStarted = true;
            token.ThrowIfCancellationRequested();
            CheckEndpoint(renderClient!.Start(), DuplicationError.DestinationDisconnected, DuplicationError.PlaybackFailed);
            renderStarted = true;
        }

        public void CheckEndpoints()
        {
            Validate(source!, DuplicationError.SourceDisconnected);
            Validate(destination!, DuplicationError.DestinationDisconnected);
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            silent = discontinuity = false;
            CheckEndpoint(capture!.GetNextPacketSize(out var available), DuplicationError.SourceDisconnected,
                DuplicationError.CaptureFailed);
            if (available == 0)
                return 0;

            CheckEndpoint(capture.GetBuffer(out var data, out var frames, out var flags, out _, out _),
                DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
            try
            {
                if (frames > (uint)(buffer.Length / SourceFormat.FrameBytes))
                    throw new DuplicationFailure(DuplicationError.CaptureFailed);

                silent = (flags & AudioClientBufferFlags.Silent) != 0;
                discontinuity = (flags & AudioClientBufferFlags.DataDiscontinuity) != 0;
                if (frames != 0 && !silent)
                    Marshal.Copy(data, buffer, 0, (int)frames * SourceFormat.FrameBytes);
                return (int)frames;
            }
            finally
            {
                if (frames != 0)
                    CheckEndpoint(capture.ReleaseBuffer(frames), DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
            }
        }

        public int WritableFrames
        {
            get
            {
                CheckEndpoint(renderClient!.GetCurrentPadding(out var padding), DuplicationError.DestinationDisconnected,
                    DuplicationError.PlaybackFailed);
                return RenderCapacity - checked((int)padding);
            }
        }

        public void Render(byte[] buffer, int frames)
        {
            CheckEndpoint(render!.GetBuffer((uint)frames, out var data), DuplicationError.DestinationDisconnected,
                DuplicationError.PlaybackFailed);
            var flags = AudioClientBufferFlags.Silent;
            try
            {
                Marshal.Copy(buffer, 0, data, frames * DestinationFormat.FrameBytes);
                flags = AudioClientBufferFlags.None;
            }
            finally
            {
                CheckEndpoint(render.ReleaseBuffer((uint)frames, flags), DuplicationError.DestinationDisconnected,
                    DuplicationError.PlaybackFailed);
            }
        }

        public void Dispose()
        {
            try
            {
                // Invalidation can make Stop return an HRESULT. Release the services in either case.
                if (renderStarted)
                    _ = renderClient!.Stop();
                if (captureStarted)
                    _ = captureClient!.Stop();
                ReleaseOwned(render);
                ReleaseOwned(capture);
                ReleaseOwned(renderClient);
                ReleaseOwned(captureClient);
                ReleaseOwned(destination);
                ReleaseOwned(source);
                ReleaseOwned(enumerator);
            }
            finally
            {
                if (comInitialized)
                    CoUninitialize();
                if (ownsMutex)
                    mutex!.ReleaseMutex();
                mutex?.Dispose();
            }
        }

        private static void ReleaseOwned(object? service)
        {
            if (service is not null)
                Release(service);
        }
    }

    private static void Validate(IMMDevice device, DuplicationError disconnected)
    {
        CheckEndpoint(device.GetState(out var state), disconnected);
        if (state != DeviceState.Active)
            throw new DuplicationFailure(disconnected);

        CheckEndpoint(((IMMEndpoint)device).GetDataFlow(out var flow), disconnected);
        if (flow != DataFlow.Render)
            throw new DuplicationFailure(DuplicationError.UnsupportedEndpoint);
    }

    private static IAudioClient OpenClient(IMMDevice device, DuplicationError disconnected)
    {
        var iid = typeof(IAudioClient).GUID;
        CheckEndpoint(device.Activate(in iid, InProcessServer, 0, out var client), disconnected);
        return CastService<IAudioClient>(client);
    }

    private static DuplicationFormat InitializeClient(IAudioClient client, AudioClientStreamFlags flags, DuplicationError disconnected)
    {
        CheckEndpoint(client.GetMixFormat(out var format), disconnected);
        try
        {
            var pcm = ReadFormat(format);
            CheckEndpoint(client.Initialize(AudioClientShareMode.Shared, flags, BufferDuration, 0, format, 0), disconnected);
            return pcm;
        }
        finally { Marshal.FreeCoTaskMem(format); }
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

    private static T GetService<T>(IAudioClient client, DuplicationError disconnected)
    {
        var iid = typeof(T).GUID;
        CheckEndpoint(client.GetService(in iid, out var service), disconnected);
        return CastService<T>(service);
    }

    private static T CastService<T>(object instance)
    {
        try { return (T)instance; }
        catch
        {
            Release(instance);
            throw;
        }
    }

    private static void CheckEndpoint(int result, DuplicationError disconnected,
        DuplicationError other = DuplicationError.InitializationFailed)
    {
        if (result >= 0)
            return;
        var error = result switch
        {
            DeviceInvalidated or EndpointNotFound => disconnected,
            UnsupportedFormat => DuplicationError.UnsupportedFormat,
            _ => other
        };
        throw new DuplicationFailure(error, Marshal.GetExceptionForHR(result, new nint(-1)));
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();

    // Public Windows SDK contracts in audioclient.h, including preceding unused slots.
    [ComImport, Guid("1CB9AD4C-DBFA-4C32-B178-C2F568A703B2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioClient
    {
        [PreserveSig] int Initialize(AudioClientShareMode shareMode, AudioClientStreamFlags flags, long duration,
            long periodicity, nint format, nint sessionGuid);
        [PreserveSig] int GetBufferSize(out uint frames);
        void ReservedGetStreamLatency();
        [PreserveSig] int GetCurrentPadding(out uint frames);
        void ReservedIsFormatSupported();
        [PreserveSig] int GetMixFormat(out nint format);
        void ReservedGetDevicePeriod();
        [PreserveSig] int Start();
        [PreserveSig] int Stop();
        void ReservedReset();
        void ReservedSetEventHandle();
        [PreserveSig] int GetService(in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object service);
    }

    [ComImport, Guid("C8ADBD64-E71E-48A0-A4DE-185C395CD317"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioCaptureClient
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
