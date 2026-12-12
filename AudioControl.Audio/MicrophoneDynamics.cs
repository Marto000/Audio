using System.Runtime.CompilerServices;
using AudioControl.Core;

namespace AudioControl.Audio;

// Linked-channel dynamics in sample order: trim, AGC, compressor, sample limiter.
internal sealed class MicrophoneDynamics
{
    private const double AutomaticMinimumPower = 0.00001584893192461114; // -48 dBFS.
    private const double AutomaticMinimumGain = 0.251188643150958; // -12 dB.
    private const double AutomaticMaximumGain = 2.8183829312644537; // +9 dB.

    private readonly int sampleRate;
    private readonly double manualFollow;
    private readonly double autoPowerFollow;
    private readonly double autoAttack;
    private readonly double autoRelease;
    private readonly double closeBoost;
    private double manualTarget = 1;
    private double autoTarget = 1;
    private double compressorThreshold = 1;
    private double compressorSlope;
    private double limiterCeiling = 1;
    private double attack;
    private double release;
    private bool autoEnabled;
    private bool limiterEnabled;
    private double compressorKnee;

    private double manualGain;
    private double autoGain;
    private double compressorGain;
    private double limiterGain;
    private double autoPower;

    public MicrophoneDynamics(int sampleRate)
    {
        this.sampleRate = sampleRate;
        manualFollow = FollowFactor(10);
        autoPowerFollow = FollowFactor(40);
        autoAttack = FollowFactor(100);
        autoRelease = FollowFactor(350);
        closeBoost = FollowFactor(20);
        Configure(MicrophoneProcessingSettings.Default);
        Reset();
    }

    public double AutomaticGain => autoGain;
    // Compressor and limiter attenuation of the most recently processed frame.
    public double ReductionGain => compressorGain * limiterGain;
    public double ReductionDb => -20 * Math.Log10(ReductionGain);

    public void Configure(MicrophoneProcessingSettings settings)
    {
        manualTarget = settings.ManualGainEnabled ? ToGain(settings.ManualGainDb) : 1;
        autoEnabled = settings.AutoGainEnabled;
        autoTarget = ToGain(settings.AutoTargetDb);
        compressorThreshold = ToGain(settings.CompressorThresholdDb);
        compressorSlope = settings.CompressorEnabled ? 1 / settings.CompressorRatio - 1 : 0;
        compressorKnee = 0.2 * compressorThreshold;
        // An internal safety ceiling remains in force whenever the processed path is active.
        limiterEnabled = settings.HasEffects;
        limiterCeiling = ToGain(settings.LimiterEnabled ? settings.LimiterCeilingDb : -0.1);
        attack = FollowFactor(settings.AttackMs);
        release = FollowFactor(settings.ReleaseMs);
    }

    public void Reset()
    {
        manualGain = autoGain = compressorGain = limiterGain = 1;
        autoPower = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Process(Span<double> frame, bool allowBoost = true)
    {
        if (manualGain != manualTarget)
            manualGain = Follow(manualGain, manualTarget, manualFollow);
        var peak = 0d;
        var power = 0d;
        foreach (var sample in frame)
        {
            var magnitude = Math.Abs(sample);
            peak = Math.Max(peak, magnitude);
            if (autoEnabled)
                power += magnitude * magnitude;
        }

        var requestedAuto = 1d;
        if (autoEnabled)
        {
            // Estimate the floor before manual gain. A positive trim must not promote noise to activity.
            autoPower = Follow(autoPower, Math.Min(1, power / frame.Length), autoPowerFollow);
            if (autoPower >= AutomaticMinimumPower)
                requestedAuto = Math.Clamp(autoTarget / (Math.Sqrt(autoPower) * manualGain),
                    AutomaticMinimumGain, allowBoost ? AutomaticMaximumGain : 1);
        }
        else
        {
            autoPower = 0;
        }
        if (autoGain != requestedAuto)
            autoGain = Follow(autoGain, requestedAuto, !allowBoost && autoGain > 1 ? closeBoost :
                requestedAuto < autoGain ? autoAttack : autoRelease);

        var preGain = manualGain * autoGain;
        peak *= preGain;
        var requestedCompression = 1d;
        if (compressorSlope < 0 && peak > compressorThreshold - compressorKnee)
        {
            // Quadratic knee in linear amplitude, continuous in value and slope at both edges.
            var excess = peak - compressorThreshold;
            var detector = excess >= compressorKnee ? peak :
                compressorThreshold + (excess + compressorKnee) * (excess + compressorKnee) / (4 * compressorKnee);
            requestedCompression = Math.Pow(detector / compressorThreshold, compressorSlope);
        }
        if (compressorGain != requestedCompression)
            compressorGain = Follow(compressorGain, requestedCompression,
                requestedCompression < compressorGain ? attack : release);

        peak *= compressorGain;
        var requestedLimit = limiterEnabled && peak > limiterCeiling ? limiterCeiling / peak : 1;
        // A release ramp stays below the requested bound even if the input changes abruptly.
        if (limiterGain != requestedLimit)
            limiterGain = requestedLimit < limiterGain ? requestedLimit : Follow(limiterGain, requestedLimit, release);
        var gain = preGain * compressorGain * limiterGain;
        if (gain == 1 && limiterGain == 1)
            return;
        for (var channel = 0; channel < frame.Length; channel++)
        {
            var sample = frame[channel] * gain;
            frame[channel] = limiterEnabled ? Math.Clamp(sample, -limiterCeiling, limiterCeiling) : sample;
        }
    }

    private double FollowFactor(double milliseconds) => 1 - Math.Exp(-1000 / (sampleRate * milliseconds));

    private static double Follow(double current, double target, double factor) =>
        Math.Abs(current - target) <= 1e-8 ? target : current + (target - current) * factor;

    private static double ToGain(double db) => Math.Pow(10, db / 20);
}
