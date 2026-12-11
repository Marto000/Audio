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
    private double manualTarget = 1;
    private double autoTarget = 1;
    private double compressorThreshold = 1;
    private double compressorSlope;
    private double limiterCeiling = 1;
    private double attack;
    private double release;
    private bool autoEnabled;
    private bool limiterEnabled;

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
        Configure(MicrophoneProcessingSettings.Default);
        Reset();
    }

    public bool DynamicsSettled =>
        manualGain == 1 && autoGain == 1 && compressorGain == 1 && limiterGain == 1;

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
        limiterEnabled = settings.LimiterEnabled;
        limiterCeiling = ToGain(settings.LimiterCeilingDb);
        attack = FollowFactor(settings.AttackMs);
        release = FollowFactor(settings.ReleaseMs);
    }

    public void Reset()
    {
        manualGain = autoGain = compressorGain = limiterGain = 1;
        autoPower = 0;
    }

    public void Process(Span<double> frame)
    {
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
            autoPower = Follow(autoPower, power / frame.Length * manualGain * manualGain, autoPowerFollow);
            // Silence and very low signals never request boost. Linked gain preserves balance.
            if (autoPower >= AutomaticMinimumPower)
                requestedAuto = Math.Clamp(autoTarget / Math.Sqrt(autoPower), AutomaticMinimumGain, AutomaticMaximumGain);
        }
        else
        {
            autoPower = 0;
        }
        autoGain = Follow(autoGain, requestedAuto, requestedAuto < autoGain ? autoAttack : autoRelease);

        var preGain = manualGain * autoGain;
        peak *= preGain;
        var requestedCompression = compressorSlope < 0 && peak > compressorThreshold
            ? Math.Pow(peak / compressorThreshold, compressorSlope)
            : 1;
        compressorGain = Follow(compressorGain, requestedCompression,
            requestedCompression < compressorGain ? attack : release);

        peak *= compressorGain;
        var requestedLimit = limiterEnabled && peak > limiterCeiling ? limiterCeiling / peak : 1;
        // A release ramp stays below the requested bound even if the input changes abruptly.
        limiterGain = requestedLimit < limiterGain ? requestedLimit : Follow(limiterGain, requestedLimit, release);
        var gain = preGain * compressorGain * limiterGain;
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
