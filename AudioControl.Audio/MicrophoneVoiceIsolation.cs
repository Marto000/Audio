using System.Runtime.CompilerServices;

namespace AudioControl.Audio;

// Causal side chain only. The history never feeds the output. Use the stronger mid band
// for pitch analysis so that opposite polarities in a stereo pair cannot cancel.
internal sealed class MicrophoneVoiceIsolation
{
    private const int Window = 72;
    private const int Hop = 20;
    private const int LagCount = 68; // Up to 5 kHz / 75 Hz, plus index zero.
    private const int History = Window + LagCount;
    private readonly double[] left = new double[History + Hop];
    private readonly double[] right = new double[History + Hop];
    private readonly int stride, shortest, longest, holdHops;
    private readonly double fastFollow, slowFollow;
    private double fastPower, slowPower;
    private int count, position, hold, onset;
    private double slowEnergy;
    private double sumLeft, sumRight;

    public MicrophoneVoiceIsolation(int sampleRate)
    {
        stride = Math.Max(2, (sampleRate + 2000) / 4000);
        var rate = (double)sampleRate / stride; // 3.33–5 kHz for supported inputs.
        shortest = (int)Math.Round(rate / 420);
        longest = (int)Math.Round(rate / 75);
        holdHops = (int)Math.Ceiling(0.085 * rate / Hop);
        fastFollow = 1 - Math.Exp(-1 / (0.001 * sampleRate));
        slowFollow = 1 - Math.Exp(-1 / (0.045 * sampleRate));
        Reset();
    }

    public double Periodicity { get; private set; }
    public bool ProtectVoice => hold > 0;
    public double Attenuation { get; private set; }

    public void Reset()
    {
        Array.Clear(left);
        Array.Clear(right);
        Attenuation = 0.94;
        sumLeft = sumRight = Periodicity = 0;
        slowEnergy = fastPower = slowPower = 0;
        count = hold = onset = 0;
        position = History;
    }

    // Returns true at each analysis hop. Keep partial protection for a new
    // unvoiced onset, but don't open fully for a single impulse or a steady hum.
    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Observe(double midLeft, double midRight, bool stereo, bool rising, bool bassDominant, bool trebleDominant)
    {
        // Don't wait for a complete pitch window to release a rising syllable.
        var power = midLeft * midLeft + midRight * midRight;
        fastPower += fastFollow * (power - fastPower);
        slowPower += slowFollow * (power - slowPower);
        if (fastPower > Math.Max(0.000004, 6 * slowPower) && !trebleDominant && rising)
            Attenuation = 0.12;
        sumLeft += midLeft;
        sumRight += midRight;
        if (++count < stride)
            return false;
        left[position] = sumLeft / stride;
        right[position] = sumRight / stride;
        sumLeft = sumRight = 0;
        count = 0;
        if (++position < left.Length)
            return false;

        var leftEnergy = Energy(left);
        var rightEnergy = stereo ? Energy(right) : 0;
        var mono = rightEnergy > leftEnergy ? right : left;
        var energy = Math.Max(leftEnergy, rightEnergy);
        slowEnergy += 0.045 * (energy - slowEnergy);
        var modulated = energy > slowEnergy * 1.65 || energy < slowEnergy * 0.55;
        if (Analyze(mono, energy) && (!bassDominant || modulated || rising))
            hold = holdHops;
        else if (hold > 0)
            hold--;
        // A persistent rise without harmonic structure is more likely a new background.
        onset = rising ? Math.Min(onset + 1, 8) : 0;
        Attenuation = onset is > 0 and < 8 ? 0.28 : 0.94;
        if (slowPower < 1e-16 && fastPower < 1e-16)
            slowPower = fastPower = 0;
        if (slowEnergy < 1e-16)
            slowEnergy = 0;

        Array.Copy(left, Hop, left, 0, History);
        if (stereo)
            Array.Copy(right, Hop, right, 0, History);
        position = History;
        return true;
    }

    private static double Energy(double[] samples)
    {
        double energy = 0;
        for (var i = samples.Length - Window; i < samples.Length; i++)
            energy += samples[i] * samples[i];
        return energy;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private bool Analyze(double[] samples, double energy)
    {
        Periodicity = 0;
        if (energy < Window * 1e-8)
            return false;

        // Normalized correlation penalizes mismatched energies (clicks). Prefer the
        // shortest near-maximum to avoid choosing multiples of the fundamental.
        Span<double> correlation = stackalloc double[LagCount];
        var start = samples.Length - Window;
        var delayed = energy;
        for (var lag = 1; lag <= longest; lag++)
        {
            var added = samples[start - lag];
            var removed = samples[samples.Length - lag];
            delayed += added * added - removed * removed;
            double dot = 0;
            for (var i = start; i < samples.Length; i++)
                dot += samples[i] * samples[i - lag];
            var value = 2 * dot / (energy + Math.Max(0, delayed));
            correlation[lag] = value;
            if (lag >= shortest)
                Periodicity = Math.Min(1, Math.Max(Periodicity, value));
        }

        if (Periodicity < 0.58)
            return false;
        for (var lag = shortest; lag <= longest; lag++)
        {
            if (correlation[lag] < Periodicity - 0.04 ||
                lag < longest && correlation[lag] < correlation[lag + 1])
                continue;
            // Pure tones invert at half a period. Even harmonics break that symmetry.
            return correlation[lag / 2] > -0.84;
        }
        return false;
    }
}
