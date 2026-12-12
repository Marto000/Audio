namespace AudioControl.Audio;

// Advances once per output frame, so all channels share the same multiplier.
internal struct DuplicationGainRamp
{
    private readonly int rampFrames;
    private float current;
    private float start;
    private float target;
    private int remaining;

    public DuplicationGainRamp(int sampleRate, float initialGain)
    {
        rampFrames = sampleRate / 100; // 10 ms in either supported format.
        current = target = Limit(initialGain);
    }

    public void Retarget(float gain)
    {
        gain = Limit(gain);
        if (gain == target)
            return;

        start = current;
        target = gain;
        remaining = current == target ? 0 : rampFrames;
    }

    public void FadeIn()
    {
        start = current = 0;
        remaining = target == 0 ? 0 : rampFrames;
    }

    public float Next()
    {
        if (remaining > 0)
            Advance(1);
        return current;
    }

    public void Advance(int frames)
    {
        if (remaining == 0)
            return;

        remaining = Math.Max(0, remaining - frames);
        current = remaining == 0 ? target : start + (target - start) * ((rampFrames - remaining) / (float)rampFrames);
    }

    private static float Limit(float gain) => float.IsFinite(gain) ? Math.Clamp(gain, 0f, 1f) : 0f;
}
