using System.Buffers.Binary;
using System.Diagnostics;
using System.Globalization;
using System.Resources;
using System.Text;
using System.Text.RegularExpressions;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class CommercialReadinessTests
{
    [Theory]
    [InlineData("Strings")]
    [InlineData("Items")]
    public void SpanishAndEnglishIncludeTheSameKeysAndPlaceholders(string name)
    {
        var resources = new ResourceManager($"AudioControl.App.Resources.{name}", typeof(MainWindow).Assembly);
        var es = resources.GetResourceSet(CultureInfo.InvariantCulture, true, false)!;
        var en = resources.GetResourceSet(CultureInfo.GetCultureInfo("en"), true, false)!;
        static string[] Keys(ResourceSet set) => set.Cast<System.Collections.DictionaryEntry>()
            .Select(entry => (string)entry.Key).Order(StringComparer.Ordinal).ToArray();
        static string[] Placeholders(string value) => Regex.Matches(value, @"\{(\d+)")
            .Select(match => match.Groups[1].Value).Order().ToArray();
        var keys = Keys(es);
        Assert.NotEmpty(keys);
        Assert.Equal(keys, Keys(en));
        foreach (var key in keys)
        {
            var original = es.GetString(key)!;
            var translated = en.GetString(key)!;
            Assert.False(string.IsNullOrWhiteSpace(original) || string.IsNullOrWhiteSpace(translated), key);
            Assert.Equal(CompositeFormat.Parse(original).MinimumArgumentCount, CompositeFormat.Parse(translated).MinimumArgumentCount);
            Assert.Equal(Placeholders(original), Placeholders(translated));
        }
    }

    [Fact]
    public void StartupChangesRefuseForeignPathsAndExtraArguments()
    {
        const string path = @"C:\Local App\AudioControl.App.exe";
        Assert.False(WindowsStartupRegistration.HasOwnedEntry(null, path));
        Assert.True(WindowsStartupRegistration.HasOwnedEntry($"\"{path.ToUpperInvariant()}\"", path));
        Assert.Throws<InvalidOperationException>(() => WindowsStartupRegistration.HasOwnedEntry($"\"{path}\" --extra", path));
        Assert.Throws<InvalidOperationException>(() => WindowsStartupRegistration.HasOwnedEntry("\"other.exe\"", path));
        Assert.Throws<InvalidOperationException>(() => WindowsStartupRegistration.HasOwnedEntry(1, path));
    }
}

public sealed partial class DuplicationEngineTests
{
    [Fact]
    public async Task SyntheticCombinedLoadReleasesFourLanesAndMicrophone()
    {
        var backend = new FakeBackend { CaptureClockPpm = 0, RenderFactory = _ => new(MonoFloat) { SimulatedClockPpm = 0 } };
        var engine = new DuplicationEngine(backend);
        var microphone = new MicrophoneEngine(true, new ToneBackend());
        var measure = Environment.GetEnvironmentVariable("AUDIOCONTROL_9G_MEASURE") == "1";
        microphone.UpdateProcessing(new()
        {
            VoiceIsolationEnabled = true, GateEnabled = true, ManualGainEnabled = true, HighPassEnabled = true,
            AutoGainEnabled = true, CompressorEnabled = true, LimiterEnabled = true
        });
        try
        {
            await StartAll(engine, 4);
            if (measure)
                await Sample("duplication");
            Assert.True(microphone.Start("synthetic"));
            await Eventually(() => microphone.Snapshot.Received > 0);
            if (measure)
                await Sample("combined");
            if (Environment.GetEnvironmentVariable("AUDIOCONTROL_10_SOAK") == "1")
            {
                for (var minute = 1; minute <= 3; minute++)
                {
                    var before = microphone.Snapshot.Received;
                    await Sample($"combined-minute-{minute}", 60000);
                    Assert.True(microphone.Snapshot.Received > before);
                    var lanes = engine.Snapshot.Destinations;
                    Assert.Equal(4, lanes.Count);
                    Assert.All(lanes, lane =>
                    {
                        Assert.Equal(DuplicationState.Running, lane.State);
                        Assert.InRange(lane.Metrics.BufferedFrames, 0, lane.Metrics.CapacityFrames);
                    });
                    output.WriteLine($"Minute {minute} micDrops={microphone.Snapshot.Dropped} laneDrops={lanes.Sum(lane => lane.Metrics.DroppedFrames)} overflows={lanes.Sum(lane => lane.Metrics.OverflowEvents)}");
                }
            }
            Assert.Equal(4, engine.Snapshot.Destinations.Count(d => d.State == DuplicationState.Running));
            Assert.True(microphone.Snapshot.Processing.IsolationActive);
            Assert.Equal(0, microphone.Snapshot.Dropped);
            await engine.StopAsync().WaitAsync(Timeout);
            if (measure)
                await Sample("microphone");
            Assert.Equal(MicrophoneState.Capturing, microphone.Snapshot.State);
        }
        finally
        {
            await Task.WhenAll(microphone.CloseAsync(), engine.CloseAsync()).WaitAsync(Timeout);
        }
        AssertReleased(backend, 4);
        Assert.False(microphone.Snapshot.ResourcesInUse);

        async Task Sample(string scenario, int duration = 6000)
        {
            if (duration == 6000)
                await Task.Delay(1500);
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var privateBytes = process.PrivateMemorySize64;
            var handles = process.HandleCount;
            var allocated = GC.GetTotalAllocatedBytes(true);
            var start = Stopwatch.GetTimestamp();
            await Task.Delay(duration);
            var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
            var bytes = GC.GetTotalAllocatedBytes(true) - allocated;
            process.Refresh();
            var used = (process.TotalProcessorTime - cpu).TotalMilliseconds;
            output.WriteLine(FormattableString.Invariant(
                $"9G {scenario} ms={ms:F0} CPUms={used:F2} CPU%={100 * used / ms / Environment.ProcessorCount:F3} privateMiB={privateBytes/1048576d:F2}->{process.PrivateMemorySize64/1048576d:F2} residentMiB={process.WorkingSet64/1048576d:F2} threads={process.Threads.Count} handles={handles}->{process.HandleCount} allocated={bytes}"));
        }
    }

