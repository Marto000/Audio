using System.Runtime.InteropServices;
using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IProcessedAudioSink
{
    void Write(ReadOnlySpan<float> samples, MicrophonePacket packet);
    void Invalidate();
}

// Owned jointly by one producer and one consumer. The producer never waits for the consumer.
internal sealed class VirtualMicrophoneBuffer(DuplicationFormat source, DuplicationFormat destination,
    object? synchronization = null, bool lowLatency = false)
{
    internal const int MaximumMs = 100;
    private const ulong MaximumAge = MaximumMs * DuplicationTime.UnitsPerSecond / 1000;
    private const ulong ControlPeriod = DuplicationTime.UnitsPerSecond / 4;
    private static DuplicationLatencySettings Settings(bool lowLatency) =>
        DuplicationLatencySettings.For(lowLatency ? DuplicationLatencyProfile.Low : DuplicationLatencyProfile.Balanced);
    private readonly object gate = synchronization ?? new();
    private readonly DuplicationPcmBuffer buffer = new(source, destination, destination.SampleRate * MaximumMs / 1000,
        trackAdmission: true);
    private readonly DuplicationClockEstimator sourceClock = new(source.SampleRate);
    private readonly DuplicationClockEstimator renderClock = new(destination.SampleRate);
    private readonly DuplicationDriftController controller = new(Settings(lowLatency), true);
    private DuplicationGainRamp gain = new(destination.SampleRate, 1);
    private readonly int prefill = destination.SampleRate * Settings(lowLatency).TargetMs / 1000;
    private long epoch;
    private long appliedEpoch;
    private long droppedSource;
    private long silence;
    private ulong lastControl;
    private bool primed;
    private bool wasSilent;
    private double? drift;

    public long Epoch => Volatile.Read(ref epoch);
    public void Invalidate() => Interlocked.Increment(ref epoch);

    public void Add(ReadOnlySpan<float> pcm, MicrophonePacket packet, ulong now)
    {
        if (packet.Frames <= 0)
            return;

        if (!Monitor.TryEnter(gate))
        {
            Interlocked.Add(ref droppedSource, packet.Frames);
            Invalidate();
            return;
        }

        try
        {
            var current = Epoch;
            Synchronize(current);
            if (Expired(now))
                Reset();
            if (packet.TimestampError)
                sourceClock.Reset(DuplicationClockState.Invalid);
            else
                sourceClock.Observe(packet.Clock, now);

            // Never interpolate across a WASAPI silence boundary using a previous voice sample.
            if (wasSilent != packet.Silent || IsExpired(buffer.PreviousAdmission, now))
                buffer.ResetInterpolation();
            wasSilent = packet.Silent;
            buffer.Add(MemoryMarshal.AsBytes(pcm), packet.Frames, packet.Silent, false, now);
        }
        finally { Monitor.Exit(gate); }
    }

    public (long Epoch, bool Primed, bool Silent, VirtualMicrophoneMetrics Metrics) Take(
        Span<byte> pcm, DuplicationClockSample? clock, int padding, ulong now)
    {
        lock (gate)
        {
            var current = Epoch;
            Synchronize(current);
            if (Expired(now))
                Reset();

            renderClock.Observe(clock, now);
            if (lastControl == 0)
                lastControl = now;
            if (now - lastControl >= ControlPeriod)
            {
                drift = DuplicationClockEstimator.RelativeDrift(sourceClock.Read(now), renderClock.Read(now));
                controller.Update(Milliseconds(buffer.Count), (now - lastControl) / (double)DuplicationTime.UnitsPerSecond,
                    drift, primed);
                buffer.SetCorrection(controller.CorrectionPpm);
                lastControl = now;
            }

            var frames = pcm.Length / destination.FrameBytes;
            var available = buffer.Count;
            var age = Age(now);
            var expected = (primed || available >= Math.Max(prefill, frames)) ? Math.Min(available, frames) : 0;
            primed = buffer.RenderBlock(pcm, ref gain, prefill, primed);
            if (expected > 0 && !primed)
                buffer.ResetInterpolation();
            silence += frames - expected;
            return (current, primed, expected == 0, new(Milliseconds(buffer.Count), Milliseconds(padding),
                controller.CorrectionPpm, drift, Interlocked.Read(ref droppedSource), buffer.Dropped, silence, age));
        }
    }

    public void Clear()
    {
        lock (gate)
            Reset();
    }

    private bool Expired(ulong now) => buffer.Count > 0 && IsExpired(buffer.OldestAdmission, now);

    private static bool IsExpired(ulong admission, ulong now) =>
        admission != 0 && (now < admission || now - admission >= MaximumAge);

    private double Age(ulong now) => buffer.Count == 0 || now < buffer.OldestAdmission ? 0 : (now - buffer.OldestAdmission) / 10_000d;

    private double Milliseconds(int frames) => frames * 1000d / destination.SampleRate;

    private void Synchronize(long value)
    {
        if (appliedEpoch == value)
            return;
        Reset();
        appliedEpoch = value;
    }

    private void Reset()
    {
        buffer.Clear();
        sourceClock.Reset();
        renderClock.Reset();
        controller.Reset();
        buffer.SetCorrection(0);
        gain.FadeIn();
        lastControl = 0;
        primed = wasSilent = false;
        drift = null;
    }
}
