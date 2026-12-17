namespace AudioControl.Audio;

// Positions are frames in caller-maintained local epochs, not wall-clock timestamps.
// The ratio maps successive capture frames to the render clock at the same nominal rate.
internal readonly record struct EchoReferenceAlignment(
    long CaptureStart, double RenderAtCaptureStart, double RenderFramesPerCaptureFrame, double DelayRenderFrames);

internal readonly record struct EchoReferenceResult(int Processed, int Bypassed, int DoubleTalk);

/// <summary>Single-owner, mono linear echo experiment for synthetic data.</summary>
internal sealed class MicrophoneEchoReference
{
    internal const int MaximumPacketFrames = 1024;
    internal const int MaximumTaps = 256;
    internal const long MaximumFramePosition = 1L << 40;

    private const double InputPowerFloor = 1e-8;
    private const double StepSize = 0.45;
    private const double MaximumFilterPower = 4;
    private readonly float[] renderHistory;
    private readonly double[] tapHistory;
    private readonly double[] weights;
    private readonly double maximumDelay;
    private readonly int trainingFrames;
    private readonly int hangoverFrames;
    private readonly double detectorFactor;
    private long renderEnd;
    private long renderStart;
    private bool hasRender;
    private long captureEnd = -1;
    private double expectedRenderPosition;
    private int tapHead;
    private int filledTaps;
    private int adaptations;
    private int doubleTalkHold;
    private double renderPower;
    private double capturePower;
    private double estimatePower;
    private double residualPower;
    private double tapPower;

    public MicrophoneEchoReference(int sampleRate, int taps)
    {
        if (sampleRate is < 8000 or > 48000)
            throw new ArgumentOutOfRangeException(nameof(sampleRate));
        if (taps is < 1 or > MaximumTaps)
            throw new ArgumentOutOfRangeException(nameof(taps));

        renderHistory = new float[sampleRate / 2 + 2];
        tapHistory = new double[taps];
        weights = new double[taps];
        maximumDelay = sampleRate / 4d;
        trainingFrames = sampleRate / 10;
        hangoverFrames = sampleRate * 65 / 1000;
        detectorFactor = 1 - Math.Exp(-1d / (sampleRate * 0.008));
    }

    public int BufferBytes => renderHistory.Length * sizeof(float) + 2 * weights.Length * sizeof(double);

    // Replacing a render device requires Reset() before entering its new epoch,
    // even if the device's reported frame positions happen to remain contiguous.
    public void Reset()
    {
        Array.Clear(renderHistory);
        renderEnd = renderStart = 0;
        hasRender = false;
        captureEnd = -1;
        ResetFilter();
    }

    public bool AppendRender(long firstFrame, ReadOnlySpan<float> samples)
    {
        ValidatePacket(firstFrame, samples.Length);
        if (samples.IsEmpty)
            return true;

        foreach (var sample in samples)
        {
            if (!float.IsFinite(sample) || Math.Abs(sample) > 1)
            {
                Reset();
                return false;
            }
        }

        if (hasRender && firstFrame != renderEnd)
            Reset();

        var slot = (int)(firstFrame % renderHistory.Length);
        var contiguous = Math.Min(samples.Length, renderHistory.Length - slot);
        samples[..contiguous].CopyTo(renderHistory.AsSpan(slot));
        samples[contiguous..].CopyTo(renderHistory);
        if (!hasRender)
            renderStart = firstFrame;
        hasRender = true;
        renderEnd = firstFrame + samples.Length;
        renderStart = Math.Max(renderStart, renderEnd - renderHistory.Length);
        return true;
    }

    public EchoReferenceResult Process(ReadOnlySpan<float> capture, Span<float> output, EchoReferenceAlignment alignment)
    {
        ValidatePacket(alignment.CaptureStart, capture.Length);
        if (output.Length < capture.Length)
            throw new ArgumentException("The output must contain the capture packet.", nameof(output));
        if (capture.Overlaps(output, out var offset) && offset != 0)
            throw new ArgumentException("Partially overlapping I/O is unsupported.", nameof(output));
        if (capture.IsEmpty)
            return default;

        var step = alignment.RenderFramesPerCaptureFrame;
        var position = alignment.RenderAtCaptureStart - alignment.DelayRenderFrames;
        if (!double.IsFinite(alignment.RenderAtCaptureStart) ||
            alignment.RenderAtCaptureStart is < 0 or > MaximumFramePosition ||
            !double.IsFinite(step) || step is < 0.999 or > 1.001 ||
            !double.IsFinite(alignment.DelayRenderFrames) ||
            alignment.DelayRenderFrames < 0 || alignment.DelayRenderFrames > maximumDelay)
        {
            captureEnd = -1;
            ResetFilter();
            for (var index = 0; index < capture.Length; index++)
                output[index] = float.IsFinite(capture[index]) ? capture[index] : 0;
            return new(0, capture.Length, 0);
        }

        if (captureEnd != alignment.CaptureStart || Math.Abs(position - expectedRenderPosition) > 0.75)
            ResetFilter();
        captureEnd = alignment.CaptureStart + capture.Length;
        expectedRenderPosition = position + capture.Length * step;

        var processed = 0;
        var doubleTalk = 0;
        for (var index = 0; index < capture.Length; index++)
        {
            var input = capture[index];
            if (!float.IsFinite(input) || Math.Abs(input) > 1 ||
                !TryReadRender(position + index * step, out var reference))
            {
                if (filledTaps != 0)
                    ResetFilter();
                output[index] = float.IsFinite(input) ? input : 0;
                continue;
            }

            output[index] = Cancel(input, reference, ref processed, ref doubleTalk);
        }

        return new(processed, capture.Length - processed, doubleTalk);
    }