    private sealed class ToneBackend : IMicrophoneBackend, IMicrophoneStream, IDisposable
    {
        private bool ready;
        private readonly byte[] tone = new byte[480 * 4];
        public MicrophoneFormat Format => new(48000, 1, 32, 32, true);
        public int Capacity => 480;
        public IDisposable Acquire() => this;
        public IMicrophoneStream Open(string endpointId, CancellationToken token) => this;
        public void Start(CancellationToken token)
        {
            for (var i = 0; i < 480; i++)
            {
                var t = Math.Tau * i / 240;
                BinaryPrimitives.WriteSingleLittleEndian(tone.AsSpan(i * 4), (float)(0.1 * Math.Sin(t) + 0.06 * Math.Sin(2 * t)));
            }
        }
        public void Wait(CancellationToken token) => ready = !token.WaitHandle.WaitOne(10);
        public MicrophonePacket Read(byte[] buffer)
        {
            if (!ready)
                return default;
            ready = false;
            tone.CopyTo(buffer, 0);
            return new(Capacity, tone.Length);
        }
        public void Dispose() => Array.Clear(tone);
    }

    [Fact]
    public Task PowerNotificationFailureBlocksDuplicationBeforeAcquiringAnyStream() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var backend = new FakeBackend();
            var engine = new DuplicationEngine(backend);
            var view = new DuplicationViewModel(engine, key => key, dispatcher);
            try
            {
                view.DisableAfterPowerNotificationFailure();
                Assert.False(view.ValidationEnabled);
                Assert.False(view.Start.CanExecute(null));
                Assert.Equal("MicrophoneErrorPowerNotificationsUnavailable", view.Guidance);
                Assert.False((await engine.StartAsync(Request(1))).Started);
                Assert.Equal(0, backend.Leases);
            }
            finally { await view.CloseAsync(); }
        });

    [Fact]
    public void SyntheticMeterCost()
    {
        var sessions = Enumerable.Range(0, 24).Select(i => AudioSessionGroupingTests.Session(i.ToString())).ToArray();
        var group = Assert.Single(AudioSessionGrouping.Build(sessions));
        var levels = sessions.ToDictionary(s => s.Key, _ => 40);
        var row = new MixerMeterRow(key => key);
        var events = 0;
        row.PropertyChanged += (_, _) => events++;
        row.SetPeak(group.Peak(levels));
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        var start = Stopwatch.GetTimestamp();
        for (var i = 0; i < 10000; i++)
        {
            levels[sessions[^1].Key] = 50 + i % 50;
            row.SetPeak(group.Peak(levels));
        }
        var ms = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var delta = GC.GetAllocatedBytesForCurrentThread() - allocated;
        output.WriteLine(FormattableString.Invariant($"9G meter ms={ms:F2} events={events} allocated={delta}"));
        Assert.Equal(20003, events);
        Assert.Equal(0, delta);
        Assert.Equal(99, row.Peak);
        Assert.True(row.HasPeak);
    }
}
