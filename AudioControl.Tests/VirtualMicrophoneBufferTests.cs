using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class VirtualMicrophoneBufferTests(ITestOutputHelper output)
{
    private static readonly DuplicationFormat Mono = new(48000, 1, 32, 32, PcmEncoding.Float);
    private const ulong Tick = DuplicationTime.UnitsPerSecond / 100;
    private const ulong Start = DuplicationTime.UnitsPerSecond;

    [Theory]
    [InlineData(0, 48000, 48000)]
    [InlineData(500, 44100, 48000)]
    [InlineData(-500, 48000, 44100)]
    public void CompensatesIndependentClocksForTwoMinutes(int ppm, int sourceRate, int renderRate)
    {
        var result = RunSimulation(ppm, sourceRate, renderRate, new double[12000]);
        Assert.Equal(0, result.DiscardedOutputFrames);
        Assert.Equal(0, result.DiscardedSourceFrames);
        Assert.Equal(renderRate / 100 * 4, result.SilentOutputFrames);
        Assert.InRange(result.DriftPpm!.Value, -ppm - 15, -ppm + 15);
        Assert.InRange(result.CorrectionPpm, -1250, 1250);
    }

    [Fact]
    public void LowLatencyVirtualHourMaintainsBoundedQueue()
    {
        var ages = new double[360000];
        using var process = Process.GetCurrentProcess();
        var before = process.TotalProcessorTime;
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var wall = Stopwatch.StartNew();
        var result = RunSimulation(0, 48000, 48000, ages, lowLatency: true);
        wall.Stop();
        var bytes = GC.GetAllocatedBytesForCurrentThread() - allocated;
        process.Refresh();
        Assert.Equal(0, result.DiscardedSourceFrames);
        Assert.Equal(0, result.DiscardedOutputFrames);
        Assert.Equal(960, result.SilentOutputFrames);
        Array.Sort(ages);
        Assert.InRange(ages[^1], 0, 90);
        output.WriteLine($"D7 3600 s virtual: wall={wall.Elapsed.TotalMilliseconds:F2} ms CPU={(process.TotalProcessorTime-before).TotalMilliseconds:F2} ms p50={ages[179999]:F2} p95={ages[341999]:F2} p99={ages[356399]:F2} maxAge={ages[^1]:F2} ms RSS={process.WorkingSet64} B allocated={bytes} B");
    }

    [Theory]
    [InlineData(500, 44100, 48000)]
    [InlineData(-500, 48000, 44100)]
    public void LowLatencyPreservesClockCorrection(int ppm, int sourceRate, int renderRate)
    {
        var result = RunSimulation(ppm, sourceRate, renderRate, new double[12000], lowLatency: true);
        Assert.Equal(0, result.DiscardedOutputFrames);
        Assert.Equal(0, result.DiscardedSourceFrames);
        Assert.Equal(renderRate / 100 * 2, result.SilentOutputFrames);
        Assert.InRange(result.DriftPpm!.Value, -ppm - 15, -ppm + 15);
        Assert.InRange(result.CorrectionPpm, -1250, 1250);
    }

    [Fact]
    public void ClockRegressionPurgesFutureAdmissions()
    {
        var queue = new VirtualMicrophoneBuffer(Mono, Mono, lowLatency: true);
        var source = Enumerable.Repeat(0.25f, 480).ToArray();
        for (ulong i = 0; i < 3; i++)
            queue.Add(source, new(480, 1920), Start + (i + 1) * Tick);
        var pcm = new byte[1920];
        var result = queue.Take(pcm, null, 0, Start);
        Assert.True(result.Silent);
        Assert.Equal(1440, result.Metrics.DiscardedOutputFrames);
        Assert.All(pcm, b => Assert.Equal(0, b));
    }

    [Fact]
    public void DiscontinuityAndExpiryCannotReplayOldSamples()
    {
        var queue = new VirtualMicrophoneBuffer(Mono, Mono);
        var source = Enumerable.Repeat(0.25f, 480).ToArray();
        var pcm = new byte[1920];
        for (ulong i = 0; i < 15; i++)
            queue.Add(source, new(480, 1920), Start + i * (Tick / 10));
        var taken = queue.Take(pcm, null, 0, Start + 2 * Tick);
        Assert.True(taken.Primed);
        Assert.Equal(2400, taken.Metrics.DiscardedOutputFrames);
        Assert.Contains(pcm, b => b != 0);

        queue.Invalidate();
        taken = queue.Take(pcm, null, 0, Start + 3 * Tick);
        Assert.True(taken.Silent);
        Assert.Equal(6720, taken.Metrics.DiscardedOutputFrames);
        queue.Add(source, new(480, 1920), Start + 4 * Tick);
        taken = queue.Take(pcm, null, 0, Start + 15 * Tick);
        Assert.True(taken.Silent);
        Assert.Equal(7200, taken.Metrics.DiscardedOutputFrames);
        Assert.All(pcm, b => Assert.Equal(0, b));
    }

    [Fact]
    public async Task ContentionDropsWithoutWaitingAndInvalidatesEarlierFrames()
    {
        var gate = new object();
        var queue = new VirtualMicrophoneBuffer(Mono, Mono, gate);
        var source = Enumerable.Repeat(0.25f, 480).ToArray();
        for (ulong i = 0; i < 5; i++)
            queue.Add(source, new(480, 1920), Start + i * Tick);
        var byteCount = 1920;
        using var dropped = new ManualResetEventSlim();
        Task producer;
        lock (gate)
        {
            producer = Task.Run(() =>
            {
                queue.Add(source, new(480, byteCount), Start + 5 * Tick);
                dropped.Set();
            });
            Assert.True(dropped.Wait(TimeSpan.FromSeconds(4)));
        }
        await producer;
        var result = queue.Take(new byte[byteCount], null, 0, Start + 6 * Tick);
        Assert.True(result.Silent);
        Assert.Equal(480, result.Metrics.DiscardedSourceFrames);
        Assert.Equal(2400, result.Metrics.DiscardedOutputFrames);
    }

    [Theory]
    [InlineData(16, 16, PcmEncoding.Integer)]
    [InlineData(24, 24, PcmEncoding.Integer)]
    [InlineData(32, 24, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Float)]
    public void ConvertsStereoAndMonoAndKeepsSilenceFreeOfPriorVoice(int bits, int valid, PcmEncoding encoding)
    {
        var destination = new DuplicationFormat(44100, 1, bits, valid, encoding);
        var queue = new VirtualMicrophoneBuffer(Mono with { Channels = 2 }, destination);
        var input = new float[960];
        for (var i = 0; i < input.Length; i += 2)
        {
            input[i] = 0.6f;
            input[i + 1] = -0.1f;
        }
        var pcm = new byte[441 * destination.FrameBytes];
        for (ulong i = 0; i < 5; i++)
        {
            queue.Add(input.AsSpan(0, 254), new(127, 0), Start + i * Tick);
            queue.Add(input.AsSpan(254), new(353, 0), Start + i * Tick + Tick / 4);
        }
        Assert.True(queue.Take(pcm, null, 0, Start + 5 * Tick).Primed);
        Assert.Equal(0.25, DuplicationPcmBuffer.Decode(pcm.AsSpan()[^destination.FrameBytes..], destination), 4);
        for (ulong i = 5; i < 10; i++)
        {
            queue.Add([], new(480, 0, Silent: true), Start + (i + 1) * Tick);
            queue.Take(pcm, null, 0, Start + (i + 1) * Tick);
        }
        Assert.All(pcm, b => Assert.Equal(0, b));

        var stereo = Mono with { Channels = 2 };
        queue = new VirtualMicrophoneBuffer(Mono, stereo);
        pcm = new byte[480 * stereo.FrameBytes];
        for (ulong i = 0; i < 5; i++)
            queue.Add(input.AsSpan(0, 480), new(480, 0), Start + i * Tick);
        Assert.True(queue.Take(pcm, null, 0, Start + 5 * Tick).Primed);
        var floats = MemoryMarshal.Cast<byte, float>(pcm.AsSpan());
        for (var i = 0; i < floats.Length; i += 2)
            Assert.Equal(floats[i], floats[i + 1]);
    }

    [Theory]
    [InlineData(2000)]
    [InlineData(-2000)]
    public void HandlesExcessiveDriftAndClockRegressionWithBoundedRecovery(int ppm)
    {
        var queue = new VirtualMicrophoneBuffer(Mono, Mono);
        var source = new float[481];
        var pcm = new byte[1920];
        var position = 0UL;
        for (var block = 0; block < 3500; block++)
        {
            var now = Start + (ulong)block * Tick;
            var next = (ulong)Math.Round((block + 1) * 480d * (1 + ppm * 1e-6));
            var count = (int)(next - position);
            var clock = block < 800 || block > 1400 ? new DuplicationClockSample(position, 48000, now) : (DuplicationClockSample?)null;
            if (block == 2000)
                clock = new(1, 48000, now);
            queue.Add(source, new(count, 0, TimestampError: block == 800, Clock: clock), now);
            var metrics = queue.Take(pcm, new((ulong)block * 480, 48000, now), 0, now).Metrics;
            if (block is 800 or 2000)
                Assert.Null(metrics.DriftPpm);
            if (block == 1700)
                Assert.Null(metrics.DriftPpm);
            if (block is 700 or 1950 or 3200)
                Assert.InRange(metrics.DriftPpm!.Value, -ppm - 15, -ppm + 15);
            Assert.InRange(metrics.BufferedMs, 0, 100);
            Assert.InRange(metrics.CorrectionPpm, -1250, 1250);
            position += (uint)count;
        }
    }

    [Fact]
    public void ReportsSimulatedLatencyCpuAndMemory()
    {
        _ = RunSimulation(0, 48000, 48000, new double[12000]);
        var ages = new double[12000];
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var managed = GC.GetAllocatedBytesForCurrentThread();
        var wall = Stopwatch.StartNew();
        var results = RunSimulation(500, 48000, 48000, ages);
        wall.Stop();
        managed = GC.GetAllocatedBytesForCurrentThread() - managed;
        process.Refresh();
        var cpuMs = (process.TotalProcessorTime - cpu).TotalMilliseconds;
        var sorted = ages[4..];
        Array.Sort(sorted);
        output.WriteLine($"RC8C 120 s simulados, p50 {sorted[sorted.Length / 2]:F1} ms, p95 {sorted[(int)(sorted.Length * 0.95)]:F1} ms. " +
            $"CPU proceso {cpuMs:F1} ms, pared {wall.Elapsed.TotalMilliseconds:F1} ms, asignación hilo {managed} B, RSS {process.WorkingSet64} B.");
        output.WriteLine($"Descartes {results.DiscardedOutputFrames}, tramas de silencio {results.SilentOutputFrames}.");
        Assert.InRange(managed, 1, 150_000);
        Assert.InRange(sorted[(int)(sorted.Length * 0.95)], 10, 90);
    }

    [Fact]
    public async Task SimulatedPipelineProcessesAndRendersWithoutOpeningWindowsAudio()
    {
        using var process = Process.GetCurrentProcess();
        var times = new List<double>(256);
        var engine = new MicrophoneEngine(true, new SyntheticMicrophoneBackend(() => new Reservation()),
            synthetic: new SyntheticMicrophoneBackend(() => new Reservation()),
            simulation: new SimulatedVirtualMicrophoneTransport(() => new Reservation()));
        engine.UpdateProcessing(MicrophoneProcessingSettings.Default with { ManualGainEnabled = true, ManualGainDb = 6 });

        var cpu = process.TotalProcessorTime;
        var start = Stopwatch.StartNew();
        try
        {
            Assert.True(engine.StartSimulation());
            await VirtualMicrophoneSessionTests.Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Sending);
            var firstSending = start.Elapsed.TotalMilliseconds;
            var initialSilence = engine.VirtualSnapshot.Metrics.SilentOutputFrames;
            while (start.Elapsed < TimeSpan.FromSeconds(2))
            {
                var current = engine.VirtualSnapshot;
                if (current.State == VirtualMicrophoneState.Sending)
                    times.Add(current.Metrics.OldestMs);
                await Task.Delay(10);
            }
            Assert.NotEmpty(times);
            var measured = engine.Snapshot;
            var end = engine.VirtualSnapshot.Metrics;
            output.WriteLine($"polls={times.Count} source={end.DiscardedSourceFrames} output={end.DiscardedOutputFrames} " +
                $"silent={end.SilentOutputFrames} received={measured.Received} correction={end.CorrectionPpm:F1}");
            // A percentile conditioned on Sending alone can hide a stream that repeatedly
            // purges most of its audio. Allow scheduler jitter, but fail on sustained gaps.
            Assert.InRange(end.DiscardedSourceFrames + end.DiscardedOutputFrames, 0, measured.Received / 4);
            Assert.InRange(end.SilentOutputFrames - initialSilence, 0, measured.Received / 4);
            Assert.InRange(measured.Processing.OutputPeak, 0.09, 0.11);
            times.Sort();
            process.Refresh();
            output.WriteLine($"RC8C simulación, primer estado Sending observado a {firstSending:F1} ms, cola p50 {times[times.Count / 2]:F1} ms, " +
                $"p95 {times[(int)(0.95 * times.Count)]:F1} ms. CPU proceso {(process.TotalProcessorTime - cpu).TotalMilliseconds:F1} ms, " +
                $"RSS {process.WorkingSet64} B, pared {start.Elapsed.TotalMilliseconds:F1} ms.");
        }
        finally { await engine.CloseAsync().WaitAsync(VirtualMicrophoneSessionTests.Timeout); }
        Assert.Equal(VirtualMicrophoneState.Idle, engine.VirtualSnapshot.State);
    }

    private sealed class Reservation : IDisposable
    {
        public void Dispose() { }
    }

    private static VirtualMicrophoneMetrics RunSimulation(int ppm, int sourceRate, int renderRate, double[] ages, bool lowLatency = false)
    {
        var queue = new VirtualMicrophoneBuffer(Mono with { SampleRate = sourceRate }, Mono with { SampleRate = renderRate },
            lowLatency: lowLatency);
        var input = Enumerable.Repeat(0.1f, 481).ToArray();
        var pcm = new byte[renderRate / 100 * Mono.FrameBytes];
        ulong position = 0;
        var metrics = new VirtualMicrophoneMetrics();
        for (var block = 0; block < ages.Length; block++)
        {
            var now = Start + (ulong)block * Tick;
            var next = (ulong)Math.Round((block + 1) * (sourceRate / 100d) * (1 + ppm * 1e-6));
            var count = (int)(next - position);
            queue.Add(input, new(count, 0, Clock: new(position, (ulong)sourceRate, now)), now);
            position = next;
            var result = queue.Take(pcm, new((ulong)block * (ulong)(renderRate / 100), (ulong)renderRate, now), 0, now);
            metrics = result.Metrics;
            ages[block] = metrics.OldestMs;
            if (block >= 4 && (metrics.BufferedMs is < 10 or > 90 || !result.Primed))
                throw new InvalidOperationException($"invalid occupancy at {block}: {metrics}");
        }
        return metrics;
    }
}
