using AudioControl.Core;

namespace AudioControl.Audio;

// Reblock independent WASAPI packets without assuming a 10 ms device period.
internal sealed class EchoStream : IDisposable
{
    internal const int Delay = 480 * (EchoExchange.Reserve + 1) + EchoSelector.Delay;
    private readonly EchoPlaybackReference path = new();
    private readonly EchoPlayback? playback;
    private readonly EchoWorker worker;
    private readonly float[] mic = new float[480], nlms = new float[480], output = new float[480];
    private int index;
    private DuplicationClockSample? start;
    private ulong? expected;
    private bool invalid;
    private int priming, fade;
    private bool badPacket;
    private IDuplicationCapture? previous;

    internal EchoStream(bool live, EchoWorker? testWorker = null, bool usePlayback = true)
    {
        worker = testWorker ?? new EchoWorker();
        if (testWorker is null && usePlayback) playback = new();
        priming = live ? Delay : 0;
        fade = live ? 0 : 480;
    }

    public EchoStatus Status => !path.DelayFrames.HasValue ? EchoStatus.Waiting :
        worker.Exchange.Active ? EchoStatus.Hybrid : EchoStatus.Nlms;

    internal void Begin(MicrophonePacket packet, IDuplicationCapture? simulated = null, ulong? timestamp = null)
    {
        var reference = simulated ?? playback?.Current;
        ulong now = timestamp ?? DuplicationTime.Now;
        if (reference is null && previous is not null) path.Reset();
        previous = reference;
        if (reference is not null)
        {
            for (int i = 0; i < 8; i++)
                if (!path.TryReadPlayback(reference, now)) break;
        }
        if (packet.TimestampError || packet.Silent || packet.Clock is not { Frequency: 48000 } clock)
        {
            invalid = badPacket = true;
            expected = null;
        }
        else
        {
            badPacket = false;
            if (expected.HasValue && expected != clock.Position) invalid = true;
            expected = clock.Position + (ulong)packet.Frames;
        }
    }

    internal double Process(double value, MicrophonePacket packet, int offset, ulong? timestamp = null)
    {
        if (index == 0 && packet.Clock is { } clock)
            start = new(clock.Position + (ulong)offset, clock.Frequency,
                clock.Timestamp100ns + (ulong)offset * DuplicationTime.UnitsPerSecond / 48000);
        mic[index] = (float)Math.Clamp(value, -1, 1);
        double sample = output[index++];
        if (index == 480)
        {
            var metrics = path.Process(1, new(480, 1920, Clock: invalid || badPacket ? null : start),
                mic, nlms, timestamp ?? DuplicationTime.Now);
            worker.Exchange.Render(path.Playback, path.BufferDelayMs, mic, nlms, metrics.DoubleTalk, output);
            index = 0;
            invalid = badPacket && offset + 1 < packet.Frames;
            start = null;
        }
        if (priming > 0) { priming--; return value; }
        return fade < 480 ? value + (sample - value) * ++fade / 480 : sample;
    }

    internal Task Completion => playback is null ? worker.Released : Task.WhenAll(worker.Released, playback.Released);

    public void Dispose()
    {
        playback?.Dispose();
        worker.Dispose();
        path.Reset();
        Array.Clear(mic);
        Array.Clear(nlms);
        Array.Clear(output);
    }
}
