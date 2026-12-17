using AudioControl.Core;

namespace AudioControl.Audio;

// Single-owner evaluation path. Never opens a device. Pull loopback on its owning
// worker; Process receives a decoded mono packet and never waits for the other stream.
internal sealed class EchoPlaybackReference
{
    internal const int Rate = 48000;
    internal const int Hop = Rate / 100;
    private const int MaxDelay = Rate / 4;
    private const int LagsPerPacket = 1001;
    private readonly MicrophoneEchoReference filter = new(Rate, 96);
    private readonly DuplicationClockEstimator render = new(Rate), capture = new(Rate);
    private readonly float[] mono = new float[MicrophoneEchoReference.MaximumPacketFrames];
    private readonly byte[] pcm = new byte[Rate / 10 * 8];
    private IDuplicationCapture? source;
    private long? captureEpoch;
    private DuplicationClockSample lastRender;
    private ulong nextRender, nextCapture, lastCaptureTime;
    private int lag, bestLag, candidate = -1, confirmations;
    private double peak, runnerUp;
    private double? predictedRender;

    private readonly float[] aligned = new float[Hop];
    public ReadOnlySpan<float> Playback => HasPlayback ? aligned : default;
    public bool HasPlayback { get; private set; }
    public int BufferDelayMs { get; private set; }
    public int? DelayFrames { get; private set; }
    public double? Ratio { get; private set; }

    // The owner assigns a new session number whenever it reopens capture.
    public void Reset()
    {
        HasPlayback = false;
        Array.Clear(aligned);
        filter.Reset();
        render.Reset();
        capture.Reset();
        source = null;
        captureEpoch = null;
        lastRender = default;
        nextRender = nextCapture = lastCaptureTime = 0;
        lag = bestLag = confirmations = 0;
        candidate = -1;
        peak = runnerUp = 0;
        Ratio = predictedRender = null;
        DelayFrames = null;
        Array.Clear(pcm);
        Array.Clear(mono);
    }

    // One GetNextPacketSize/GetBuffer pair at most. No WaitForPacket or unbounded drain.
    public bool TryReadPlayback(IDuplicationCapture stream, ulong now)
    {
        if (!ReferenceEquals(stream, source))
        {
            Reset();
            source = stream;
        }
        var format = stream.Format;
        if (!format.Supported || format.SampleRate != Rate || stream.Capacity is <= 0 or > Rate / 10)
            return Invalidate();
        int frames;
        bool silent, gap;
        try { frames = stream.Capture(pcm, out silent, out gap); }
        catch (DuplicationFailure) { return Invalidate(); }
        if (frames == 0) return false;
        if (frames < 0 || frames > stream.Capacity || gap ||
            stream.ReadClock() is not { } clock || !Valid(clock, now) ||
            (nextRender != 0 && (clock.Position != nextRender || clock.Timestamp100ns <= lastRender.Timestamp100ns)))
            return Invalidate();

        lastRender = clock;
        nextRender = clock.Position + (ulong)frames;
        render.Observe(clock, now);
        int width = format.Bits / 8;
        for (int first = 0; first < frames; first += mono.Length)
        {
            var block = mono.AsSpan(0, Math.Min(mono.Length, frames - first));
            for (int i = 0; i < block.Length; i++)
            {
                if (silent) { block[i] = 0; continue; }
                int offset = (first + i) * format.FrameBytes;
                float left = DuplicationPcmBuffer.Decode(pcm.AsSpan(offset, width), format);
                block[i] = format.Channels == 1 ? left :
                    (left + DuplicationPcmBuffer.Decode(pcm.AsSpan(offset + width, width), format)) * 0.5f;
            }
            if (!filter.AppendRender((long)clock.Position + first, block)) return Invalidate();
        }
        return true;
    }

