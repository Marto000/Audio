using AudioControl.Audio;

namespace AudioControl.Tests;

public sealed class MicrophoneActivityTests
{
    private const int Rate = 48000;

    [Fact]
    public void DetectorRunsWithGateBypassedAndPreservesSamples()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-40, false);

        Assert.Equal(0.1, Feed(activity, 0.1, 25));
        Assert.True(activity.Active);
        Assert.Equal(0d, Feed(activity, 0, 250));
        Assert.False(activity.Active);
    }

    [Fact]
    public void GateAttenuatesBackgroundAndOpensQuicklyForOnset()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-40, true);

        Assert.InRange(Feed(activity, 0.001, 1000), 0.000125, 0.000127);
        Assert.False(activity.Active);
        Assert.InRange(Feed(activity, 0.1, 8), 0.098, 0.1);
        Assert.True(activity.Active);
    }

    [Fact]
    public void HysteresisAndHoldPreserveWeakerTailsAndBriefPauses()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-40, true);
        _ = Feed(activity, 0.1, 25);

        Assert.InRange(Feed(activity, 0.008, 500), 0.00799, 0.00801);
        Assert.True(activity.Active);
        _ = Feed(activity, 0, 100);
        Assert.True(activity.Active);
        Assert.InRange(Feed(activity, 0.002, 700), 0.000251, 0.000255);
        Assert.False(activity.Active);
    }

    [Fact]
    public void LearnedBackgroundRaisesOpeningThresholdAndResetClearsHistory()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-60, false);
        _ = Feed(activity, 0.0008, 10000);
        Assert.False(activity.Active);

        _ = Feed(activity, 0.0018, 20);
        Assert.False(activity.Active);
        activity.Reset();
        _ = Feed(activity, 0.0018, 20);
        Assert.True(activity.Active);
    }

    [Fact]
    public void SustainedStationaryBackgroundCanBeLearnedEvenWhenItInitiallyOpensGate()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-44, true);
        _ = Feed(activity, 0.02, 80);
        Assert.True(activity.Active);

        var background = Feed(activity, 0.02, 4000);
        Assert.False(activity.Active);
        Assert.InRange(background, 0.0025, 0.0026);
        Assert.True(Feed(activity, 0.1, 15) > 0.098);
        Assert.True(activity.Active);
    }

    [Fact]
    public void SyllableLikeModulationDoesNotBecomeNoiseFloor()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-44, true);
        for (var syllable = 0; syllable < 18; syllable++)
        {
            Assert.True(Feed(activity, 0.05, 165) > 0.049);
            _ = Feed(activity, 0, 130);
        }

        Assert.InRange(Feed(activity, 0.02, 100), 0.0199, 0.02);
        Assert.True(activity.Active);
    }

    [Fact]
    public void DisablingGateReleasesAttenuationWithoutChangingStereoBalance()
    {
        var activity = new MicrophoneActivity(Rate);
        activity.Configure(-40, true);
        _ = Feed(activity, 0.001, 1000);
        activity.Configure(-40, false);

        Span<double> frame = stackalloc double[] { 0.001, -0.002 };
        activity.Process(frame);
        Assert.InRange(frame[0], 0.000125, 0.00014);
        Assert.Equal(-2 * frame[0], frame[1]);
        Assert.Equal(0.001, Feed(activity, 0.001, 60));
        Assert.True(activity.GateSettled);
    }

    [Fact]
    public void ReplacingEstimatorPreservesGateSmoothingAndForwardsResetAndThreshold()
    {
        var estimator = new StubEstimator();
        var activity = new MicrophoneActivity(Rate, estimator);
        activity.Configure(-43, true);
        Assert.Equal(-43d, estimator.Threshold);

        Assert.InRange(Feed(activity, 0.1, 1000), 0.0125, 0.0127);
        Assert.False(activity.Active);
        estimator.Decision = true;
        Assert.InRange(Feed(activity, 0.1, 8), 0.098, 0.1);
        Assert.True(activity.Active);

        activity.Reset();
        Assert.Equal(2, estimator.Resets);
        Assert.False(activity.Active);
        Assert.True(activity.GateSettled);
    }

    [Fact]
    public void ProcessingChainForwardsSettingsAndResetsToTheSelectedEstimator()
    {
        var estimator = new StubEstimator { Decision = true };
        var chain = new MicrophoneProcessingChain(Rate, 1, estimator);
        chain.Configure(new() { GateEnabled = true, GateHoldMs = 225, ActivityThresholdDb = -41 });
        Assert.Equal(225, estimator.Hold);
        Assert.Equal(-41, estimator.Threshold);
        Assert.False(estimator.Decision);
        estimator.Decision = true;
        Span<double> frame = stackalloc double[] { 0.1 };
        chain.Process(frame);
        Assert.True(chain.ActivityDetected);
        chain.Reset();
        Assert.False(chain.ActivityDetected);
        Assert.Equal(2, estimator.Resets);
    }

    private sealed class StubEstimator : IMicrophoneActivityEstimator
    {
        public double Threshold { get; private set; }
        public bool Decision { get; set; }
        public int Resets { get; private set; }
        public double Hold { get; private set; }
        public void Configure(double thresholdDb, double holdMs) => (Threshold, Hold) = (thresholdDb, holdMs);
        public void Reset() { Resets++; Decision = false; }
        public bool Detect(ReadOnlySpan<double> frame) => Decision;
    }

    private static double Feed(MicrophoneActivity activity, double sample, int milliseconds)
    {
        Span<double> frame = stackalloc double[1];
        for (var index = 0; index < milliseconds * Rate / 1000; index++)
        {
            frame[0] = sample;
            activity.Process(frame);
        }
        return frame[0];
    }
}
