using System.Runtime.CompilerServices;

namespace AudioControl.Audio;

// Called on one capture worker with a borrowed interleaved channel frame.
// An estimator using larger windows owns and bounds its working state.
internal interface IMicrophoneActivityEstimator
{
    void Configure(double thresholdDb, double holdMs);
    void Reset();
    bool Detect(ReadOnlySpan<double> frame);
}

internal sealed class MicrophoneActivity
{
    private double closedGain;

    private readonly IMicrophoneActivityEstimator estimator;
    private readonly double gateAttack;
    private readonly double gateRelease;
    private bool gateEnabled;
    private double gateGain;

    internal MicrophoneActivity(int sampleRate, IMicrophoneActivityEstimator? estimator = null)
    {
        this.estimator = estimator ?? new MicrophoneEnergyEstimator(sampleRate);
        gateAttack = MicrophoneTime.FollowFactor(sampleRate, 2);
        gateRelease = MicrophoneTime.FollowFactor(sampleRate, 85);
        Reset();
    }

    public bool Active { get; private set; }
    public bool GateSettled => gateGain == 1;

    public double GateGain => gateGain;

    public void Configure(double thresholdDb, bool gateEnabled, double depthDb = 18, double holdMs = 140)
    {
        closedGain = Math.Pow(10, -depthDb / 20);
        estimator.Configure(thresholdDb, holdMs);
        this.gateEnabled = gateEnabled;
    }

    public void Reset()
    {
        estimator.Reset();
        Active = false;
        gateGain = 1;
    }

    public void Process(Span<double> frame)
    {
        Active = estimator.Detect(frame);
        var target = gateEnabled && !Active ? closedGain : 1;
        gateGain += (target - gateGain) * (target > gateGain ? gateAttack : gateRelease);
        if (Math.Abs(target - gateGain) <= 1e-8)
            gateGain = target;
        if (gateGain != 1)
        {
            for (var channel = 0; channel < frame.Length; channel++)
                frame[channel] *= gateGain;
        }
    }
}

// Linked-channel activity estimate based on signal energy. Its state is
// entirely numeric and independent of gate enablement.
internal sealed class MicrophoneEnergyEstimator : IMicrophoneActivityEstimator
{
    private const double InitialNoisePower = 1e-8;
    private const double MinimumNoisePower = 1e-10;
    private const double OpeningNoiseRatio = 10;
    private const double ClosingRatio = 0.3981071705534972; // 4 dB of power hysteresis.

    private readonly double detectorAttack;
    private readonly double detectorRelease;
    private readonly double noiseRise;
    private readonly double noiseFall;
    private readonly double stationarityShort;
    private readonly double stationarityLong;
    private readonly int stationaryFramesRequired;
    private readonly int rate;
    private int holdFrames;

    private double threshold = 1e-4;
    private double detectorPower;
    private double noisePower;
    private double recentPower;
    private double priorPower;
    private int stationaryFrames;
    private int remainingHold;
    private bool active;

    public MicrophoneEnergyEstimator(int sampleRate)
    {
        detectorAttack = MicrophoneTime.FollowFactor(sampleRate, 2);
        detectorRelease = MicrophoneTime.FollowFactor(sampleRate, 18);
        noiseRise = MicrophoneTime.FollowFactor(sampleRate, 2500);
        noiseFall = MicrophoneTime.FollowFactor(sampleRate, 450);
        stationarityShort = MicrophoneTime.FollowFactor(sampleRate, 60);
        stationarityLong = MicrophoneTime.FollowFactor(sampleRate, 250);
        stationaryFramesRequired = sampleRate * 2;
        rate = sampleRate;
        Configure(-40, 140);
        Reset();
    }

    public void Configure(double thresholdDb, double holdMs)
    {
        threshold = Math.Pow(10, thresholdDb / 10);
        holdFrames = (int)Math.Round(rate * holdMs / 1000);
        remainingHold = Math.Min(remainingHold, holdFrames);
    }

    public void Reset()
    {
        active = false;
        detectorPower = 0;
        noisePower = InitialNoisePower;
        remainingHold = 0;
        recentPower = priorPower = 0;
        stationaryFrames = 0;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public bool Detect(ReadOnlySpan<double> frame)
    {
        var power = 0d;
        foreach (var sample in frame)
            power += sample * sample;
        power = Math.Min(1, power / frame.Length);

        detectorPower += (power - detectorPower) *
            (power > detectorPower ? detectorAttack : detectorRelease);
        if (power == 0 && detectorPower < 1e-16)
            detectorPower = 0;
        var openingPower = Math.Max(threshold, noisePower * OpeningNoiseRatio);
        var decisionPower = active ? openingPower * ClosingRatio : openingPower;
        if (detectorPower >= decisionPower)
        {
            active = true;
            remainingHold = holdFrames;
        }
        else if (remainingHold > 0)
        {
            remainingHold--;
        }
        else
        {
            active = false;
        }

        // Stable noise may initially open the gate. Learn it only after two
        // seconds of stable energy, so ordinary syllabic modulation resets the
        // evidence. A sufficiently steady held vowel can still be learned.
        recentPower += (power - recentPower) * stationarityShort;
        priorPower += (recentPower - priorPower) * stationarityLong;
        if (power == 0 && priorPower < 1e-16 && recentPower < 1e-16)
            priorPower = recentPower = 0;
        if (recentPower >= priorPower * 0.8 && recentPower <= priorPower * 1.25)
            stationaryFrames = Math.Min(stationaryFrames + 1, stationaryFramesRequired);
        else
            stationaryFrames = 0;

        if (!active || stationaryFrames == stationaryFramesRequired)
        {
            var targetNoise = Math.Max(MinimumNoisePower, recentPower);
            noisePower += (targetNoise - noisePower) * (targetNoise > noisePower ? noiseRise : noiseFall);
        }

        return active;
    }
}

file static class MicrophoneTime
{
    public static double FollowFactor(int sampleRate, double milliseconds) =>
        1 - Math.Exp(-1000 / (sampleRate * milliseconds));
}
