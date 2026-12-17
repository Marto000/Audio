namespace AudioControl.Audio;

// Evaluation only. One instance per synchronized 48 kHz session.
internal sealed class EchoSelector
{
    // At 48 kHz the measured AEC3 split/filter/merge path lags direct NLMS by about 9 ms.
    internal const int Delay = 432;
    private readonly float[] history = new float[Delay];
    private int cursor, hold, warmup;
    private double weight;

    public bool Active => weight > 0;

    public void Reset()
    {
        Array.Clear(history);
        cursor = hold = warmup = 0;
        weight = 0;
    }

    public void Select(ReadOnlySpan<float> nlms, ReadOnlySpan<float> native,
        int doubleTalkFrames, Span<float> output)
    {
        if (nlms.Length != EchoPlaybackReference.Hop || output.Length != nlms.Length ||
            (!native.IsEmpty && native.Length != nlms.Length)) throw new ArgumentException("Expected 10 ms.");
        bool valid = !native.IsEmpty;
        foreach (float x in native) valid &= float.IsFinite(x);
        if (!valid) { weight = 0; warmup = 0; }
        else if (warmup < 50) warmup++;
        if (doubleTalkFrames > 0) hold = 15;
        else if (hold > 0) hold--;
        double target = valid && hold == 0 && warmup >= 50 ? Math.Min(weight + 0.1, 1) : 0;
        // Protect the onset of a near-end syllable within 1 ms. Return slowly.
        int ramp = target < weight ? 48 : nlms.Length;
        for (int i = 0; i < nlms.Length; i++)
        {
            float delayed = history[cursor];
            history[cursor] = nlms[i];
            cursor = (cursor + 1) % Delay;
            var mix = weight + (target - weight) * Math.Min(i + 1, ramp) / ramp;
            output[i] = valid ? (float)(delayed + mix * (native[i] - delayed)) : delayed;
        }
        weight = target;
    }
}
