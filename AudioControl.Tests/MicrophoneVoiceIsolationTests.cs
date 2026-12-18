using System.Buffers.Binary;
using System.Diagnostics;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed partial class MicrophoneVoiceIsolationTests(ITestOutputHelper output)
{
    private const int Rate = 48000;
    private static readonly MicrophoneProcessingSettings Isolation = new() { VoiceIsolationEnabled = true };
    private static readonly MicrophoneProcessingSettings Conventional = new()
        { NoiseReductionEnabled = true, NoiseIntensity = 0.8 };

    [Theory]
    [InlineData("constant")]
    [InlineData("fan")]
    [InlineData("keyboard")]
    [InlineData("impulse")]
    [InlineData("variable")]
    public void SyntheticNoiseComparison(string scene)
    {
        var random = new Random(992);
        var standard = new MicrophoneProcessingChain(Rate, 1);
        var adaptive = new MicrophoneProcessingChain(Rate, 1);
        standard.Configure(Conventional);
        adaptive.Configure(Isolation);
        Span<double> frame = stackalloc double[1];
        double original = 0, reference = 0, processed = 0;
        for (var i = 0; i < Rate * 4; i++)
        {
            var sample = NoiseSample(scene, i, random);
            frame[0] = sample;
            standard.Process(frame);
            var baseline = frame[0];
            frame[0] = sample;
            adaptive.Process(frame);
            if (i < Rate * 2)
                continue;
            original += sample * sample;
            reference += baseline * baseline;
            processed += frame[0] * frame[0];
        }
        var conventionalDb = 10 * Math.Log10(reference / original);
        var isolationDb = 10 * Math.Log10(processed / original);
        output.WriteLine(FormattableString.Invariant($"{scene} conventional={conventionalDb:F2} dB isolation={isolationDb:F2} dB"));
        Assert.InRange(isolationDb, -13, -5);
        Assert.True(isolationDb < conventionalDb);
    }

    private static double NoiseSample(string scene, int i, Random random)
    {
        var t = (double)i / Rate;
        var white = 2 * random.NextDouble() - 1;
        return scene switch
        {
            "fan" => 0.018 * Math.Sin(Math.Tau * 120 * t) + 0.004 * Math.Sin(Math.Tau * 240 * t) + 0.003 * white,
            "keyboard" => 0.003 * white + 0.17 * white * Math.Exp(-(i % 8231) / 135d),
            "impulse" => i % 8963 == 0 ? 0.6 : 0,
            "variable" => white * (0.021 + 0.018 * Math.Sin(Math.Tau * 1.7 * t)),
            _ => 0.022 * white
        };
    }

    [Theory]
    [InlineData("keyboard")]
    [InlineData("fan")]
    [InlineData("variable")]
    public void ConcurrentNoiseBenchmark(string scene)
    {
        foreach (var settings in new[] { Conventional, Isolation })
        {
            var chain = new MicrophoneProcessingChain(Rate, 1);
            chain.Configure(settings);
            var random = new Random(992);
            double noisePower = 0, error = 0, energy = 0, projection = 0;
            var frame = new double[1];
            for (var i = 0; i < Rate * 4; i++)
            {
                var noise = NoiseSample(scene, i, random);
                var clean = i < Rate * 2 ? 0 : Harmonics((double)i / Rate, 180) * 0.6;
                frame[0] = clean + noise;
                chain.Process(frame);
                if (i < Rate * 2) continue;
                noisePower += noise * noise;
                error += (frame[0] - clean) * (frame[0] - clean);
                energy += clean * clean;
                projection += frame[0] * clean;
            }
            var gain = 10 * Math.Log10(noisePower / error);
            output.WriteLine(FormattableString.Invariant(
                $"mixed {scene} isolation={settings.VoiceIsolationEnabled} improvement={gain:F2} dB projection={projection / energy:F4}"));
            Assert.True(double.IsFinite(gain));
            Assert.InRange(projection / energy, 0.7, 1.1);
        }
    }

    private static double Harmonics(double t, double pitch)
    {
        var phase = Math.Tau * pitch * t + 0.48 * Math.Sin(Math.Tau * 4 * t);
        return (0.062 + 0.018 * Math.Sin(Math.Tau * 3 * t)) *
            (Math.Sin(phase) + 0.68 * Math.Sin(2 * phase) + 0.4 * Math.Sin(3 * phase));
    }

    [Theory]
    [InlineData(8000, 100)]
    [InlineData(9999, 170)]
    [InlineData(44100, 240)]
    [InlineData(48000, 155)]
    [InlineData(192000, 310)]
    public void SyntheticHarmonicsInNoiseRetainLevelAndStereoPolarity(int rate, int pitch)
    {
        var chain = new MicrophoneProcessingChain(rate, 2);
        chain.Configure(Isolation);
        var random = new Random(184);
        Span<double> frame = stackalloc double[2];
        double energy = 0, projection = 0, error = 0, attack = 0, attackEnergy = 0;
        for (var i = -rate; i < rate; i++)
        {
            var useful = i < 0 ? 0 : Harmonics((double)i / rate, pitch);
            var mixture = useful + (random.NextDouble() - 0.5) * 0.014;
            frame[0] = mixture;
            frame[1] = -mixture;
            chain.Process(frame);
            if (frame[1] != -frame[0])
                Assert.Fail("Lost stereo balance");
            if (i < 0)
                continue;
            if (i < rate / 40)
            {
                attack += frame[0] * useful;
                attackEnergy += useful * useful;
                continue;
            }
            energy += useful * useful;
            projection += frame[0] * useful;
            error += (frame[0] - mixture) * (frame[0] - mixture);
        }
        var relativeError = Math.Sqrt(error / energy);
        output.WriteLine(FormattableString.Invariant($"rate={rate} pitch={pitch} projection={projection / energy:P2} attack25={attack / attackEnergy:P2} change={relativeError:P2}"));
        Assert.InRange(projection / energy, 0.95, 1.02);
        Assert.InRange(attack / attackEnergy, 0.75, 1.02);
        Assert.InRange(relativeError, 0, 0.05);
    }

    [Fact]
    public void CleanModulatedHarmonicsStayCloseToOriginal()
    {
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Isolation);
        Span<double> frame = stackalloc double[1];
        double original = 0, error = 0;
        for (var i = 0; i < 3 * Rate; i++)
        {
            var clean = 0.45 * Harmonics((double)i / Rate, 183);
            frame[0] = clean;
            chain.Process(frame);
            original += clean * clean;
            error += (frame[0] - clean) * (frame[0] - clean);
        }
        var relativeError = Math.Sqrt(error / original);
        output.WriteLine(FormattableString.Invariant($"clean normalized RMS error={relativeError:P2}"));
        Assert.InRange(relativeError, 0, 0.05);
    }

    [Fact]
    public void SimultaneousHissAndHarmonicsImproveErrorAgainstKnownCleanSignal()
    {
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Isolation);
        var random = new Random(932);
        Span<double> frame = stackalloc double[1];
        var baseline = new MicrophoneProcessingChain(Rate, 1);
        baseline.Configure(Conventional);
        double original = 0, processed = 0, reference = 0, projection = 0, conventionalError = 0;
        for (var i = -Rate * 2; i < Rate; i++)
        {
            var clean = i < 0 ? 0 : Harmonics((double)i / Rate, 180) * 0.6;
            var noise = (random.NextDouble() - 0.5) * 0.066;
            frame[0] = clean + noise;
            baseline.Process(frame);
            var conventional = frame[0];
            frame[0] = clean + noise;
            chain.Process(frame);
            if (i < 0)
                continue;
            conventionalError += (conventional - clean) * (conventional - clean);
            original += noise * noise;
            processed += (frame[0] - clean) * (frame[0] - clean);
            reference += clean * clean;
            projection += frame[0] * clean;
        }
        var improvement = 10 * Math.Log10(original / processed);
        output.WriteLine(FormattableString.Invariant($"mixture SNR={10 * Math.Log10(reference / original):F2} dB conventional={10 * Math.Log10(original / conventionalError):F2} dB improvement={improvement:F2} dB retained={projection / reference:P2}"));
        Assert.InRange(projection / reference, 0.9, 1.02);
        Assert.True(improvement > 3);
    }

    [Fact]
    public void WeakUnvoicedTailSurvivesAndAgcDoesNotUndoSuppressionInPauses()
    {
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Isolation with { AutoGainEnabled = true, AutoTargetDb = -18 });
        Span<double> frame = stackalloc double[1];
        var random = new Random(13);
        double tail = 0, filtered = 0;
        for (var i = -Rate; i < Rate * 2; i++)
        {
            var value = i < 0 ? Harmonics((double)i / Rate, 180) : (random.NextDouble() - 0.5) * 0.08;
            frame[0] = value;
            chain.Process(frame);
            if (i >= 0 && i < Rate / 16)
            {
                tail += value * value;
                filtered += frame[0] * frame[0] / (chain.AutomaticGain * chain.AutomaticGain);
            }
        }
        Assert.InRange(Math.Sqrt(filtered / tail), 0.8, 1.01);
        Assert.Equal(1, chain.AutomaticGain, 6);
    }

    [Fact]
    public void NoOutputQueueAndNoCrossChannelLeakWithRightOnlyInput()
    {
        var chain = new MicrophoneProcessingChain(Rate, 2);
        chain.Configure(Isolation);
        Span<double> frame = stackalloc double[2];
        frame[0] = 0;
        frame[1] = 0.5;
        chain.Process(frame);
        Assert.Equal(0.5, frame[1], 3);
        for (var i = 0; i < Rate; i++)
        {
            frame[1] = Harmonics((double)i / Rate, 140);
            chain.Process(frame);
            if (frame[0] != 0)
                Assert.Fail("Signal leaked into the silent channel");
        }
        Assert.InRange(chain.Periodicity, 0.9, 1);
        chain.Reset();
        Assert.Equal(0, chain.Periodicity);
        Assert.Equal(1, chain.IsolationGain);
    }

    [Fact]
    public void IntensitySwitchAndFadeOutAreSmoothAndReachExactBypass()
    {
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Isolation);
        Span<double> frame = stackalloc double[1];
        double previous = 0.01, strong = 0, light = 0;
        for (var i = 0; i < 2 * Rate; i++)
        {
            if (i == Rate)
            {
                strong = previous;
                chain.Configure(Isolation with { VoiceIsolationIntensity = 0.2 });
            }
            if (i == Rate * 3 / 2)
            {
                light = previous;
                chain.Configure(Conventional);
            }
            if (i == Rate * 13 / 8)
                chain.Configure(Isolation);
            if (i == Rate * 7 / 4)
                chain.Configure(MicrophoneProcessingSettings.Default);
            frame[0] = 0.01;
            chain.Process(frame);
            if (Math.Abs(frame[0] - previous) > 0.00005)
                Assert.Fail($"Abrupt transition at {i}: {previous} to {frame[0]}");
            previous = frame[0];
        }
        Assert.True(light > 2 * strong);
        Assert.Equal(0.01, previous);
        Assert.False(chain.IsolationActive);
    }

    [Fact]
    public void SignalFadesWhenIsolationIsTheLastActiveEffect()
    {
        var signal = new MicrophoneSignal(new(Rate, 1, 16, 16, false), 480);
        var data = new byte[960];
        for (var i = 0; i < data.Length; i += 2)
            BinaryPrimitives.WriteInt16LittleEndian(data.AsSpan(i), 500);
        var packet = new MicrophonePacket(480, data.Length);
        for (var i = 0; i < 100; i++)
            signal.Measure(data, packet, Isolation);
        var wet = signal.Publish(default, default);
        Assert.InRange(wet.Processing.IsolationReductionDb, 11, 13);
        signal.Measure(data, packet);
        var transition = signal.Publish(default, default);
        Assert.False(transition.Processing.IsolationActive);
        Assert.InRange(transition.Processing.OutputRms, wet.Processing.OutputRms, 0.8 * transition.Rms);
        for (var i = 0; i < 20; i++)
            signal.Measure(data, packet);
        _ = signal.Publish(default, default);
        signal.Measure(data, packet);
        var dry = signal.Publish(default, default);
        Assert.Equal(dry.Rms, dry.Processing.OutputRms);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void FullChainBudgetAndSyntheticEndurance(bool isolation)
    {
        const int frames = 480;
        var packetCount = Environment.GetEnvironmentVariable("AUDIOCONTROL_9F_STRESS") == "1" ? 360000 : 1000;
        var investigate = Environment.GetEnvironmentVariable("AUDIOCONTROL_D7_ALLOC_TRACE") == "1";
        // Fixed storage outside the measured interval. Record only the first eight changes.
        var changes = new (int Packet, long Between, long BeforeMeasure, long Measure, long Timer)[8];
        var changesCount = 0;
        var settings = (isolation ? Isolation : Conventional) with
        {
            HighPassEnabled = true, GateEnabled = true, ManualGainEnabled = true, ManualGainDb = 5,
            AutoGainEnabled = true, CompressorEnabled = true, LimiterEnabled = true, LimiterCeilingDb = -3
        };
        var signal = new MicrophoneSignal(new(Rate, 2, 32, 32, true), frames);
        var data = new byte[frames * 8];
        var random = new Random(399);
        for (var i = 0; i < frames; i++)
        {
            var value = (float)(Harmonics((double)i / Rate, 200) + random.NextDouble() * 0.02);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 8), value);
            BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(i * 8 + 4), -value);
        }
        var packet = new MicrophonePacket(frames, data.Length);
        var times = new double[packetCount];
        // Preserve the D6 warm-up and include the first silence in the measured interval.
        for (var i = 0; i < 200; i++)
            signal.Measure(data, packet, settings);
        _ = signal.Publish(default, default);
        using var process = Process.GetCurrentProcess();
        var memory = process.PrivateMemorySize64;
        var resident = process.WorkingSet64;
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var previous = allocated;
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < times.Length; i++)
        {
            var before = investigate ? GC.GetAllocatedBytesForCurrentThread() : 0;
            var tick = Stopwatch.GetTimestamp();
            var measuring = investigate ? GC.GetAllocatedBytesForCurrentThread() : 0;
            signal.Measure(data, packet with { Silent = i % 200 >= 170 }, settings);
            var measured = investigate ? GC.GetAllocatedBytesForCurrentThread() : 0;
            times[i] = Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
            if (investigate)
            {
                var after = GC.GetAllocatedBytesForCurrentThread();
                if (previous != after && changesCount < changes.Length)
                    changes[changesCount++] = (i, before - previous, measuring - before, measured - measuring, after - measured);
                previous = after;
            }
        }
        var wall = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
        if (investigate && previous != allocated + delta && changesCount < changes.Length)
            changes[changesCount++] = (packetCount, allocated + delta - previous, 0, 0, 0);
        if (investigate)
            for (var i = 0; i < changesCount; i++)
                output.WriteLine($"D7 allocation {changes[i]}");
        process.Refresh();
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        var result = signal.Publish(default, default);
        Array.Sort(times);
        output.WriteLine(FormattableString.Invariant(
            $"9F stereo isolation={isolation} packets={packetCount} wall={wall:F2} ms CPU={cpuMs:F2} ms p50={times[packetCount/2-1]:F4} ms p95={times[packetCount*95/100-1]:F4} ms p99={times[packetCount*99/100-1]:F4} ms max={times[^1]:F4} ms private={memory/1048576d:F2}->{process.PrivateMemorySize64/1048576d:F2} MiB workingSet={resident/1048576d:F2}->{process.WorkingSet64/1048576d:F2} MiB allocated={delta} B"));
        Assert.Equal(0, delta);
        Assert.Equal(packetCount * 10, result.WindowAudioMilliseconds);
        Assert.Equal(0, result.Dropped);
        Assert.Equal(0, result.Discontinuities);
        Assert.InRange(result.Processing.OutputPeak, 0.01, Math.Pow(10, -3 / 20d));
        Assert.InRange(result.Processing.OutputRms, 0.001, 0.7);
    }

    [Fact]
    public void SettingsAreExclusiveAndCompatibleWithOldProfiles()
    {
        Assert.False(System.Text.Json.JsonSerializer.Deserialize<MicrophoneProcessingSettings>("{}")!.HasEffects);
        Assert.False((Isolation with { NoiseReductionEnabled = true }).Normalize().NoiseReductionEnabled);
        Assert.Equal(0.8, (Isolation with { VoiceIsolationIntensity = double.NaN }).Normalize().VoiceIsolationIntensity);
        Assert.Equal(0.1, (Isolation with { VoiceIsolationIntensity = -2 }).Normalize().VoiceIsolationIntensity);
        Assert.Equal(1, (Isolation with { VoiceIsolationIntensity = 9 }).Normalize().VoiceIsolationIntensity);
    }

    [Fact]
    public void SilenceDropAndDiscontinuityClearHistoryWithoutReplayingSamples()
    {
        var signal = new MicrophoneSignal(new(Rate, 1, 32, 32, true), 480);
        var bytes = new byte[480 * 4];
        for (var i = 0; i < 480; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4 * i), (float)Harmonics((double)i / Rate, 200));
        var packet = new MicrophonePacket(480, bytes.Length);
        for (var i = 0; i < 25; i++)
            signal.Measure(bytes, packet, Isolation);
        var active = signal.Publish(default, default).Processing;
        Assert.True(active.IsolationActive);
        Assert.InRange(active.Periodicity, 0.8, 1);
        signal.Measure([], new(480, 0, Silent: true), Isolation);
        var silent = signal.Publish(default, default).Processing;
        Assert.Equal(0, silent.Periodicity);
        Assert.Equal(0, silent.OutputPeak);
        signal.Measure(bytes, packet, Isolation);
        signal.Measure([], packet, Isolation);
        Assert.Equal(480, signal.Publish(default, default).Dropped);
        BinaryPrimitives.WriteSingleLittleEndian(bytes, float.NaN);
        BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(4), float.MaxValue);
        signal.Measure(bytes, packet with { Discontinuity = true }, Isolation);
        var restored = signal.Publish(default, default);
        Assert.Equal(1, restored.SanitizedSamples);
        Assert.Equal(1, restored.Discontinuities);
        Assert.InRange(restored.Processing.OutputPeak, 0.9, 1);
        signal.Measure(bytes, packet, Conventional);
        Assert.False(signal.Publish(default, default).Processing.IsolationActive);
    }
}
