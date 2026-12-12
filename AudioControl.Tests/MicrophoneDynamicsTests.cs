using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class MicrophoneDynamicsTests
{
    private const int Rate = 48000;

    [Fact]
    public void DefaultIsTransparentIncludingOutOfRangeFiniteFloat()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        Span<double> frame = stackalloc double[] { 1.2, -0.7 };
        dynamics.Process(frame);

        Assert.Equal(1.2, frame[0]);
        Assert.Equal(-0.7, frame[1]);
        Assert.Equal(0d, dynamics.ReductionDb);
    }

    [Fact]
    public void ManualGainChangesSmoothlyAndPreservesBalance()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        dynamics.Configure(new() { ManualGainEnabled = true, ManualGainDb = 6 });
        Span<double> frame = stackalloc double[] { 0.2, -0.1 };
        dynamics.Process(frame);
        Assert.InRange(frame[0], 0.2, 0.201);
        Assert.Equal(-0.5 * frame[0], frame[1]);

        Assert.Equal(0.2 * Math.Pow(10, 6d / 20), Feed(dynamics, 0.2, 200), 7);
        dynamics.Configure(new());
        Assert.InRange(Feed(dynamics, 0.2, 1), 0.37, 0.39);
        Assert.Equal(0.2, Feed(dynamics, 0.2, 200), 7);
    }

    [Fact]
    public void AutomaticGainBoostsUsableSignalWithinLimitAndLeavesSilenceAlone()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        dynamics.Configure(new() { AutoGainEnabled = true, AutoTargetDb = -24 });

        Assert.Equal(0d, Feed(dynamics, 0d, 500));
        Assert.Equal(0.0005, Feed(dynamics, 0.0005, 800));
        var active = Feed(dynamics, 0.02, 2500);
        Assert.InRange(active, 0.055, 0.02 * Math.Pow(10, 9d / 20));
        Assert.Equal(0d, Feed(dynamics, 0d, 500));

        dynamics.Reset();
        Assert.Equal(0.0005, Feed(dynamics, 0.0005, 100));
    }

    [Fact]
    public void CompressorUsesRatioAndAttackThenReleasesGradually()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        dynamics.Configure(new()
        {
            CompressorEnabled = true, CompressorThresholdDb = -18, CompressorRatio = 4,
            AttackMs = 10, ReleaseMs = 150
        });

        Assert.InRange(Feed(dynamics, 0.8, 1), 0.7, 0.8);
        var threshold = Math.Pow(10, -18d / 20);
        var expected = threshold * Math.Pow(0.8 / threshold, 0.25);
        Assert.Equal(expected, Feed(dynamics, 0.8, 200), 7);
        Assert.True(dynamics.ReductionDb > 10);

        var firstQuiet = Feed(dynamics, 0.05, 2);
        Assert.InRange(firstQuiet, 0.012, 0.016);
        Assert.InRange(Feed(dynamics, 0.05, 600), 0.049, 0.05);
    }

    [Fact]
    public void LimiterBoundsTheFirstPeakAndDoesNotSplitTheChannels()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        dynamics.Configure(new() { LimiterEnabled = true, LimiterCeilingDb = -1 });
        var ceiling = Math.Pow(10, -1d / 20);
        Span<double> frame = stackalloc double[] { -2, 0.5 };
        dynamics.Process(frame);
        Assert.Equal(-ceiling, frame[0], 12);
        Assert.Equal(ceiling / 4, frame[1], 12);
        Assert.True(dynamics.ReductionDb > 7);
        Assert.InRange(Feed(dynamics, 0.5, 1), 0.22, 0.23);
        Assert.InRange(Feed(dynamics, 0.5, 800), 0.49, 0.5);
    }

    [Fact]
    public void CombinedEffectsAndQuickSettingsChangesRespectTheSelectedSampleCeiling()
    {
        var dynamics = new MicrophoneDynamics(Rate);
        Span<double> frame = stackalloc double[2];
        for (var iteration = 0; iteration < 100; iteration++)
        {
            var ceilingDb = iteration % 2 == 0 ? -9d : -0.5;
            dynamics.Configure(new()
            {
                ManualGainEnabled = true, ManualGainDb = -18 + iteration % 37,
                AutoGainEnabled = true, CompressorEnabled = true, LimiterEnabled = true,
                LimiterCeilingDb = ceilingDb
            });
            frame[0] = 3;
            frame[1] = -1.5;
            dynamics.Process(frame);

            Assert.InRange(frame[0], 0, Math.Pow(10, ceilingDb / 20));
            Assert.Equal(-frame[0] / 2, frame[1], 12);
        }

        dynamics.Reset();
        Assert.Equal(0d, dynamics.ReductionDb);
    }

    [Fact]
    public void CompressionKneeIsMonotonicAndJoinsTheConfiguredRatio()
    {
        var settings = new MicrophoneProcessingSettings
        {
            CompressorEnabled = true, CompressorThresholdDb = -20, CompressorRatio = 4, AttackMs = 2
        };
        var processor = new MicrophoneDynamics(Rate);
        processor.Configure(settings);
        var previous = 0d;
        for (var index = 75; index <= 125; index++)
        {
            var input = index / 1000d;
            processor.Reset();
            var value = Feed(processor, input, 100);
            Assert.InRange(value, previous, input);
            if (index <= 80)
                Assert.Equal(input, value, 10);
            if (index == 100)
                Assert.InRange(value, 0.095, 0.099);
            if (index >= 120)
                Assert.Equal(0.1 * Math.Pow(input / 0.1, 0.25), value, 8);
            previous = value;
        }
    }

    private static double Feed(MicrophoneDynamics dynamics, double sample, int milliseconds)
    {
        Span<double> frame = stackalloc double[1];
        for (var index = 0; index < milliseconds * Rate / 1000; index++)
        {
            frame[0] = sample;
            dynamics.Process(frame);
        }
        return frame[0];
    }
}
