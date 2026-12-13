using System.Buffers.Binary;
using System.Diagnostics;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class MicrophoneProcessingTests(ITestOutputHelper output)
{
    private static readonly MicrophoneFormat Stereo = new(48000, 2, 32, 32, true);
    private static readonly TimeSpan Deadline = TimeSpan.FromSeconds(5);
    private const int Frames = 480;

    [Fact]
    public void ValidatesEveryNumericSettingAndKeepsDefaultEffectsOff()
    {
        var settings = (MicrophoneProcessingSettings.Default with
        {
            NoiseIntensity = double.NaN, ActivityThresholdDb = -100, ManualGainDb = 90,
            AutoTargetDb = double.NegativeInfinity, CompressorThresholdDb = -1,
            CompressorRatio = 0, LimiterCeilingDb = double.PositiveInfinity, AttackMs = 0, ReleaseMs = 9000
        }).Normalize();
        Assert.False(settings.HasEffects);
        Assert.False(settings.HasActivity);
        Assert.Equal(0.6, settings.NoiseIntensity);
        Assert.Equal(-65, settings.ActivityThresholdDb);
        Assert.Equal(18, settings.ManualGainDb);
        Assert.Equal(-24, settings.AutoTargetDb);
        Assert.Equal(-6, settings.CompressorThresholdDb);
        Assert.Equal(1, settings.CompressorRatio);
        Assert.Equal(-1, settings.LimiterCeilingDb);
        Assert.Equal(2, settings.AttackMs);
        Assert.Equal(1000, settings.ReleaseMs);
    }

    [Fact]
    public void BypassMatchesInputIncludingNonFiniteAndMalformedPackets()
    {
        var signal = new MicrophoneSignal(Stereo, Frames);
        var bytes = Block((frame, channel) => frame % 2 == 0 ? float.NaN :
            channel == 0 ? float.NegativeInfinity : 1.25f);
        var original = bytes.ToArray();
        signal.Measure(bytes, new(Frames, bytes.Length));
        signal.Measure(bytes, new(1, 7));
        signal.Measure(bytes, new(1, 0, Silent: true));
        var result = signal.Publish(default, default);
        Assert.Equal(result.Rms, result.Processing.OutputRms);
        Assert.Equal(result.Peak, result.Processing.OutputPeak);
        Assert.True(result.Processing.OutputClipped);
        Assert.False(result.Processing.ActivityEvaluated);
        Assert.Equal(1, result.Dropped);
        Assert.Equal(original, bytes);
    }

    [Fact]
    public void MeterOnlyDetectsActivityWithoutAlteringSignal()
    {
        var signal = new MicrophoneSignal(Stereo, Frames);
        var bytes = Block((_, _) => 0.1f);
        signal.Measure(bytes, new(Frames, bytes.Length), MicrophoneProcessingSettings.Default with { ActivityEnabled = true });
        var result = signal.Publish(default, default);
        Assert.True(result.Processing.ActivityEvaluated);
        Assert.True(result.Processing.ActivityDetected);
        Assert.Equal(result.Rms, result.Processing.OutputRms);
        Assert.Equal(result.Peak, result.Processing.OutputPeak);
    }

    [Fact]
    public void DiscontinuityClearsGainHistoryAndFullBypassIsImmediate()
    {
        var signal = new MicrophoneSignal(Stereo, Frames);
        var data = Block((_, _) => 0.25f);
        var settings = MicrophoneProcessingSettings.Default with { LimiterEnabled = true, LimiterCeilingDb = -12 };
        var loud = Block((_, _) => 1.5f);
        signal.Measure(loud, new(Frames, loud.Length), settings);
        var limited = signal.Publish(default, default);
        Assert.True(limited.Clipped);
        Assert.False(limited.Processing.OutputClipped);
        Assert.True(limited.Processing.GainReductionDb > 10);

        signal.Measure(data, new(Frames, data.Length, Discontinuity: true), settings);
        var reset = signal.Publish(default, default);
        Assert.Equal(reset.Peak, reset.Processing.OutputPeak);
        Assert.Equal(0, reset.Processing.GainReductionDb);
        Assert.Equal(1, reset.Discontinuities);

        signal.Measure(loud, new(Frames, loud.Length), settings);
        _ = signal.Publish(default, default);
        signal.Measure(data, new(Frames, data.Length));
        reset = signal.Publish(default, default);
        Assert.Equal(reset.Peak, reset.Processing.OutputPeak);
        Assert.Equal(reset.Rms, reset.Processing.OutputRms);
        Assert.Equal(0, reset.Processing.GainReductionDb);
    }

    [Fact]
    public async Task PublishesAtomicLiveChangesAndKeepsCaptureManual()
    {
        var backend = new Backend();
        var disabled = new MicrophoneEngine(false, backend);
        var next = MicrophoneProcessingSettings.Default with
        {
            VoiceIsolationEnabled = true, ManualGainEnabled = true, ManualGainDb = 18, LimiterEnabled = true
        };
        disabled.UpdateProcessing(next);
        Assert.False(disabled.ProcessingSettings.HasEffects);
        Assert.False(disabled.Start("mic"));

        var engine = new MicrophoneEngine(true, backend);
        try
        {
            engine.UpdateProcessing(next);
            Assert.Equal(0, backend.Opens);
            Assert.True(engine.Start("mic"));
            await WaitFor(() => engine.Snapshot.Processing.OutputPeak > 0.7);
            Assert.InRange(engine.Snapshot.Processing.OutputPeak, 0.7, Math.Pow(10, -1 / 20d));
            await Task.WhenAll(Enumerable.Range(0, 4).Select(lane => Task.Run(() =>
            {
                for (var index = 0; index < 250; index++)
                    engine.UpdateProcessing(next with
                    {
                        ManualGainDb = (index + lane) % 18, CompressorEnabled = index % 2 == 0,
                        VoiceIsolationEnabled = index % 3 == 0, NoiseReductionEnabled = index % 3 == 1
                    });
            })));
            engine.UpdateProcessing(MicrophoneProcessingSettings.Default);
            await WaitFor(() => engine.Snapshot is { State: MicrophoneState.Capturing, Peak: > 0 } active &&
                active.Peak == active.Processing.OutputPeak && active.Rms == active.Processing.OutputRms);
            Assert.Equal(1, backend.Opens);

            engine.SetSuspended(true);
            await WaitFor(() => !engine.Snapshot.ResourcesInUse);
            engine.SetSuspended(false);
            Assert.Equal(1, backend.Opens);
            Assert.Equal(default, engine.Snapshot.Processing);
        }
        finally { await engine.CloseAsync().WaitAsync(Deadline); }
        Assert.Equal(1, backend.Releases);
    }

    [Fact]
    public Task DesktopResetDisablesAllEffectsWithoutOpeningAFlow() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var backend = new Backend();
            var engine = new MicrophoneEngine(true, backend);
            var view = new MicrophoneViewModel(engine, key => key, dispatcher);
            Assert.All(view.Effects, option => Assert.False(option.Enabled));
            foreach (var option in view.Effects)
                option.Enabled = true;
            Assert.True(engine.ProcessingSettings.HasEffects);
            view.ResetEffects.Execute(null);
            Assert.Equal(MicrophoneProcessingSettings.Default, engine.ProcessingSettings);
            Assert.All(view.Effects, option => Assert.False(option.Enabled));
            Assert.Equal(0, backend.Opens);
            await view.CloseAsync();
        });

    [Fact]
    public void IndividualNoiseBypassFadesWhileAnotherEffectRemainsOn()
    {
        var chain = new MicrophoneProcessingChain(48000, 1);
        var unity = MicrophoneProcessingSettings.Default with { ManualGainEnabled = true };
        chain.Configure(unity with { NoiseReductionEnabled = true, NoiseIntensity = 1 });
        Span<double> frame = stackalloc double[1];
        for (var index = 0; index < 48000; index++)
        {
            frame[0] = 0.01;
            chain.Process(frame);
        }
        var filtered = frame[0];
        Assert.InRange(filtered, 0.001, 0.008);
        chain.Configure(unity);
        frame[0] = 0.01;
        chain.Process(frame);
        Assert.InRange(frame[0], filtered, filtered + 0.00005);
        for (var index = 0; index < 12000; index++)
        {
            frame[0] = 0.01;
            chain.Process(frame);
        }
        Assert.Equal(0.01, frame[0]);
    }

    [Fact]
    public void FullChainHandlesMaximumStereoPacketWithFixedMemory()
    {
        const int capacity = MicrophoneEngine.MaximumFrames;
        var format = Stereo with { SampleRate = 192000 };
        var signal = new MicrophoneSignal(format, capacity);
        var bytes = new byte[capacity * format.FrameBytes];
        for (var offset = 0; offset < bytes.Length; offset += 4)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(offset), offset % 8 == 0 ? float.MaxValue : float.NaN);

        var settings = AllEffects();
        var packet = new MicrophonePacket(capacity, bytes.Length, Occupied: capacity);
        signal.Measure(bytes, packet, settings);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        signal.Measure(bytes, packet, settings);
        var allocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
        var counters = signal.Publish(default, default);
        Assert.Equal(0, allocation);
        Assert.Equal(2L * capacity, counters.Received);
        Assert.Equal(capacity, counters.Occupied);
        Assert.Equal(0, counters.Dropped);
        Assert.True(double.IsFinite(counters.Processing.OutputRms));
        Assert.InRange(counters.Processing.OutputPeak, 0, Math.Pow(10, -1 / 20d));
    }

    [Fact]
    public void SyntheticPerStageCost()
    {
        var baseline = MicrophoneProcessingSettings.Default;
        (string Name, MicrophoneProcessingSettings Settings)[] scenarios =
        [
            ("Bypass", baseline),
            ("Ruido", baseline with { NoiseReductionEnabled = true }),
            ("Actividad y puerta", baseline with { GateEnabled = true }),
            ("Ganancia manual", baseline with { ManualGainEnabled = true, ManualGainDb = 3 }),
            ("Ganancia automática", baseline with { AutoGainEnabled = true }),
            ("Compresor", baseline with { CompressorEnabled = true }),
            ("Limitador", baseline with { LimiterEnabled = true, LimiterCeilingDb = -6 }),
            ("Cadena completa", AllEffects())
        ];
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var resident = process.WorkingSet64;
        var privateMemory = process.PrivateMemorySize64;
        const int packets = 500;
        var random = new Random(84);
        var active = Block((frame, channel) =>
            (float)(0.75 * Math.Sin((frame + channel) * Math.PI / 24) + (random.NextDouble() - 0.5) * 0.02));
        var quiet = Block((_, _) => (float)((random.NextDouble() - 0.5) * 0.02));
        var packet = new MicrophonePacket(Frames, active.Length, Occupied: Frames);
        foreach (var (name, settings) in scenarios)
        {
            var signal = new MicrophoneSignal(Stereo, Frames);
            for (var index = 0; index < 100; index++)
                signal.Measure(active, packet, settings);

            process.Refresh();
            var cpu = process.TotalProcessorTime;
            var start = Stopwatch.GetTimestamp();
            var before = GC.GetAllocatedBytesForCurrentThread();
            for (var index = 0; index < packets; index++)
                signal.Measure(index % 100 < 55 ? active : quiet, packet, settings);
            var allocation = GC.GetAllocatedBytesForCurrentThread() - before;
            var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            process.Refresh();
            var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            var metrics = signal.Publish(default, default);
            Assert.Equal(0, metrics.Dropped);
            Assert.Equal(Frames, metrics.Occupied);
            Assert.Equal(0, allocation);
            Assert.True(double.IsFinite(metrics.Processing.OutputRms));
            output.WriteLine(FormattableString.Invariant(
                $"{name}: 5 s señal, pared {elapsed:F2} ms, CPU proceso {cpuMs:F2} ms, {allocation} B asignados en trabajador"));
        }
        process.Refresh();
        output.WriteLine(FormattableString.Invariant(
            $"Residente {resident / 1048576d:F2}->{process.WorkingSet64 / 1048576d:F2} MiB, privada {privateMemory / 1048576d:F2}->{process.PrivateMemorySize64 / 1048576d:F2} MiB"));
    }

    [Theory]
    [InlineData(8000)]
    [InlineData(44100)]
    [InlineData(48000)]
    [InlineData(192000)]
    public void HighPassRejectsDcAndRumbleWithoutMixingChannels(int rate)
    {
        var chain = new MicrophoneProcessingChain(rate, 2);
        chain.Configure(new() { HighPassEnabled = true, HighPassHz = 100 });
        Span<double> frame = stackalloc double[2];
        double lowPower = 0, highPower = 0;
        for (var index = 0; index < rate; index++)
        {
            frame[0] = 0.1 + 0.25 * Math.Sin(index * 2 * Math.PI * 20 / rate);
            frame[1] = -0.15 + 0.25 * Math.Sin(index * 2 * Math.PI * 1000 / rate);
            chain.Process(frame);
            if (index >= rate / 2)
            {
                lowPower += frame[0] * frame[0];
                highPower += frame[1] * frame[1];
            }
        }
        Assert.InRange(Math.Sqrt(lowPower * 4 / rate) / 0.25, 0.19, 0.20);
        Assert.InRange(Math.Sqrt(highPower * 4 / rate) / 0.25, 0.99, 1.001);
        chain.Reset();
        frame.Clear();
        chain.Process(frame);
        Assert.Equal(0d, frame[0]);
        Assert.Equal(0d, frame[1]);
    }

    [Fact]
    public void FilterChangesStayContinuousAndReachExactDrySignal()
    {
        var chain = new MicrophoneProcessingChain(48000, 1);
        var settings = new MicrophoneProcessingSettings { HighPassEnabled = true, ManualGainEnabled = true };
        chain.Configure(settings);
        Span<double> frame = stackalloc double[1];
        var previous = 0.2;
        for (var index = 0; index < 18000; index++)
        {
            if (index == 100)
                chain.Configure(settings with { HighPassHz = 180 });
            if (index == 8000)
                chain.Configure(settings with { HighPassEnabled = false });
            frame[0] = 0.2;
            chain.Process(frame);
            Assert.InRange(Math.Abs(frame[0] - previous), 0, 0.001);
            previous = frame[0];
        }
        Assert.Equal(0.2, previous);
    }

    [Fact]
    public void SilentPacketsSuppressFilterTailsAndReportIndependentWindowCounters()
    {
        var signal = new MicrophoneSignal(Stereo, Frames);
        var settings = AllEffects() with { HighPassEnabled = true };
        var data = Block((index, channel) => index == 0 ? float.NaN : channel == 0 ? float.MaxValue : -1f);
        signal.Measure(data, new(Frames, data.Length, TimestampError: true), settings);
        var first = signal.Publish(default, default);
        Assert.Equal(2, first.SanitizedSamples);
        Assert.Equal(1, first.TimestampErrors);
        Assert.True(first.Clipped);
        Assert.True(double.IsFinite(first.Rms));
        Assert.False(first.Processing.OutputClipped);
        Assert.Equal(10, first.WindowAudioMilliseconds);
        Assert.Equal(first.ProcessingMilliseconds, first.MaxPacketMilliseconds);

        signal.Measure([], new(Frames, 0, Silent: true), settings);
        var silence = signal.Publish(first, default);
        Assert.Equal(0, silence.Processing.OutputPeak);
        Assert.Equal(0, silence.Processing.OutputRms);
        Assert.Equal(0, silence.Peak);
        Assert.Equal(1, silence.TimestampErrors);
        Assert.Equal(0, signal.Publish(silence, default).MaxPacketMilliseconds);
    }

    [Theory]
    [InlineData(6, 40)]
    [InlineData(36, 500)]
    public void AdjustableGateHoldsThenClosesWithoutAutomaticMakeup(double depth, double hold)
    {
        var chain = new MicrophoneProcessingChain(48000, 1);
        chain.Configure(new()
        {
            GateEnabled = true, GateDepthDb = depth, GateHoldMs = hold, ActivityThresholdDb = -20,
            AutoGainEnabled = true, AutoTargetDb = -12
        });
        Span<double> frame = stackalloc double[1];
        for (var index = 0; index < 48000 * 2; index++)
        {
            frame[0] = index < 4800 ? 0.15 : 0.02;
            chain.Process(frame);
            if (index == 4800 + (int)(48 * hold))
                Assert.True(chain.ActivityDetected);
            if (index == 4800 + (int)(48 * hold) + 4800)
                Assert.False(chain.ActivityDetected);
        }
        Assert.InRange(chain.AutomaticGain, 0.99999, 1.00001);
        Assert.Equal(Math.Pow(10, -depth / 20) * 0.02, frame[0], 6);
    }

    [Fact]
    public void ManualBoostCannotTurnSubthresholdNoiseIntoAgcActivity()
    {
        var dynamics = new MicrophoneDynamics(48000);
        dynamics.Configure(new() { ManualGainEnabled = true, ManualGainDb = 18, AutoGainEnabled = true });
        Span<double> frame = stackalloc double[2];
        for (var index = 0; index < 48000; index++)
        {
            frame[0] = frame[1] = 0.002;
            dynamics.Process(frame);
        }
        Assert.Equal(1, dynamics.AutomaticGain);
        frame[0] = 0.95;
        frame[1] = -0.475;
        dynamics.Process(frame);
        Assert.Equal(Math.Pow(10, -0.1 / 20), frame[0], 12);
        Assert.Equal(-frame[0] / 2, frame[1], 12);
    }

    [Fact]
    public void ProfileParametersAreBoundedBeforeReachingTheWorker()
    {
        var settings = new MicrophoneProcessingSettings
        {
            HighPassHz = double.PositiveInfinity, GateHoldMs = -1, GateDepthDb = 500
        }.Normalize();
        Assert.Equal(80, settings.HighPassHz);
        Assert.Equal(40, settings.GateHoldMs);
        Assert.Equal(36, settings.GateDepthDb);
        Assert.False(settings.HasEffects);
    }

    [Fact]
    public void SyntheticPacketBudgetAndAllocations()
    {
        const int count = 1000;
        var times = new double[count];
        var bytes = Block((index, channel) => (float)(0.6 * Math.Sin((index + channel) * Math.PI / 24)));
        var settings = AllEffects() with { HighPassEnabled = true };
        var signal = new MicrophoneSignal(Stereo, Frames);
        var packet = new MicrophonePacket(Frames, bytes.Length, Occupied: Frames);
        for (var i = 0; i < 200; i++)
            signal.Measure(bytes, packet, settings);
        _ = signal.Publish(default, default);
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < count; i++)
        {
            var tick = Stopwatch.GetTimestamp();
            signal.Measure(bytes, packet, settings);
            times[i] = Stopwatch.GetElapsedTime(tick).TotalMilliseconds;
        }
        var wall = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var allocation = GC.GetAllocatedBytesForCurrentThread() - allocated;
        process.Refresh();
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        Array.Sort(times);
        var metrics = signal.Publish(default, default);
        Assert.Equal(0, allocation);
        Assert.Equal(0, metrics.Dropped);
        Assert.Equal(10000, metrics.WindowAudioMilliseconds);
        Assert.InRange(metrics.MaxPacketMilliseconds, 0, times[^1]);
        Assert.True(double.IsFinite(metrics.Processing.OutputRms));
        output.WriteLine(FormattableString.Invariant(
            $"9D stereo 48 kHz, 1000 x 10 ms: wall={wall:F2} ms CPU={cpuMs:F2} ms p50={times[499]:F4} ms p95={times[949]:F4} ms max={times[^1]:F4} ms allocated={allocation} B"));
    }

    private static MicrophoneProcessingSettings AllEffects() => MicrophoneProcessingSettings.Default with
    {
        NoiseReductionEnabled = true, GateEnabled = true, ManualGainEnabled = true, ManualGainDb = 4,
        AutoGainEnabled = true, CompressorEnabled = true, LimiterEnabled = true
    };

    private static byte[] Block(Func<int, int, float> value)
    {
        var data = new byte[Frames * Stereo.FrameBytes];
        for (var frame = 0; frame < Frames; frame++)
            for (var channel = 0; channel < Stereo.Channels; channel++)
                BinaryPrimitives.WriteSingleLittleEndian(data.AsSpan(frame * Stereo.FrameBytes + channel * 4),
                    value(frame, channel));
        return data;
    }

    private static async Task WaitFor(Func<bool> condition)
    {
        var start = Stopwatch.GetTimestamp();
        while (!condition())
        {
            Assert.True(Stopwatch.GetElapsedTime(start) < Deadline, "Timed out waiting for live capture metrics.");
            await Task.Delay(5);
        }
    }

    private sealed class Backend : IMicrophoneBackend
    {
        public int Opens, Releases;

        public IDisposable Acquire() => new Lease();
        public IMicrophoneStream Open(string endpointId, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Opens);
            return new Stream(this);
        }

        private sealed class Lease : IDisposable
        {
            public void Dispose() { }
        }

        private sealed class Stream(Backend owner) : IMicrophoneStream
        {
            private bool ready;
            private readonly byte[] data = Block((_, _) => 0.25f);

            public MicrophoneFormat Format => Stereo;
            public int Capacity => Frames;
            public void Start(CancellationToken cancellation) => cancellation.ThrowIfCancellationRequested();
            public void Wait(CancellationToken cancellation)
            {
                ready = !cancellation.WaitHandle.WaitOne(10);
            }

            public MicrophonePacket Read(byte[] buffer)
            {
                if (!ready)
                    return default;
                ready = false;
                data.CopyTo(buffer, 0);
                return new(Frames, data.Length, Occupied: Frames);
            }

            public void Dispose() => Interlocked.Increment(ref owner.Releases);
        }
    }
}