    public EchoReferenceResult Process(long session, MicrophonePacket packet, ReadOnlySpan<float> input, Span<float> output, ulong now)
    {
        HasPlayback = false;
        if (input.Overlaps(output, out int offset) && offset != 0) throw new ArgumentException("Partial overlap.");
        if (input.Length != Hop || output.Length < Hop) throw new ArgumentException("Expected 10 ms mono at 48 kHz.");
        if ((captureEpoch.HasValue && captureEpoch != session) || packet.Frames != Hop || packet.Discontinuity || packet.TimestampError || packet.Silent ||
            packet.Clock is not { } mic || !Valid(mic, now) ||
            (nextCapture != 0 && (mic.Position != nextCapture || mic.Timestamp100ns <= lastCaptureTime)) ||
            lastRender.Timestamp100ns == 0 || !Valid(lastRender, now))
        {
            Reset();
            if (packet.Silent) output[..Hop].Clear();
            else CopyFinite(input, output);
            return new(0, Hop, 0);
        }

        captureEpoch = session;
        nextCapture = mic.Position + Hop;
        lastCaptureTime = mic.Timestamp100ns;
        capture.Observe(mic, now);
        var playbackRate = render.Read(now).EffectiveSampleRate;
        Ratio = playbackRate / capture.Read(now).EffectiveSampleRate;
        if (Ratio is not (>= 0.999 and <= 1.001))
        {
            if (predictedRender.HasValue) Reset();
            CopyFinite(input, output);
            return new(0, Hop, 0);
        }

        // GetBuffer QPC is already in 100 ns units. Device frame origins are unrelated.
        double atStart = lastRender.Position + ((double)mic.Timestamp100ns - lastRender.Timestamp100ns)
            * playbackRate!.Value / DuplicationTime.UnitsPerSecond;
        // Suppress packet timestamp jitter without hiding an epoch jump. The FIR
        // cannot preserve its state if its reference moves a whole sample at once.
        if (predictedRender is double expected)
        {
            double error = atStart - expected;
            if (Math.Abs(error) > Rate * 0.002)
            {
                Reset();
                CopyFinite(input, output);
                return new(0, Hop, 0);
            }
            atStart = expected + Math.Clamp(error / 100, -0.1, 0.1);
        }
        predictedRender = atStart + Hop * Ratio.Value;
        Search(input, atStart, Ratio.Value);
        if (DelayFrames is not int delay)
        {
            CopyFinite(input, output);
            return new(0, Hop, 0);
        }
        // Feed AEC3 on the capture clock. Keep up to 20 ms of acoustic delay for its
        // internal estimator; do not subtract that delay again in the native bridge.
        BufferDelayMs = Math.Min(20, delay / (Rate / 1000));
        var origin = atStart - delay + BufferDelayMs * (Rate / 1000) * Ratio.Value;
        for (int i = 0; i < Hop; ++i)
        {
            if (!filter.TryReadRender(origin + i * Ratio.Value, out double value)) break;
            aligned[i] = (float)value;
            if (i == Hop - 1) HasPlayback = true;
        }
        // Leave headroom for fractional lag and short earlier paths in the causal FIR.
        return filter.Process(input, output, new((long)mic.Position, atStart, Ratio.Value, Math.Max(0, delay - 8)));
    }

    private void Search(ReadOnlySpan<float> input, double start, double step)
    {
        // Spread the 250 ms search over 12 calls. Evaluate both polarities and
        // reject periodic ambiguity. Never promote a peak observed in only one sweep.
        int end = Math.Min(MaxDelay + 1, lag + LagsPerPacket);
        for (; lag < end; lag++)
        {
            double xx = 0, yy = 0, xy = 0;
            for (int i = 0; i < Hop; i += 6)
            {
                if (!filter.TryReadRender(start + i * step - lag, out var x)) { xx = 0; break; }
                double y = input[i];
                xx += x * x;
                yy += y * y;
                xy += x * y;
            }
            if (xx < 1e-6 || yy < 1e-6) continue;
            double score = xy * xy / (xx * yy);
            if (score > peak)
            {
                if (Math.Abs(bestLag - lag) > 2) runnerUp = peak;
                peak = score;
                bestLag = lag;
            }
            else if (Math.Abs(bestLag - lag) > 2) runnerUp = Math.Max(score, runnerUp);
        }
        if (lag <= MaxDelay) return;
        if (peak > 0.38 && peak > runnerUp * 1.5)
        {
            if (Math.Abs(candidate - bestLag) > 1 || candidate < 0)
            {
                candidate = bestLag;
                confirmations = 0;
            }
            if (++confirmations >= 2 && (DelayFrames is null || Math.Abs(DelayFrames.Value - candidate) > 1))
                DelayFrames = candidate;
        }
        else confirmations = 0;
        lag = 0;
        peak = runnerUp = 0;
    }

    private static bool Valid(DuplicationClockSample clock, ulong now) =>
        clock.Frequency == Rate && clock.Position <= MicrophoneEchoReference.MaximumFramePosition - Rate / 10 &&
        clock.Timestamp100ns != 0 && clock.Timestamp100ns <= now && now - clock.Timestamp100ns <= 1_000_000;

    private bool Invalidate() { Reset(); return false; }

    private static void CopyFinite(ReadOnlySpan<float> input, Span<float> output)
    {
        for (int i = 0; i < input.Length; i++) output[i] = float.IsFinite(input[i]) ? input[i] : 0;
    }
}
