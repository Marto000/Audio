using AudioControl.Audio;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class MicrophoneNoiseReductionTests(ITestOutputHelper output)
{
    private const int Rate = 48000;

    [Theory]
    [InlineData(8000)]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(192000)]
    public void StationaryFanLikeNoiseIsReducedWithoutDiscardingTheUsefulTone(int rate)
    {
        var reduction = new MicrophoneNoiseReduction(rate, 1);
        Span<double> frame = stackalloc double[1];
        var random = new Random(324);
        double noiseBefore = 0, noiseAfter = 0, usefulAfter = 0;
        var measuredFrames = rate;
        for (var index = 0; index < rate * 4; index++)
        {
            var noise = 0.018 * Math.Sin(index * 2 * Math.PI * 120 / rate) +
                0.004 * Math.Sin(index * 2 * Math.PI * 240 / rate) + (random.NextDouble() - 0.5) * 0.006;
            var useful = Math.Sin(index * 2 * Math.PI * 1020 / rate);
            var voiceActive = index >= rate * 3;
            frame[0] = noise + (voiceActive ? useful * 0.12 : 0);
            reduction.Process(frame, 0.8);
            if (voiceActive)
                usefulAfter += frame[0] * useful;
            else if (index >= rate * 2)
            {
                noiseBefore += noise * noise;
                noiseAfter += frame[0] * frame[0];
            }
        }

        var attenuation = 10 * Math.Log10(noiseAfter / noiseBefore);
        var usefulGain = usefulAfter * 2 / measuredFrames / 0.12;
        output.WriteLine(FormattableString.Invariant(
            $"sampleRate={rate}, noiseAttenuation={attenuation:F2} dB, usefulAmplitude={usefulGain * 100:F2}%"));
        Assert.InRange(attenuation, -15, -9.5);
        Assert.InRange(usefulGain, 0.89, 1.05);
    }

    [Fact]
    public void ZeroIntensityIsExactAndResetMatchesNewStereoState()
    {
        var reduction = new MicrophoneNoiseReduction(Rate, 2);
        var fresh = new MicrophoneNoiseReduction(Rate, 2);
        Span<double> first = stackalloc double[2];
        Span<double> second = stackalloc double[2];
        first[0] = 0.012;
        first[1] = -0.024;
        for (var i = 0; i < Rate; i++)
            reduction.Process(first, 1);
        first[0] = 0.375;
        first[1] = -0.125;
        reduction.Process(first, 0);
        Assert.Equal(0.375, first[0]);
        Assert.Equal(-0.125, first[1]);

        reduction.Reset();
        for (var i = 0; i < Rate; i++)
        {
            var sample = Math.Sin(i * 2 * Math.PI * 160 / Rate) * 0.012;
            first[0] = second[0] = sample;
            first[1] = second[1] = -sample;
            reduction.Process(first, 0.9);
            fresh.Process(second, 0.9);
            Assert.Equal(first[0], second[0]);
            Assert.Equal(first[1], second[1]);
            Assert.Equal(-first[0], first[1]);
        }
    }

    [Fact]
    public void SmoothBypassFadesToExactPassThrough()
    {
        var reduction = new MicrophoneNoiseReduction(Rate, 1);
        Span<double> frame = stackalloc double[1];
        for (var i = 0; i < Rate; i++)
        {
            frame[0] = 0.01;
            reduction.Process(frame, 1, smoothBypass: true);
        }

        var previous = frame[0];
        frame[0] = 0.01;
        reduction.Process(frame, 0, smoothBypass: true);
        Assert.False(reduction.IsBypassed);
        Assert.InRange(frame[0] - previous, 0, 0.00002);

        for (var i = 0; i < Rate / 4; i++)
        {
            frame[0] = 0.01;
            reduction.Process(frame, 0, smoothBypass: true);
        }

        Assert.True(reduction.IsBypassed);
        Assert.Equal(0.01, frame[0]);
        frame[0] = 0.01;
        reduction.Process(frame, 1, smoothBypass: true);
        Assert.Equal(0.01, frame[0]);
    }

    [Fact]
    public void IntensityChangeIsSmoothedAndSilenceRemainsSilent()
    {
        var reduction = new MicrophoneNoiseReduction(Rate, 1);
        Span<double> frame = stackalloc double[1];
        for (var i = 0; i < Rate * 2; i++)
        {
            frame[0] = 0.01;
            reduction.Process(frame, 0.25);
        }

        var before = frame[0];
        frame[0] = 0.01;
        reduction.Process(frame, 1);
        Assert.InRange(Math.Abs(frame[0] - before), 0, 0.00002);

        for (var i = 0; i < Rate; i++)
        {
            frame[0] = 0.01;
            reduction.Process(frame, 1);
        }
        Assert.InRange(frame[0], 0.001, 0.003);

        reduction.Reset();
        frame[0] = 0;
        for (var i = 0; i < Rate; i++)
            reduction.Process(frame, 1);
        Assert.Equal(0, frame[0]);
    }
}