    private float Cancel(float input, double reference, ref int processed, ref int doubleTalk)
    {
        tapHead = tapHead == 0 ? tapHistory.Length - 1 : tapHead - 1;
        var old = tapHistory[tapHead];
        tapHistory[tapHead] = reference;
        tapPower += reference * reference - old * old;
        if (filledTaps < tapHistory.Length)
            filledTaps++;

        renderPower += detectorFactor * (reference * reference - renderPower);
        capturePower += detectorFactor * ((double)input * input - capturePower);
        if (filledTaps < tapHistory.Length)
            return input;

        var firstSegment = tapHistory.Length - tapHead;
        var prediction = 0d;
        for (var index = 0; index < firstSegment; index++)
            prediction += weights[index] * tapHistory[tapHead + index];
        for (var index = firstSegment; index < weights.Length; index++)
            prediction += weights[index] * tapHistory[index - firstSegment];

        var error = input - prediction;
        if (!double.IsFinite(error) || Math.Abs(prediction) > 2)
        {
            ResetFilter();
            return input;
        }

        estimatePower += detectorFactor * (prediction * prediction - estimatePower);
        // Compare with the previous residual envelope before adapting. Waiting
        // for its slower average can corrupt a converged filter at speech onset.
        var instantResidual = error * error;
        var suddenResidual = adaptations == trainingFrames &&
            instantResidual > Math.Max(1e-6, Math.Max(9 * residualPower, 0.02 * estimatePower));
        residualPower += detectorFactor * (instantResidual - residualPower);
        if (capturePower > Math.Max(InputPowerFloor, 4 * renderPower) ||
            (adaptations == trainingFrames && (suddenResidual ||
                capturePower > 1.4 * estimatePower)))
            doubleTalkHold = hangoverFrames;

        if (doubleTalkHold > 0)
        {
            doubleTalkHold--;
            doubleTalk++;
        }
        else if (tapPower > InputPowerFloor * weights.Length)
        {
            // Once trained, track slowly so a quiet near-end syllable below the
            // double-talk threshold cannot rapidly rewrite the acoustic path.
            double step = adaptations < trainingFrames ? StepSize : StepSize / 10;
            var scale = step * error / (tapPower + 1e-6);
            var weightPower = 0d;
            for (var index = 0; index < firstSegment; index++)
            {
                var value = weights[index] += scale * tapHistory[tapHead + index];
                weightPower += value * value;
            }
            for (var index = firstSegment; index < weights.Length; index++)
            {
                var value = weights[index] += scale * tapHistory[index - firstSegment];
                weightPower += value * value;
            }
            if (!double.IsFinite(weightPower) || weightPower > MaximumFilterPower)
            {
                ResetFilter();
                return input;
            }
            if (adaptations < trainingFrames)
                adaptations++;
        }

        if (Math.Abs(error) > 1)
            return input;

        processed++;
        return (float)error;
    }

    internal bool TryReadRender(double position, out double sample)
    {
        sample = 0;
        if (!hasRender || !double.IsFinite(position) || position < renderStart || position >= renderEnd)
            return false;

        var frame = (long)position;
        var fraction = position - frame;
        if (fraction > 0 && frame + 1 == renderEnd)
            return false;

        var slot = (int)(frame % renderHistory.Length);
        var left = (double)renderHistory[slot];
        sample = fraction == 0 ? left :
            left + (renderHistory[slot + 1 == renderHistory.Length ? 0 : slot + 1] - left) * fraction;
        return true;
    }

    private void ResetFilter()
    {
        Array.Clear(tapHistory);
        Array.Clear(weights);
        tapHead = filledTaps = adaptations = doubleTalkHold = 0;
        renderPower = capturePower = estimatePower = residualPower = tapPower = 0;
    }

    private static void ValidatePacket(long firstFrame, int frames)
    {
        if (frames > MaximumPacketFrames)
            throw new ArgumentOutOfRangeException(nameof(frames));
        if (firstFrame < 0 || firstFrame > MaximumFramePosition - frames)
            throw new ArgumentOutOfRangeException(nameof(firstFrame));
    }
}
