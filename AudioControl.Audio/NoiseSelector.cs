using AudioControl.Core;

namespace AudioControl.Audio;

internal readonly record struct NoiseMix(double Native, double Direct, double Dsp)
{
    public static NoiseMix Dry => new(0, 1, 0);
    public double Apply(double native, double input, double dsp) => Native * native + Direct * input + Dsp * dsp;
}

internal sealed class NoiseSelector
{
    private int count;
    private double power, floor, wet, route;
    public double Floor => floor;
    public double Wet => wet;
    public bool Neural { get; private set; }

    public NoiseMix Select(ReadOnlySpan<float> input, SuppressionMode mode)
    {
        double energy = 0, high = 0;
        foreach (float x in input) energy += x * x;
        // The second difference rejects voiced low frequencies. Noise power gain is 1 + 4 + 1.
        for (int i = 2; i < input.Length; i++)
        {
            double d = input[i] - 2d * input[i - 1] + input[i - 2];
            high += d * d;
        }
        count = Math.Min(100, count + 1);
        high /= 6;
        floor += ((floor > 1e-10 ? Math.Min(high, 5 * floor) : high) - floor) / count;
        power += (energy - power) / Math.Min(count, 40);
        double confidence = Math.Clamp((count - 20) / 80d, 0, 1);
        double ratio = floor < 1e-10 ? double.PositiveInfinity : power / floor;
        double target = confidence * Math.Clamp((12 - ratio) / 8, 0, 1);
        wet += Math.Clamp(target - wet, -0.25, 0.05);
        Neural = mode == SuppressionMode.Neural ||
            (mode == SuppressionMode.Automatic && ratio < (Neural ? 15 : 7));
        route += Math.Clamp((Neural ? 1 : 0) - route, -0.1, 0.1);
        if (mode == SuppressionMode.Conventional) return new(0, 0, 1);
        if (mode == SuppressionMode.Neural) return new(wet, 1 - wet, 0);
        // Prefer conventional DSP in cleaner speech. Limit residual broadband energy in gaps.
        var gain = Math.Clamp(1 - high / Math.Max(energy, 1e-12), 0.4, 1);
        return new(route * wet, 1 - confidence + route * (confidence - wet), (1 - route) * confidence * gain);
    }
}
