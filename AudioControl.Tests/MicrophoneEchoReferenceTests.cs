using System.Diagnostics;
using AudioControl.Audio;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed partial class MicrophoneEchoReferenceTests(ITestOutputHelper output)
{
    private const int Rate = 16000;
    private const int BlockFrames = 160;

    [Theory]
    [InlineData(1.0, 0.0)]
    [InlineData(1.00035, 0.25)]
    [InlineData(0.9997, 0.65)]
    public void CancelsDelayedLinearEchoAndPreservesConcurrentNearSignal(double ratio, double fractionalDelay)
    {
        const int frames = Rate * 4;
        const int echoOnlyStart = Rate;
        const int speechStart = Rate * 2;
        const int speechEnd = Rate * 3;
        var render = Noise(frames + 1024);
        var capture = new float[BlockFrames];
        var processed = new float[BlockFrames];
        var echo = new double[BlockFrames];
        var near = new double[BlockFrames];
        var canceller = new MicrophoneEchoReference(Rate, 64);
        var delay = 734 + fractionalDelay;
        var renderEnd = 0;
        var isolatedBefore = 0d;
        var isolatedResidual = 0d;
        var mixedBefore = 0d;
        var mixedResidual = 0d;
        var nearPower = 0d;
        var nearCorrelation = 0d;
        var doubleTalk = 0;

        for (var start = 0; start < frames; start += BlockFrames)
        {
            var needed = (int)Math.Ceiling((start + BlockFrames) * ratio) + 1;
            var count = needed - renderEnd;
            Assert.True(canceller.AppendRender(renderEnd, render.AsSpan(renderEnd, count)));
            renderEnd += count;

            for (var index = 0; index < BlockFrames; index++)
            {
                var absolute = start + index;
                var origin = start * ratio - delay + index * ratio;
                echo[index] = EchoAt(render, origin, ratio);
                near[index] = absolute >= speechStart && absolute < speechEnd ? NearAt(absolute, Rate) : 0;
                var sensorNoise = 0.0008 * Math.Sin(absolute * (2 * Math.PI * 1733 / Rate));
                capture[index] = (float)(near[index] + echo[index] + sensorNoise);
            }

            var result = canceller.Process(capture, processed, new(start, start * ratio, ratio, delay));
            if (start >= speechStart && start < speechEnd)
                doubleTalk += result.DoubleTalk;

            for (var index = 0; index < BlockFrames; index++)
            {
                var signal = near[index];
                var remainingEcho = processed[index] - signal;
                if (start >= echoOnlyStart && start < speechStart)
                {
                    isolatedBefore += echo[index] * echo[index];
                    isolatedResidual += remainingEcho * remainingEcho;
                }
                else if (start >= speechStart && start < speechEnd)
                {
                    mixedBefore += echo[index] * echo[index];
                    mixedResidual += remainingEcho * remainingEcho;
                    nearPower += signal * signal;
                    nearCorrelation += processed[index] * signal;
                }
            }
        }

        var erle = 10 * Math.Log10(isolatedBefore / isolatedResidual);
        var mixedErle = 10 * Math.Log10(mixedBefore / mixedResidual);
        var preserved = nearCorrelation / nearPower;
        output.WriteLine(FormattableString.Invariant(
            $"ratio={ratio:F6}, retardo={delay:F2} tramas, ERLE={erle:F2} dB, reducción residual simultánea={mixedErle:F2} dB, proyección de amplitud cercana={preserved:F4}, congeladas={doubleTalk}/{Rate}"));
        Assert.True(erle > 35);
        Assert.True(mixedErle > 25);
        Assert.InRange(preserved, 0.98, 1.02);
        Assert.InRange(doubleTalk, Rate * 9 / 10, Rate);
    }

    [Fact]
    public void SyntheticClockAlignmentBenchmark()
    {
        // Independent device origins and a shared QPC epoch. Acoustic delay is still supplied.
        var playback = new DuplicationClockEstimator(Rate);
        var microphone = new DuplicationClockEstimator(Rate);
        const double actualRatio = 1.0005;
        ulong now = 0;
        for (var i = 0; i <= 400; i++)
        {
            now = 10_000_000 + (ulong)i * 100_000;
            playback.Observe(new(90000 + (ulong)Math.Round(i * BlockFrames * actualRatio), Rate, now), now);
            microphone.Observe(new(12000 + (ulong)i * BlockFrames, Rate, now), now);
        }
        var measured = playback.Read(now).EffectiveSampleRate / microphone.Read(now).EffectiveSampleRate;
        Assert.NotNull(measured);
        Assert.Equal(actualRatio, measured.Value, 8);

        var render = Noise(Rate * 4 + 1024);
        double Measure(double ratio, int delay = 734)
        {
            var canceller = new MicrophoneEchoReference(Rate, 64);
            var capture = new float[BlockFrames];
            var result = new float[BlockFrames];
            double input = 0, residual = 0;
            var end = 0;
            for (var start = 0; start < Rate * 4; start += BlockFrames)
            {
                var next = (int)Math.Ceiling((start + BlockFrames) * actualRatio);
                Assert.True(canceller.AppendRender(end, render.AsSpan(end, next - end)));
                end = next;
                for (var i = 0; i < BlockFrames; i++)
                    capture[i] = (float)(EchoAt(render, (start + i) * actualRatio - 734, actualRatio) +
                        0.0008 * Math.Sin((start + i) * Math.Tau * 1733 / Rate));
                canceller.Process(capture, result, new(start, start * ratio, ratio, delay));
                if (start < Rate * 2) continue;
                for (var i = 0; i < BlockFrames; i++)
                {
                    input += capture[i] * capture[i];
                    residual += result[i] * result[i];
                }
            }
            return 10 * Math.Log10(input / residual);
        }

        var nominal = Measure(1);
        var aligned = Measure(measured.Value);
        var early = Measure(measured.Value, 734 - Rate / 1000);
        var late = Measure(measured.Value, 734 + Rate / 1000);
        output.WriteLine(FormattableString.Invariant($"QPC +500 ppm ERLE nominal={nominal:F2} dB aligned={aligned:F2} dB delay-1ms={early:F2} dB delay+1ms={late:F2} dB"));
        Assert.True(aligned > 35 && aligned > nominal + 20);
        // A causal filter can add missing delay, but cannot recover future samples.
        Assert.True(early > 30 && early > late + 20);
    }

    [Fact]
    public void BypassesMissingInvalidOrEvictedReferenceAndSanitizesNonFiniteInput()
    {
        var canceller = new MicrophoneEchoReference(8000, 8);
        var capture = new float[] { 0.125f, -0.5f, float.PositiveInfinity, float.NaN };
        var actual = new float[4];
        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(0, 0, 1, 0)));
        Assert.Equal(new[] { 0.125f, -0.5f, 0, 0 }, actual);
        Assert.False(canceller.AppendRender(0, new[] { 0.25f, float.NaN, 0.25f }));
        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(4, 0, 1, 0)));

        var render = new float[MicrophoneEchoReference.MaximumPacketFrames];
        Array.Fill(render, 0.5f);
        for (var index = 0; index < 6; index++)
            Assert.True(canceller.AppendRender(index * render.Length, render));

        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(8, 0, 1, 0)));
        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(12, 3000, 1.5, 0)));
        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(16, 3000, 1, 2500)));
        Assert.Equal(new EchoReferenceResult(0, 4, 0), canceller.Process(capture, actual, new(20, double.NaN, 1, 0)));
        Assert.Equal(new[] { 0.125f, -0.5f, 0, 0 }, actual);
    }

    [Theory]
    [InlineData("endpoint")]
    [InlineData("render-gap")]
    [InlineData("capture-gap")]
    [InlineData("delay-jump")]
    public void DiscontinuitiesDropOldCoefficientsAndRestartWithBoundedAdaptation(string incident)
    {
        const int taps = 16;
        var canceller = new MicrophoneEchoReference(8000, taps);
        var render = Noise(4000);
        var capture = new float[BlockFrames];
        var actual = new float[BlockFrames];
        for (var start = 0; start < 3200; start += BlockFrames)
        {
            Assert.True(canceller.AppendRender(start, render.AsSpan(start, BlockFrames)));
            Scale(render.AsSpan(start, BlockFrames), capture, 0.45f);
            _ = canceller.Process(capture, actual, new(start, start, 1, 0));
        }
        Assert.All(actual, sample => Assert.InRange(Math.Abs(sample), 0, 1e-4));

        var referenceStart = incident == "render-gap" ? 3520 : 3200;
        var captureStart = incident == "capture-gap" ? 3520 : 3200;
        var delay = incident == "delay-jump" ? 3 : 0;
        if (incident == "endpoint")
            canceller.Reset();
        Assert.True(canceller.AppendRender(referenceStart, render.AsSpan(referenceStart, BlockFrames)));
        Scale(render.AsSpan(referenceStart - delay, BlockFrames), capture, -0.4f);
        var decision = canceller.Process(capture, actual, new(captureStart, referenceStart, 1, delay));
        Assert.Equal(capture[0], actual[0]);
        Assert.Equal(taps - 1, decision.Bypassed);
        Assert.All(actual, sample => Assert.InRange(sample, -1, 1));
    }

    [Fact]
    public void CannotCompensateAReferenceErrorOutsideItsShortFilter()
    {
        const int frames = Rate * 2;
        const double realDelay = 700;
        const double suppliedDelay = 300;
        var canceller = new MicrophoneEchoReference(Rate, 64);
        var render = Noise(frames);
        var capture = new float[BlockFrames];
        var processed = new float[BlockFrames];
        var before = 0d;
        var after = 0d;
        for (var start = 0; start < frames; start += BlockFrames)
        {
            canceller.AppendRender(start, render.AsSpan(start, BlockFrames));
            for (var index = 0; index < BlockFrames; index++)
                capture[index] = (float)EchoAt(render, start + index - realDelay, 1);
            canceller.Process(capture, processed, new(start, start, 1, suppliedDelay));

            if (start >= Rate)
            {
                for (var index = 0; index < BlockFrames; index++)
                {
                    before += capture[index] * capture[index];
                    after += processed[index] * processed[index];
                }
            }
        }

        var erle = 10 * Math.Log10(before / after);
        output.WriteLine(FormattableString.Invariant($"Error de retardo de 25 ms fuera del FIR: ERLE={erle:F2} dB"));
        Assert.InRange(erle, -4, 3);
    }

    [Fact]
    public void RejectsUnboundedBuffersAndSupportsExactlyInPlace()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new MicrophoneEchoReference(48001, 1));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MicrophoneEchoReference(48000, 257));
        var canceller = new MicrophoneEchoReference(48000, 256);
        Assert.Equal(100104, canceller.BufferBytes);
        var oversized = new float[MicrophoneEchoReference.MaximumPacketFrames + 1];
        Assert.Throws<ArgumentOutOfRangeException>(() => canceller.AppendRender(0, oversized));
        Assert.Throws<ArgumentOutOfRangeException>(() => canceller.Process(oversized, oversized, new(0, 0, 1, 0)));
        Assert.Throws<ArgumentException>(() => canceller.Process(oversized.AsSpan(0, 100), oversized.AsSpan(1), new(0, 0, 1, 0)));
        var data = new[] { 0.25f, 0.5f, -0.75f };
        Assert.Equal(new EchoReferenceResult(0, 3, 0), canceller.Process(data, data, new(0, 0, 1, 0)));
        Assert.Equal(new[] { 0.25f, 0.5f, -0.75f }, data);
    }

    [Fact]
    public void MeasuresBoundedWorstSizeWithoutPerPacketAllocations()
    {
        const int rate = 48000;
        const int packet = 480;
        const int blockCount = 300;
        var canceller = new MicrophoneEchoReference(rate, MicrophoneEchoReference.MaximumTaps);
        var render = Noise(packet);
        var capture = new float[packet];
        Scale(render, capture, 0.45f);
        var processed = new float[packet];

        void Run(int start, int count)
        {
            for (var block = start; block < start + count; block++)
            {
                var frame = block * packet;
                canceller.AppendRender(frame, render);
                canceller.Process(capture, processed, new(frame, frame, 1, 0));
            }
        }

        Run(0, 80);
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var cpuStart = process.TotalProcessorTime;
        var started = Stopwatch.GetTimestamp();
        var bytesStart = GC.GetAllocatedBytesForCurrentThread();
        Run(80, blockCount);
        var allocation = GC.GetAllocatedBytesForCurrentThread() - bytesStart;
        var wall = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        process.Refresh();
        var cpu = (process.TotalProcessorTime - cpuStart).TotalMilliseconds;
        Assert.Equal(0, allocation);
        Assert.All(processed, sample => Assert.InRange(Math.Abs(sample), 0, 0.001));
        output.WriteLine(FormattableString.Invariant(
            $"3 s de señal a 48 kHz y 256 taps, pared={wall:F2} ms, CPU proceso={cpu:F2} ms, memoria fija de arrays={canceller.BufferBytes} B, asignación por lote={allocation} B"));
    }

    private static double EchoAt(float[] render, double origin, double ratio) =>
        0.55 * RenderAt(render, origin) + 0.18 * RenderAt(render, origin - ratio * 8) -
        0.12 * RenderAt(render, origin - ratio * 23);

    private static double RenderAt(float[] render, double frame)
    {
        if (frame < 0)
            return 0;
        var left = (int)frame;
        var fraction = frame - left;
        return render[left] * (1 - fraction) + render[left + 1] * fraction;
    }

    private static double NearAt(int frame, int rate)
    {
        var time = (double)frame / rate;
        var envelope = 0.75 + 0.25 * Math.Sin(time * 2 * Math.PI * 4.5);
        var waveform = 0.22 * Math.Sin(time * 2 * Math.PI * 181) +
            0.15 * Math.Sin(time * 2 * Math.PI * 301) + 0.08 * Math.Sin(time * 2 * Math.PI * 701);
        return waveform * envelope;
    }

    private static float[] Noise(int frames)
    {
        var random = new Random(421);
        var signal = new float[frames];
        for (var index = 0; index < frames; index++)
            signal[index] = (float)(0.6 * (random.NextDouble() - 0.5));
        return signal;
    }

    private static void Scale(ReadOnlySpan<float> input, Span<float> samples, float gain)
    {
        for (var index = 0; index < input.Length; index++)
            samples[index] = input[index] * gain;
    }
}
