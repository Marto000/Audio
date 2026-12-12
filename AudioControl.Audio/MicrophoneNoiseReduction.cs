using System.Runtime.CompilerServices;

namespace AudioControl.Audio;

// Complementary first-order bands with a slowly adapting, linked noise estimate.
// The state is local to one capture and stores no sample blocks.
internal sealed class MicrophoneNoiseReduction
{
    private const int MinimumWindowUpdates = 8;
    private const double MaximumNoisePower = 0.00065; // RMS 0.0255, approximately -32 dBFS per band.
    private const double PowerEpsilon = 1e-14;
    private readonly int channels;
    private readonly int updateFrames;
    private readonly double lowPass;
    private readonly double upperCutoffWeight;
    private readonly double powerWeight;
    private readonly double attenuationWeight;
    private readonly double recoveryWeight;
    private readonly double intensityWeight;
    private readonly double onsetWeight;
    private Channel first;
    private Channel second;
    private Band low;
    private Band middle;
    private Band high;
    private int framesUntilUpdate;
    private int minimumUpdates;
    private double appliedIntensity;

    public MicrophoneNoiseReduction(int sampleRate, int channels)
    {
        this.channels = channels;
        updateFrames = Math.Max(1, sampleRate / 100);
        lowPass = 1 - Math.Exp(-2 * Math.PI * 220 / sampleRate);
        upperCutoffWeight = 1 - Math.Exp(-2 * Math.PI * 1750 / sampleRate);
        powerWeight = Weight(sampleRate, 0.018);
        attenuationWeight = Weight(sampleRate, 0.050);
        recoveryWeight = Weight(sampleRate, 0.008);
        onsetWeight = Weight(sampleRate, 0.002);
        intensityWeight = Weight(sampleRate, 0.020);
        Reset();
    }

    private static double Weight(int sampleRate, double seconds) => 1 - Math.Exp(-1 / (sampleRate * seconds));

    public void ClearSamples() => first = second = default;

    public void Reset()
    {
        ClearSamples();
        low = middle = high = new Band();
        framesUntilUpdate = updateFrames;
        minimumUpdates = 0;
        appliedIntensity = 0;
    }

    public bool IsBypassed => appliedIntensity == 0;

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Process(Span<double> frame, double intensity, bool smoothBypass = false)
    {
        if (intensity == 0 && IsBypassed)
            return;

        appliedIntensity += (intensity - appliedIntensity) * intensityWeight;
        if (intensity == 0 && (!smoothBypass || appliedIntensity < 1e-4))
        {
            Reset();
            return;
        }

        var left = first.Split(frame[0], lowPass, upperCutoffWeight);
        var right = channels == 2 ? second.Split(frame[1], lowPass, upperCutoffWeight) : default;
        var normalizer = channels == 2 ? 0.5 : 1;
        low.Observe((left.Low * left.Low + right.Low * right.Low) * normalizer, powerWeight);
        middle.Observe((left.Middle * left.Middle + right.Middle * right.Middle) * normalizer, powerWeight);
        high.Observe((left.High * left.High + right.High * right.High) * normalizer, powerWeight);
        if (--framesUntilUpdate == 0)
        {
            framesUntilUpdate = updateFrames;
            var rotate = ++minimumUpdates == MinimumWindowUpdates;
            low.Update(rotate);
            middle.Update(rotate);
            high.Update(rotate);
            if (rotate)
                minimumUpdates = 0;
        }

        var lowAmount = low.Advance(attenuationWeight, recoveryWeight, onsetWeight) * appliedIntensity;
        var middleAmount = middle.Advance(attenuationWeight, recoveryWeight, onsetWeight) * appliedIntensity;
        var highAmount = high.Advance(attenuationWeight, recoveryWeight, onsetWeight) * appliedIntensity;
        frame[0] -= left.Low * lowAmount + left.Middle * middleAmount + left.High * highAmount;
        if (channels == 2)
            frame[1] -= right.Low * lowAmount + right.Middle * middleAmount + right.High * highAmount;
    }

    private readonly record struct Bands(double Low, double Middle, double High);

    private struct Channel
    {
        private double low;
        private double upper;

        public Bands Split(double input, double lowWeight, double upperWeight)
        {
            low += (input - low) * lowWeight;
            upper += (input - upper) * upperWeight;
            if (input == 0)
            {
                // Prevent a decaying filter tail from leaving subnormal state in sustained silence.
                if (Math.Abs(low) < PowerEpsilon)
                    low = 0;
                if (Math.Abs(upper) < PowerEpsilon)
                    upper = 0;
            }
            return new(low, upper - low, input - upper);
        }
    }

    private struct Band()
    {
        private double power;
        private double minimum = double.PositiveInfinity;
        private double previousMinimum = double.PositiveInfinity;
        private double noise;
        private double target;
        private double amount;

        public void Observe(double currentPower, double weight)
        {
            power += (currentPower - power) * weight;
            if (currentPower == 0 && power < PowerEpsilon)
                power = 0;
        }

        public void Update(bool rotate)
        {
            minimum = Math.Min(minimum, power);
            var baseline = Math.Min(minimum, previousMinimum);
            if (rotate)
            {
                previousMinimum = minimum;
                minimum = double.PositiveInfinity;
            }

            var estimate = Math.Min(MaximumNoisePower, baseline);
            // A large rise relative to an established floor may be speech. Learn it more slowly,
            // while allowing a persistent new background to become the floor over time.
            var weight = estimate <= noise ? 0.18 : noise > PowerEpsilon && estimate > 3 * noise ? 0.005 : 0.045;
            noise += (estimate - noise) * weight;
            var fraction = Math.Clamp((noise / Math.Max(power, PowerEpsilon) - 0.14) / 0.72, 0, 1);
            target = 0.8 * fraction * fraction * (3 - 2 * fraction);
            if (noise < PowerEpsilon)
                noise = 0;
            if (target == 0 && amount < PowerEpsilon)
                amount = 0;
        }

        public double Advance(double attenuationWeight, double recoveryWeight, double onsetWeight)
        {
            // Recover quickly on a clear foreground onset, even between 10 ms floor updates.
            if (power > 8 * Math.Max(noise, PowerEpsilon))
                amount -= amount * onsetWeight;
            else
                amount += (target - amount) * (target > amount ? attenuationWeight : recoveryWeight);
            return amount;
        }
    }
}
