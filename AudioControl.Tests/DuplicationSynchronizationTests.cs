using System.Buffers.Binary;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class DuplicationSynchronizationTests(ITestOutputHelper output)
{
    private static readonly DuplicationFormat Mono48 = new(48000, 1, 32, 32, PcmEncoding.Float);
    private const double Interval = 0.25;
    private const ulong Epoch = 100_000_000;

    [Theory]
    [InlineData(-1000)]
    [InlineData(-500)]
    [InlineData(-250)]
    [InlineData(-100)]
    [InlineData(-50)]
    [InlineData(-10)]
    [InlineData(0)]
    [InlineData(10)]
    [InlineData(50)]
    [InlineData(100)]
    [InlineData(250)]
    [InlineData(500)]
    [InlineData(1000)]
    public void CompensatesNominalDifferencesWithJitter(int ppm)
    {
        var result = Simulate(1800, 0, ppm, DuplicationLatencyProfile.Balanced, 0, true, true);
        Assert.InRange(result.DriftPpm, ppm - 30, ppm + 30);
        Assert.InRange(result.CorrectionPpm, ppm - 40, ppm + 40);
        Assert.InRange(result.SteadyMaximum - result.SteadyMinimum, 0, 4);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(0, result.Silence);
        Assert.InRange(result.ConvergenceSeconds, 0, 180);
    }

    [Theory]
    [InlineData(1800)]
    [InlineData(7200)]
    [InlineData(28800)]
    public void ComparesFourIndependentDestinationsWithAndWithoutCompensation(int seconds)
    {
        foreach (var ppm in new[] { -1000, -100, 250, 1000 })
        {
            var profile = ppm == -1000 ? DuplicationLatencyProfile.Low : ppm == 1000
                ? DuplicationLatencyProfile.Stable : DuplicationLatencyProfile.Balanced;
            var delay = ppm == 250 ? 150 : 0;
            var off = Simulate(seconds, 0, ppm, profile, delay, false, true);
            var on = Simulate(seconds, 0, ppm, profile, delay, true, true);
            output.WriteLine($"{seconds}s {ppm:+0;-0}ppm {profile} +{delay}ms: on {on}, off {off}");
            Assert.Equal(0, on.Dropped + on.Silence);
            Assert.True(off.Dropped + off.Silence > 0);
            Assert.InRange(on.SteadyMaximum - on.SteadyMinimum, 0, 4);
        }
    }

    [Theory]
    [InlineData(-500)]
    [InlineData(500)]
    [InlineData(-1000)]
    [InlineData(1000)]
    public void BufferFeedbackStillConvergesWhenTheClocksAreMissing(int ppm)
    {
        var result = Simulate(7200, 0, ppm, DuplicationLatencyProfile.Balanced, 150, true, false);
        Assert.Equal(0, result.Dropped + result.Silence);
        Assert.InRange(result.CorrectionPpm, ppm - 45, ppm + 45);
        Assert.InRange(result.ConvergenceSeconds, 0, 240);
        Assert.Equal(0, result.DriftPpm);
        Assert.InRange(result.SteadyMaximum - result.SteadyMinimum, 0, 4);
    }

    [Theory]
    [InlineData(-1750)]
    [InlineData(1750)]
    public void OutOfRangeDriftIsLimitedAndEmergencyHandlingRemainsBounded(int ppm)
    {
        var result = Simulate(1800, 0, ppm, DuplicationLatencyProfile.Balanced, 0, true, true);
        Assert.InRange(Math.Abs(result.CorrectionPpm), 1249, 1250);
        Assert.True(result.Dropped + result.Silence > 0);
        Assert.InRange(result.SteadyMinimum, 0, 200);
        Assert.InRange(result.SteadyMaximum, 0, 200);
    }

    [Fact]
    public void RelativeDriftUsesBothIndependentClockRates()
    {
        var result = Simulate(1800, 90, -250, DuplicationLatencyProfile.Balanced, 0, true, true);
        Assert.InRange(result.DriftPpm, -350, -330);
        Assert.Equal(0, result.Dropped + result.Silence);
    }

    [Theory]
    [InlineData(-1000)]
    [InlineData(1000)]
    public void StableBufferKeepsItsRateThroughRepeatedClockLossAndRecovery(int ppm)
    {
        var settings = DuplicationLatencySettings.For(DuplicationLatencyProfile.Balanced);
        var controller = new DuplicationDriftController(settings, true);
        for (var i = 0; i < 32; ++i)
            controller.Update(settings.TargetMs, Interval, ppm, true);

        for (var i = 0; i < 240; ++i)
        {
            var reliable = i % 40 >= 20;
            controller.Update(settings.TargetMs, Interval, reliable ? ppm : null, true);
            Assert.Equal(reliable ? DuplicationCompensationState.ClockAndBuffer : DuplicationCompensationState.BufferOnly,
                controller.State);
            Assert.Equal(ppm, controller.CorrectionPpm);
        }
        controller.Reset();
        controller.Update(settings.TargetMs, Interval, null, true);
        Assert.Equal(0, controller.CorrectionPpm);
    }

    [Fact]
    public void ExcessiveJitterInvalidatesTheClockBeforeAnotherFourSecondWindow()
    {
        var estimator = new DuplicationClockEstimator(48000);
        for (var i = 0; i <= 16; ++i)
            estimator.Observe(Clock(i, 0, 0), Time(i));
        Assert.Equal(DuplicationClockState.Reliable, estimator.Read(Time(16)).State);
        for (var i = 17; i <= 20; ++i)
        {
            var noise = i % 2 == 0 ? 240_000 : -240_000;
            estimator.Observe(Clock(i, 0, 0) with { Timestamp100ns = (ulong)((long)Time(i) + noise) }, Time(i));
        }
        Assert.Equal(DuplicationClockState.Invalid, estimator.Read(Time(20)).State);
        Assert.Null(estimator.Read(Time(20)).DriftPpm);
    }

    [Fact]
    public void ClockRejectsFrozenPositionsRegressionsAndIncompatibleFrequencyUntilItReacquires()
    {
        var estimator = new DuplicationClockEstimator(48000);
        Assert.Equal(DuplicationClockState.Unavailable, estimator.Read(Epoch).State);
        for (var i = 0; i <= 20; i++)
            estimator.Observe(Clock(i, 100, 1), Time(i));
        Assert.Equal(DuplicationClockState.Reliable, estimator.Read(Time(20)).State);

        var frozen = Clock(20, 100, 1);
        for (var i = 21; i <= 26; i++)
            estimator.Observe(frozen with { Timestamp100ns = Time(i) }, Time(i));
        Assert.Equal(DuplicationClockState.Invalid, estimator.Read(Time(26)).State);

        for (var i = 27; i <= 47; i++)
            estimator.Observe(Clock(i, 100, 1), Time(i));
        Assert.Equal(DuplicationClockState.Reliable, estimator.Read(Time(47)).State);
        estimator.Observe(Clock(48, 100, 1) with { Timestamp100ns = Time(45) }, Time(48));
        Assert.Equal(DuplicationClockState.Invalid, estimator.Read(Time(48)).State);

        estimator.Observe(Clock(49, 100, 1), Time(49));
        estimator.Observe(Clock(50, 100, 1) with { Position = 0 }, Time(50));
        Assert.Null(estimator.Read(Time(50)).DriftPpm);
        estimator.Observe(Clock(51, 100, 1), Time(51));
        estimator.Observe(Clock(52, 100, 1) with { Frequency = 1 }, Time(52));
        Assert.Equal(DuplicationClockState.Invalid, estimator.Read(Time(52)).State);
        estimator.Observe(Clock(53, 100, 1), Time(53));
        Assert.Equal(DuplicationClockState.Invalid, estimator.Read(Time(60)).State);
    }

    [Fact]
    public void ClockToleratesSmallTimestampNoiseAndRejectsLargeRepeatedJitter()
    {
        var estimator = new DuplicationClockEstimator(48000);
        for (var i = 0; i <= 80; i++)
        {
            var sample = Clock(i, 250, 0);
            var noise = (long)(2500 * Math.Sin(i * 0.39));
            estimator.Observe(sample with { Timestamp100ns = (ulong)((long)sample.Timestamp100ns + noise) }, Time(i));
        }
        var reading = estimator.Read(Time(80));
        Assert.Equal(DuplicationClockState.Reliable, reading.State);
        Assert.InRange(reading.DriftPpm!.Value, 190, 310);
        Assert.InRange(reading.JitterMs!.Value, 0.001, 1);

        for (var i = 81; i <= 98; i++)
        {
            var sample = Clock(i, 250, 0);
            var noise = i % 2 == 0 ? 240_000 : -240_000;
            estimator.Observe(sample with { Timestamp100ns = (ulong)((long)sample.Timestamp100ns + noise) }, Time(i));
        }
        Assert.NotEqual(DuplicationClockState.Reliable, estimator.Read(Time(98)).State);
    }

    [Theory]
    [InlineData(44100, 48000)]
    [InlineData(48000, 44100)]
    public void PcmPhaseIsContinuousAcrossPacketsAndCorrectionChanges(int sourceRate, int destinationRate)
    {
        var source = Mono48 with { SampleRate = sourceRate };
        var destination = Mono48 with { SampleRate = destinationRate };
        var pipe = new DuplicationPcmBuffer(source, destination, 4000);
        const int frames = 1000;
        var packet = new byte[frames * source.FrameBytes];
        var gain = new DuplicationGainRamp(destinationRate, 1);
        var previous = 0f;
        for (var block = 0; block < 3; block++)
        {
            pipe.SetCorrection(block == 1 ? 1000 : block == 2 ? -1000 : 0);
            for (var i = 0; i < frames; i++)
                BinaryPrimitives.WriteSingleLittleEndian(packet.AsSpan(i * sizeof(float)), (block * frames + i + 1) / 4000f);
            pipe.Add(packet, frames, false, false);
            var bytes = new byte[pipe.Count * destination.FrameBytes];
            Assert.True(pipe.Take(bytes, ref gain));
            for (var i = 0; i < bytes.Length; i += sizeof(float))
            {
                var value = BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(i));
                Assert.InRange(value - previous, 0.00015f, 0.00035f);
                previous = value;
            }
        }

        pipe.Add(packet, frames, false, true);
        Assert.InRange(pipe.Count, (int)(frames * (double)destinationRate / sourceRate) - 3,
            (int)(frames * (double)destinationRate / sourceRate) + 3);
    }

    [Theory]
    [InlineData(DuplicationLatencyProfile.Low, 10, 30)]
    [InlineData(DuplicationLatencyProfile.Balanced, 0, 10)]
    [InlineData(DuplicationLatencyProfile.Stable, 0, 0)]
    public void ProfilePrebufferCoversDifferentCaptureGaps(DuplicationLatencyProfile profile, int missingAt35Ms, int missingAt55Ms)
    {
        var gain = new DuplicationGainRamp(Mono48.SampleRate, 0.1f);
        var targetFrames = DuplicationLatencySettings.For(profile).TargetMs * 48;
        foreach (var (gap, missing) in new[] { (35, missingAt35Ms), (55, missingAt55Ms) })
        {
            var buffer = new DuplicationPcmBuffer(Mono48, Mono48, 9600);
            buffer.Add([], targetFrames, true, false);
            Assert.Equal(targetFrames, buffer.Count);
            buffer.Take(new byte[gap * 48 * Mono48.FrameBytes], ref gain);
            Assert.Equal(missing * 48, buffer.Missing);
        }
    }

    [Fact]
    public void DelayStorageAndResetAreBounded()
    {
        var pipe = new DuplicationPcmBuffer(Mono48, Mono48, 16800, 150);
        Assert.Equal(16800, pipe.Capacity);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DuplicationPcmBuffer(Mono48, Mono48, 16801, 150));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DuplicationPcmBuffer(Mono48, Mono48, 9600, -1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new DuplicationPcmBuffer(Mono48, Mono48, 9600, 151));

        var controller = new DuplicationDriftController(DuplicationLatencySettings.For(DuplicationLatencyProfile.Balanced), true);
        controller.Update(10, Interval, 500, true);
        Assert.InRange(controller.CorrectionPpm, 1, 50);
        controller.Reset();
        Assert.Equal(0, controller.CorrectionPpm);
        controller.Update(5, Interval, 500, false);
        Assert.Equal(0, controller.CorrectionPpm);
        Assert.Equal(DuplicationCompensationState.BufferOnly, controller.State);
    }

    // Accelerated frame conservation model using the production controller and clock estimators.
    // Fractional frames are carried between updates. No device or wall-clock delay is used.
    private static Result Simulate(int seconds, int sourcePpm, int targetPpm, DuplicationLatencyProfile profile,
        int delayMs, bool enabled, bool clocks)
    {
        var settings = DuplicationLatencySettings.For(profile);
        var controller = new DuplicationDriftController(settings, enabled);
        var source = new DuplicationClockEstimator(48000);
        var target = new DuplicationClockEstimator(48000);
        var desiredFrames = (settings.TargetMs + delayMs) * 48d;
        var capacity = (DuplicationLatencySettings.BufferMs + delayMs) * 48d;
        var buffered = desiredFrames;
        var steadyMin = double.PositiveInfinity;
        var steadyMax = double.NegativeInfinity;
        var sum = 0d;
        var dropped = 0d;
        var missing = 0d;
        double? relative = null;
        var stable = 0;
        var convergence = -1d;
        var expected = ((1 + targetPpm * 1e-6) / (1 + sourcePpm * 1e-6) - 1) * 1e6;
        var previousJitter = 0d;
        for (var i = 1; i <= seconds / Interval; i++)
        {
            var jitter = 45 * Math.Sin(i * 0.59);
            buffered += 48000 * Interval * (1 + sourcePpm * 1e-6) * (1 + controller.CorrectionPpm * 1e-6)
                - 48000 * Interval * (1 + targetPpm * 1e-6) + jitter - previousJitter;
            previousJitter = jitter;

            dropped += Math.Max(0, buffered - capacity);
            missing += Math.Max(0, -buffered);
            buffered = Math.Clamp(buffered, 0, capacity);
            sum += buffered;
            if (i * Interval >= 600)
            {
                steadyMin = Math.Min(steadyMin, buffered / 48);
                steadyMax = Math.Max(steadyMax, buffered / 48);
            }

            var now = Time(i);
            if (clocks)
            {
                source.Observe(Clock(i, sourcePpm, 1), now);
                target.Observe(Clock(i, targetPpm, 1), now);
                relative = source.Read(now).DriftPpm is double s && target.Read(now).DriftPpm is double t
                    ? ((1 + t * 1e-6) / (1 + s * 1e-6) - 1) * 1e6 : null;
            }
            controller.Update(buffered / 48 - delayMs, Interval, relative, true);

            if (Math.Abs(buffered - desiredFrames) <= 5 * 48 && Math.Abs(controller.CorrectionPpm - expected) <= 100)
            {
                if (++stable == 40 && convergence < 0)
                    convergence = (i - 39) * Interval;
            }
            else
                stable = 0;
        }
        return new(relative ?? 0, controller.CorrectionPpm, convergence, steadyMin, steadyMax, sum / (seconds / Interval) / 48,
            Math.Ceiling(dropped), Math.Ceiling(missing));
    }

    private static ulong Time(int tick) => Epoch + (ulong)(tick * Interval * DuplicationTime.UnitsPerSecond);

    private static DuplicationClockSample Clock(int tick, int ppm, double jitterScale)
    {
        var jitter = jitterScale * 0.00015 * Math.Sin(tick * 0.29);
        var time = tick * Interval + jitter;
        return new((ulong)Math.Round(48000 * time * (1 + ppm * 1e-6)), 48000,
            Epoch + (ulong)Math.Round(time * DuplicationTime.UnitsPerSecond));
    }

    private readonly record struct Result(double DriftPpm, double CorrectionPpm, double ConvergenceSeconds,
        double SteadyMinimum, double SteadyMaximum, double Average, double Dropped, double Silence)
    {
        public override string ToString() =>
            $"drift {DriftPpm:F1} correction {CorrectionPpm:F1} ppm, convergence {ConvergenceSeconds:F1}s, " +
            $"buffer {Average:F1} mean / {SteadyMinimum:F1}-{SteadyMaximum:F1} steady ms, dropped {Dropped:F0}, silence {Silence:F0}";
    }
}
