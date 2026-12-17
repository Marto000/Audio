using AudioControl.Core;
using NAudio.CoreAudioApi;

namespace AudioControl.Audio;

// WASAPI stays on its owning thread. The microphone consumes snapshots only.
internal sealed class EchoPlayback : IDisposable
{
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private volatile Packets? current;
    internal Packets? Current => current;

    public EchoPlayback()
    {
        worker = Task.Factory.StartNew(() => Run(stop.Token), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    private static string DefaultId()
    {
        using var devices = new MMDeviceEnumerator();
        using var device = devices.GetDefaultAudioEndpoint(DataFlow.Render, Role.Multimedia);
        return device.ID;
    }

    private void Run(CancellationToken token)
    {
        var backend = new WindowsDuplicationBackend();
        while (!token.IsCancellationRequested)
        {
            try
            {
                string id = DefaultId();
                using var capture = backend.OpenCapture(id);
                if (!capture.Format.Supported || capture.Format.SampleRate != 48000 ||
                    capture.Capacity is <= 0 or > 4800) { token.WaitHandle.WaitOne(1000); continue; }
                var queue = new Packets(capture.Format, capture.Capacity);
                capture.Start();
                current = queue;
                long check = Environment.TickCount64 + 1000;
                while (!token.IsCancellationRequested)
                {
                    if (Environment.TickCount64 >= check)
                    {
                        if (!DuplicationEngine.EndpointComparer.Equals(id, DefaultId())) break;
                        capture.CheckEndpoint();
                        check = Environment.TickCount64 + 1000;
                    }
                    if (!queue.Read(capture)) capture.WaitForPacket(token);
                }
            }
            catch (Exception ex) when (ex is DuplicationFailure or System.Runtime.InteropServices.COMException
                or InvalidOperationException or UnauthorizedAccessException or ArgumentException)
            {
                current = null;
                token.WaitHandle.WaitOne(500);
            }
            finally { current = null; }
        }
    }

    internal Task Released { get; private set; } = Task.CompletedTask;
    private bool disposed;

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        Released = StopAsync();
    }

    private async Task StopAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        try { await worker.ConfigureAwait(false); }
        finally { stop.Dispose(); }
    }

    internal sealed class Packets(DuplicationFormat format, int capacity) : IDuplicationCapture
    {
        private const int Size = 8;
        private readonly byte[][] data = Enumerable.Range(0, Size)
            .Select(_ => new byte[capacity * format.FrameBytes]).ToArray();
        private readonly MicrophonePacket[] packets = new MicrophonePacket[Size];
        private long head, tail;
        private DuplicationClockSample? clock;
        public DuplicationFormat Format => format;
        public int Capacity => capacity;
        public DuplicationClockSample? ReadClock() => clock;
        public void Start() { }
        public void CheckEndpoint() { }
        public void Dispose() { }

        internal bool Read(IDuplicationCapture source)
        {
            if (tail - Volatile.Read(ref head) >= Size) return false;
            int slot = (int)(tail % Size);
            int frames = source.Capture(data[slot], out bool silent, out bool gap);
            if (frames == 0) return false;
            packets[slot] = new(frames, frames * Format.FrameBytes, silent, gap, Clock: source.ReadClock());
            Volatile.Write(ref tail, tail + 1);
            return true;
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            silent = discontinuity = false;
            if (head == Volatile.Read(ref tail)) return 0;
            int slot = (int)(head % Size);
            var packet = packets[slot];
            silent = packet.Silent;
            discontinuity = packet.Discontinuity;
            clock = packet.Clock;
            if (!silent) data[slot].AsSpan(0, packet.Bytes).CopyTo(buffer);
            Volatile.Write(ref head, head + 1);
            return packet.Frames;
        }
    }
}
