using System.Runtime.CompilerServices;

namespace AudioControl.Audio;

// Complementary first-order bands with a slowly adapting, linked noise estimate.
// Both modes share one split, one floor estimate and one gain per band.
internal sealed class MicrophoneNoiseReduction
{
    private const int MinimumWindowUpdates = 8;
    private const double MaximumNoisePower = 0.00065; // RMS 0.0255, approximately -32 dBFS per band.
    private const double PowerEpsilon = 1e-14;
    private readonly MicrophoneVoiceIsolation isolation;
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
    private double lowResidual, midResidual, highResidual;

    public MicrophoneNoiseReduction(int sampleRate, int channels)
    {
        isolation = new(sampleRate);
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

    public bool Isolating { get; private set; }
    public double Periodicity => isolation.Periodicity;
    public double MidGain => 1 - middle.Amount * appliedIntensity;
    public bool AllowBoost => !Isolating || isolation.ProtectVoice;

    public void SetIsolation(bool enabled)
    {
        if (enabled == Isolating)
            return;
        isolation.Reset();
        Isolating = enabled;
    }

    public void ClearSamples()
    {
        first = second = default;
        if (Isolating)
            isolation.Reset();
    }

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
            low.Update(rotate, Isolating ? 0.8 : 0.88);
            middle.Update(rotate);
            high.Update(rotate);
            if (rotate)
                minimumUpdates = 0;
        }

        if (Isolating && isolation.Observe(left.Middle, right.Middle, channels == 2, middle.Rising || high.Rising,
                low.Power > 3 * middle.Power, high.Power > 2 * middle.Power) && isolation.ProtectVoice)
        {
            // Back off on clean periodic signals. Retain suppression when the estimated
            // rumble or hiss is significant relative to the useful mid band.
            var residual = 1 - Math.Clamp((isolation.Periodicity - 0.7) * 3, 0, 0.9);
            var inverseMid = 1 / Math.Max(middle.Power, PowerEpsilon);
            lowResidual = Math.Clamp(low.Noise * inverseMid - 2, residual, 1);
            midResidual = 0.25 * residual;
            highResidual = Math.Clamp((high.Noise * inverseMid - 0.12) * 3, residual, 1);
        }
        var lowAmount = Advance(ref low, lowResidual);
        var middleAmount = Advance(ref middle, midResidual);
        var highAmount = Advance(ref high, highResidual);
        frame[0] -= left.Low * lowAmount + left.Middle * middleAmount + left.High * highAmount;
        if (channels == 2)
            frame[1] -= right.Low * lowAmount + right.Middle * middleAmount + right.High * highAmount;
    }

    [MethodImpl(MethodImplOptions.AggressiveInlining)]
    private double Advance(ref Band band, double residual)
    {
        if (Isolating)
        {
            var target = isolation.ProtectVoice ? residual * band.Target : isolation.Attenuation;
            band.Follow(target, attenuationWeight, onsetWeight);
        }
        else
            band.Advance(attenuationWeight, recoveryWeight, onsetWeight);
        return band.Amount * appliedIntensity;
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
        public double Target { get; private set; }
        public double Amount { get; private set; }
        public readonly double Power => power;
        public readonly double Noise => noise;
        public readonly bool Rising => power > 8 * Math.Max(noise, PowerEpsilon);

        public void Observe(double currentPower, double weight)
        {
            power += (currentPower - power) * weight;
            if (currentPower == 0 && power < PowerEpsilon)
                power = 0;
        }

        private int onsetHold;
        public void Update(bool rotate, double depth = 0.8)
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
            // Protect syllable tails for 60 ms after a clear onset. Keep the isolation path independent.
            onsetHold = Rising ? 6 : Math.Max(0, onsetHold - 1);
            Target = depth * fraction * fraction * (3 - 2 * fraction);
            if (noise < PowerEpsilon)
                noise = 0;
            if (Target == 0 && Amount < PowerEpsilon)
                Amount = 0;
        }

        public void Advance(double attenuationWeight, double recoveryWeight, double onsetWeight)
        {
            if (Rising || onsetHold > 0)
                Amount -= Amount * onsetWeight;
            else
                Follow(Target, attenuationWeight, recoveryWeight);
        }

        public void Follow(double target, double attenuationWeight, double recoveryWeight) =>
            Amount += (target - Amount) * (target > Amount ? attenuationWeight : recoveryWeight);
    }
}
