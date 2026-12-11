using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;
using static AudioControl.Audio.WindowsDuplicationBackend;

namespace AudioControl.Audio;

internal sealed class WindowsProcessLoopbackAdapter : IProcessLoopbackAdapter
{
    internal static readonly TimeSpan ActivationTimeout = TimeSpan.FromSeconds(5);
    public bool IsSupported => OperatingSystem.IsWindowsVersionAtLeast(10, 0, 22000) &&
        RuntimeInformation.OSArchitecture == Architecture.X64 && RuntimeInformation.ProcessArchitecture == Architecture.X64;

    public IDuplicationCapture Open(uint processId, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        Check(CoInitializeEx(0, 0));
        ProcessStream? stream = null;
        try
        {
            var client = ProcessActivationWait.Take(ProcessAudioActivation.Begin(processId), ActivationTimeout, token, Release);
            // The stream takes ownership of the client and the MTA initialization.
            stream = new(client);
            token.ThrowIfCancellationRequested();
            stream.Initialize();
            return stream;
        }
        catch
        {
            if (stream is null)
                CoUninitialize();
            else
                stream.Dispose();
            throw;
        }
    }

    private sealed class ProcessStream(IAudioClient client) : IDuplicationCapture
    {
        private IAudioCaptureClient? capture;
        private AutoResetEvent? ready;
        private DuplicationClockSample? packetClock;
        private bool started;

        public DuplicationFormat Format { get; } = new(44100, 2, 16, 16, PcmEncoding.Integer);
        public int Capacity { get; private set; }

        public void Initialize()
        {
            var format = new WaveFormatEx
            {
                Tag = 1,
                Channels = (ushort)Format.Channels,
                SampleRate = (uint)Format.SampleRate,
                BytesPerSecond = (uint)(Format.SampleRate * Format.FrameBytes),
                FrameBytes = (ushort)Format.FrameBytes,
                BitsPerSample = (ushort)Format.Bits
            };
            var pointer = Marshal.AllocCoTaskMem(Marshal.SizeOf<WaveFormatEx>());
            try
            {
                Marshal.StructureToPtr(format, pointer, false);
                var result = client.Initialize(AudioClientShareMode.Shared, AudioClientStreamFlags.Loopback |
                    AudioClientStreamFlags.EventCallback | AudioClientStreamFlags.AutoConvertPcm, 0, 0, pointer, 0);
                WindowsDuplicationBackend.CheckEndpoint(result, DuplicationError.SourceDisconnected, DuplicationError.ProcessActivationFailed);
            }
            finally { Marshal.FreeCoTaskMem(pointer); }

            WindowsDuplicationBackend.CheckEndpoint(client.GetBufferSize(out var frames), DuplicationError.SourceDisconnected);
            Capacity = checked((int)frames);
            capture = GetService<IAudioCaptureClient>(client, DuplicationError.SourceDisconnected);
            ready = new(false);
            WindowsDuplicationBackend.CheckEndpoint(client.SetEventHandle(ready.SafeWaitHandle.DangerousGetHandle()), DuplicationError.SourceDisconnected);
        }

        public void Start()
        {
            WindowsDuplicationBackend.CheckEndpoint(client.Start(), DuplicationError.SourceDisconnected, DuplicationError.CaptureFailed);
            started = true;
        }

        public void CheckEndpoint() { /* The process lease checks the origin independently of MMDevice. */ }

        public DuplicationClockSample? ReadClock() => packetClock;

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity) =>
            ReadPacket(capture!, Format, buffer, ref packetClock, out silent, out discontinuity);

        public void Dispose()
        {
            try
            {
                try
                {
                    if (started)
                        _ = client.Stop();
                }
                finally
                {
                    try
                    {
                        if (capture is not null)
                            Release(capture);
                    }
                    finally { Release(client); }
                }
            }
            finally
            {
                ready?.Dispose();
                CoUninitialize();
            }
        }
    }

    [StructLayout(LayoutKind.Sequential, Pack = 2)]
    internal struct WaveFormatEx
    {
        public ushort Tag, Channels;
        public uint SampleRate, BytesPerSecond;
        public ushort FrameBytes, BitsPerSample, ExtraBytes;
    }
}

internal sealed class ProcessActivationCancelled(Task cleanup, CancellationToken token) : OperationCanceledException(token)
{
    public Task Cleanup { get; } = cleanup;
}

internal static class ProcessActivationWait
{
    public static T Take<T>(Task<T> activation, TimeSpan timeout, CancellationToken token, Action<T> discard)
    {
        try { return activation.WaitAsync(timeout, token).GetAwaiter().GetResult(); }
        catch (TimeoutException failure)
        {
            var cleanup = DiscardWhenComplete(activation, discard);
            throw new DuplicationFailure(DuplicationError.ProcessActivationTimeout, failure, cleanup);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            throw new ProcessActivationCancelled(DiscardWhenComplete(activation, discard), token);
        }
    }

    private static Task DiscardWhenComplete<T>(Task<T> activation, Action<T> discard)
    {
        return activation.ContinueWith(task =>
        {
            if (task.Status == TaskStatus.RanToCompletion)
                discard(task.Result);
            else
                _ = task.Exception;
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }
}
