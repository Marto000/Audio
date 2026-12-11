namespace AudioControl.Audio;

// Called on one capture worker with a borrowed interleaved channel frame.
// An estimator using larger windows owns and bounds its working state.
internal interface IMicrophoneActivityEstimator
{
    void Configure(double thresholdDb);
    void Reset();
    bool Detect(ReadOnlySpan<double> frame);
}

internal sealed class MicrophoneActivity
{
    private const double ClosedGain = 0.12589254117941673; // -18 dB.

    private readonly IMicrophoneActivityEstimator estimator;
    private readonly double gateAttack;
    private readonly double gateRelease;
    private bool gateEnabled;
    private double gateGain;

    public MicrophoneActivity(int sampleRate) : this(sampleRate, new MicrophoneEnergyEstimator(sampleRate)) { }

    internal MicrophoneActivity(int sampleRate, IMicrophoneActivityEstimator estimator)
    {
        this.estimator = estimator;
        gateAttack = MicrophoneTime.FollowFactor(sampleRate, 2);
        gateRelease = MicrophoneTime.FollowFactor(sampleRate, 85);
        Reset();
    }

    public bool Active { get; private set; }
    public bool GateSettled => gateGain == 1;

    public void Configure(double thresholdDb, bool gateEnabled)
    {
        estimator.Configure(thresholdDb);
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
        var target = gateEnabled && !Active ? ClosedGain : 1;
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
    private readonly int holdFrames;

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
        holdFrames = sampleRate * 140 / 1000;
        Reset();
    }

    public void Configure(double thresholdDb) => threshold = Math.Pow(10, thresholdDb / 10);

    public void Reset()
    {
        active = false;
        detectorPower = 0;
        noisePower = InitialNoisePower;
        remainingHold = 0;
        recentPower = priorPower = 0;
        stationaryFrames = 0;
    }

    public bool Detect(ReadOnlySpan<double> frame)
    {
        var power = 0d;
        foreach (var sample in frame)
            power += sample * sample;
        power /= frame.Length;

        detectorPower += (power - detectorPower) *
            (power > detectorPower ? detectorAttack : detectorRelease);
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
