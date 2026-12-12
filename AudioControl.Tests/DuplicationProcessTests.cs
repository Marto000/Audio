using System.Buffers.Binary;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class DuplicationEngineTests
{
    [Theory]
    [InlineData(1, false)]
    [InlineData(4, true)]
    public async Task ProcessCaptureReusesTheDistributionWithoutOpeningAnEndpoint(int count, bool clock)
    {
        var fixture = new ProcessFixture(count, new TestProcessAdapter { ProvideClock = clock });
        var outputs = fixture.Request.Destinations.ToArray();
        outputs[0] = outputs[0] with { DelayMs = 50 };
        var request = fixture.Request with { LatencyProfile = DuplicationLatencyProfile.Low, Destinations = outputs };
        try
        {
            await StartAll(fixture.Engine, request);
            Assert.Equal(0, fixture.Backend.Captures);
            Assert.Equal(1, fixture.Adapter.Opens);
            Assert.Equal(fixture.Identity.ProcessId, fixture.Adapter.SelectedPid);
            Assert.Equal(44100, fixture.Engine.Snapshot.SourceFormat?.SampleRate);
            Assert.Equal(DuplicationError.Busy, (await fixture.Engine.StartAsync(Request(1))).Error);
            Assert.Equal(75, Destination(fixture.Engine, 1).Synchronization.TargetBufferMs);
            Assert.Equal(12000, Destination(fixture.Engine, 1).Metrics.CapacityFrames);

            var renders = fixture.Outputs(count);
            await WaitForGains(renders, Enumerable.Repeat(0.05f, count).ToArray());
            request.Destinations[0].Volume.ToggleMute();
            var expected = Enumerable.Repeat(0.05f, count).ToArray();
            expected[0] = 0;
            await WaitForGains(renders, expected);
            request.GeneralVolume.ToggleMute();
            await WaitForGains(renders, new float[count]);
            request.GeneralVolume.ToggleMute();
            request.Destinations[0].Volume.ToggleMute();
            if (clock)
                await Eventually(() => fixture.Engine.Snapshot.SourceClock.State == DuplicationClockState.Reliable);
            else
                Assert.Equal(DuplicationClockState.Unavailable, fixture.Engine.Snapshot.SourceClock.State);

            Volatile.Write(ref fixture.Adapter.Stream!.Mode, 1);
            await WaitForGains(renders, new float[count]);
            Volatile.Write(ref fixture.Adapter.Stream!.Mode, 2);
            await Eventually(() => Volatile.Read(ref fixture.Adapter.Stream!.EmptyPackets) >= 3);
            Volatile.Write(ref fixture.Adapter.Stream!.Discontinue, 1);
            Volatile.Write(ref fixture.Adapter.Stream!.Mode, 0);
            await Eventually(() => fixture.Engine.Snapshot.Destinations.All(item => item.Synchronization.Discontinuities == 1));
            await WaitForGains(renders, Enumerable.Repeat(0.05f, count).ToArray());

            if (count > 1)
            {
                renders[0].Failure = DuplicationError.DestinationDisconnected;
                await Eventually(() => Destination(fixture.Engine, 1).State == DuplicationState.Error);
                Assert.Equal(DuplicationState.Running, Destination(fixture.Engine, 2).State);
            }
            fixture.Guard.Lease!.Current = false;
            await Eventually(() => fixture.Engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.ProcessIdentityChanged, fixture.Engine.Snapshot.Error);
            Assert.Equal(1, fixture.Adapter.Opens);
            Assert.Equal(0, fixture.Backend.Captures);
        }
        finally { await fixture.Engine.StopAsync().WaitAsync(Timeout); }
        fixture.AssertReleased(count);
    }

    [Fact]
    public async Task ReusedIdentityBeforeActivationAndKnownChildRouteBlockCapture()
    {
        var fixture = new ProcessFixture(1);
        fixture.Catalog.Publish(new([fixture.Observed with { ProcessCreation = 57 }]));
        Assert.Equal(DuplicationError.ProcessIdentityChanged, (await fixture.Engine.StartAsync(fixture.Request)).Error);
        Assert.Equal(0, fixture.Adapter.Opens);

        fixture.Catalog.Publish(new([fixture.Observed, ProcessLoopbackContractTests.Session(77, endpoint: "output-1")]));
        Assert.Equal(DuplicationError.ProcessRouteConflict, (await fixture.Engine.StartAsync(fixture.Request)).Error);
        Assert.Equal(0, fixture.Adapter.Opens);
        Assert.Equal(0, fixture.Backend.Captures);
        Assert.Equal(1, fixture.Guard.Lease!.Disposed);
    }

    [Fact]
    public async Task ApplicationCaptureRequiresPlatformSupportAndExplicitValidation()
    {
        var fixture = new ProcessFixture(1, new TestProcessAdapter { IsSupported = false });
        Assert.Equal(DuplicationError.ProcessUnsupported, (await fixture.Engine.StartAsync(fixture.Request)).Error);
        Assert.Equal(0, fixture.Adapter.Opens);
        Assert.Equal(0, fixture.Backend.Captures);

        var disabled = new DuplicationEngine(false, fixture.Catalog, fixture.Guard);
        Assert.False(disabled.SupportsApplicationCapture);
        Assert.Equal(DuplicationError.Disabled, (await disabled.StartAsync(fixture.Request)).Error);
        Assert.Equal(0, fixture.Guard.Opens);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NextValidationDetectsNewAmbiguityOrKnownChildRouteEvenBeforeTheNextTreeScan(bool ambiguous)
    {
        var fixture = new ProcessFixture(4);
        var source = new ProcessLoopbackSource(fixture.Catalog, fixture.Guard, fixture.Adapter);
        var ids = fixture.Request.Destinations.Select(d => d.EndpointId).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var stream = source.Open(fixture.Identity, () => ids, CancellationToken.None);
        stream.Start();
        fixture.Catalog.Publish(new([fixture.Observed, ambiguous
            ? fixture.Observed with { IsMultiProcess = true }
            : ProcessLoopbackContractTests.Session(77, endpoint: "OUTPUT-4")]));

        var failure = Assert.Throws<DuplicationFailure>(stream.CheckEndpoint);
        Assert.Equal(ambiguous ? DuplicationError.ProcessIdentityChanged : DuplicationError.ProcessRouteConflict, failure.Error);
        Assert.Equal(0, fixture.Backend.Captures);
    }

    [Fact]
    public async Task CancellingIdleProcessCaptureReleasesThePacketWaitAndAllFourRenders()
    {
        var fixture = new ProcessFixture(4, new TestProcessAdapter { WaitUntilCancelled = true });
        try
        {
            await StartAll(fixture.Engine, fixture.Request);
            await fixture.Adapter.Stream!.Waiting.Task.WaitAsync(Timeout);
        }
        finally { await fixture.Engine.StopAsync().WaitAsync(Timeout); }
        fixture.AssertReleased(4);
        Assert.Equal(DuplicationStopReason.Requested, fixture.Engine.Snapshot.StopReason);
    }

    [Fact]
    public async Task ANewOriginalRouteStopsTheCopyButAFinishedAudioSessionAloneDoesNot()
    {
        var fixture = new ProcessFixture(1);
        try
        {
            await StartAll(fixture.Engine, fixture.Request);
            fixture.Catalog.Publish(new([]));
            await WaitForGains(fixture.Outputs(1), 0.05f);
            Assert.Equal(DuplicationState.Running, fixture.Engine.Snapshot.State);
            fixture.Catalog.Publish(new([ProcessLoopbackContractTests.Session(77, endpoint: "output-1")]));
            await Eventually(() => fixture.Engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.ProcessRouteConflict, fixture.Engine.Snapshot.Error);
            Assert.Equal(0, fixture.Backend.Captures);
        }
        finally { await fixture.Engine.StopAsync().WaitAsync(Timeout); }
        fixture.AssertReleased(1);
    }

    [Theory]
    [InlineData(null, false)]
    [InlineData(DuplicationError.ProcessActivationFailed, false)]
    [InlineData(DuplicationError.ProcessActivationTimeout, false)]
    [InlineData(null, true)]
    public async Task ActivationFailureCancellationOrIdentityLossNeverStartsACaptureOrFallsBack(
        DuplicationError? failure, bool cancel)
    {
        using var go = new ManualResetEventSlim();
        var adapter = new TestProcessAdapter { ActivationGate = go, Failure = failure };
        var fixture = new ProcessFixture(2, adapter);
        var starting = fixture.Engine.StartAsync(fixture.Request);
        await adapter.Entered.Task.WaitAsync(Timeout);
        Assert.Equal(DuplicationState.Preparing, fixture.Engine.Snapshot.State);
        Assert.Empty(fixture.Backend.Renders);
        Task? stopping = null;
        if (cancel)
            stopping = fixture.Engine.StopAsync();
        else if (failure is null)
            fixture.Catalog.Publish(new([fixture.Observed with { ProcessCreation = 12345 }]));
        go.Set();
        var result = await starting.WaitAsync(Timeout);
        if (stopping is not null)
            await stopping.WaitAsync(Timeout);
        Assert.Equal(cancel ? DuplicationError.Cancelled : failure ?? DuplicationError.ProcessIdentityChanged, result.Error);
        Assert.False(result.Started);
        Assert.Empty(fixture.Backend.Renders);
        Assert.Equal(0, fixture.Backend.Captures);
        Assert.Equal(0, fixture.Backend.ActiveLeases);
        Assert.Equal(1, fixture.Guard.Lease!.Disposed);
        if (adapter.Stream is { } stream)
        {
            Assert.False(stream.Started);
            Assert.Equal(1, stream.Disposed);
        }
    }

    [Fact]
    public Task ApplicationPickerUsesExplicitModeAndRejectsAnExistingOutputRoute() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var fixture = new ProcessFixture(1);
            var viewModel = new DuplicationViewModel(fixture.Engine, text => text, dispatcher, fixture.Catalog);
            var view = new DuplicationView { DataContext = viewModel };
            var source = new AudioDevice(SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
            viewModel.SetEndpoints(new([source, source with { Id = "output-1" }, source with { Id = "primary" }]));
            var mode = Assert.IsType<ComboBox>(view.FindName("SourceMode"));
            var application = Assert.IsType<ComboBox>(view.FindName("Application"));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.False(viewModel.ApplicationMode);
            mode.SelectedIndex = 1;
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(viewModel.ApplicationMode);
            Assert.False(viewModel.Start.CanExecute(null));
            Assert.Single(application.Items);
            application.SelectedIndex = 0;
            viewModel.CandidateId = "primary";
            Assert.False(viewModel.Add.CanExecute(null));
            viewModel.CandidateId = "output-1";
            viewModel.Add.Execute(null);
            Assert.True(viewModel.Start.CanExecute(null));
            viewModel.Start.Execute(null);
            try
            {
                await Eventually(() => fixture.Engine.Snapshot.State == DuplicationState.Running);
                await Eventually(() => viewModel.ActiveApplication.Length != 0);
                Assert.False(mode.IsEnabled);
                Assert.False(application.IsEnabled);
                Assert.Equal(1, fixture.Adapter.Opens);
                Assert.Equal(0, fixture.Backend.Captures);
            }
            finally { await viewModel.CloseAsync().WaitAsync(Timeout); }
            fixture.AssertReleased(1);
        });

    [Theory]
    [InlineData(1)]
    [InlineData(4)]
    public async Task ApplicationCaptureCyclesAndOptionalSyntheticPerformance(int count)
    {
        var fixture = new ProcessFixture(count, new TestProcessAdapter { ArtificialDelay = true, ProvideClock = true });
        var before = HandlesAfterCollection();
        var activationTimes = new List<double>();
        var stopTimes = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                Assert.True((await fixture.Engine.StartAsync(fixture.Request).WaitAsync(Timeout)).Started);
                activationTimes.Add(clock.Elapsed.TotalMilliseconds);
                await Eventually(() => fixture.Engine.Snapshot.Destinations.Count(item => item.State == DuplicationState.Running) == count);
            }
            finally
            {
                clock.Restart();
                await fixture.Engine.StopAsync().WaitAsync(Timeout);
                stopTimes.Add(clock.Elapsed.TotalMilliseconds);
            }
            fixture.AssertReleased(count);
        }
        Assert.Equal(0, fixture.Backend.Captures);
        Assert.Equal(20, fixture.Adapter.Opens);
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_MEASURE_PROCESS_LOOPBACK_TEST") != "1")
            return;

        var after = HandlesAfterCollection();
        try
        {
            await StartAll(fixture.Engine, fixture.Request);
            await Task.Delay(TimeSpan.FromSeconds(12));
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            var samples = new List<(double Resident, double Private, int Threads, int Handles, int Buffered)>();
            for (var i = 0; i <= 10; i++)
            {
                process.Refresh();
                samples.Add((process.WorkingSet64 / 1048576d, process.PrivateMemorySize64 / 1048576d,
                    process.Threads.Count, process.HandleCount,
                    fixture.Engine.Snapshot.Destinations.Sum(item => item.Metrics.BufferedFrames)));
                if (i < 10)
                    await Task.Delay(TimeSpan.FromSeconds(1));
            }
            var snapshots = fixture.Engine.Snapshot.Destinations;
            output.WriteLine($"process {count}: RAM {samples.Average(i => i.Resident):F2}/{samples.Average(i => i.Private):F2} MiB, " +
                $"CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F2} ms, " +
                $"threads {samples.Min(i => i.Threads)}–{samples.Max(i => i.Threads)}, handles {samples.Min(i => i.Handles)}–{samples.Max(i => i.Handles)}, " +
                $"buffer {samples.Min(i => i.Buffered)}/{samples.Average(i => i.Buffered):F0}/{samples.Max(i => i.Buffered)}, " +
                $"dropped {snapshots.Sum(i => i.Metrics.DroppedFrames)}, silence {snapshots.Sum(i => i.Metrics.MissingFrames)}, " +
                $"discontinuities {snapshots.Sum(i => i.Synchronization.Discontinuities)}, " +
                $"activation {activationTimes.Average():F2} ms, stop {stopTimes.Average():F2} ms");
        }
        finally { await fixture.Engine.StopAsync().WaitAsync(Timeout); }
        fixture.AssertReleased(count);
        output.WriteLine($"Handles after collection {before}/{after}/{HandlesAfterCollection()} (before cycles, after cycles and final).");
    }

    private sealed class ProcessFixture
    {
        public ProcessFixture(int count, TestProcessAdapter? adapter = null, TimeProvider? time = null)
        {
            Adapter = adapter ?? new();
            Catalog.Publish(new([Observed]));
            Identity = Catalog.Classify(Observed).Identity!;
            Engine = new(Backend, processSource: new(Catalog, Guard, Adapter), time: time);
            Request = DuplicationEngineTests.Request(count) with { SourceId = "", Application = Identity };
        }

        public AudioSession Observed { get; } = ProcessLoopbackContractTests.Session();
        public ProcessLoopbackIdentity Identity { get; }
        public ProcessLoopbackCatalog Catalog { get; } = new(12);
        public FakeBackend Backend { get; } = new() { RenderFactory = _ => new(MonoFloat) { SimulatedClockPpm = 0 } };
        public TestProcessGuard Guard { get; } = new();
        public TestProcessAdapter Adapter { get; }
        public DuplicationEngine Engine { get; }
        public DuplicationRequest Request { get; }

        public FakeRender[] Outputs(int count) => Enumerable.Range(1, count).Select(i => Backend.Renders[$"output-{i}"]).ToArray();

        public void AssertReleased(int count)
        {
            Assert.Equal(0, Backend.ActiveLeases);
            Assert.Equal(1, Guard.Lease!.Disposed);
            Assert.Equal(1, Adapter.Stream!.Disposed);
            Assert.Equal(0, Adapter.Stream.ThreadViolations);
            Assert.Equal(count, Backend.Renders.Count);
            Assert.All(Backend.Renders.Values, item => Assert.Equal(1, item.Disposed));
        }
    }

    private sealed class TestProcessGuard : IProcessLoopbackGuard
    {
        public TestProcessLease? Lease { get; private set; }
        public bool DenyAccess { get; set; }
        public int Opens { get; private set; }
        public IProcessLoopbackLease Open(ProcessLoopbackIdentity identity)
        {
            Opens++;
            if (DenyAccess)
                throw new UnauthorizedAccessException();
            return Lease = new(identity.ProcessId);
        }

        public sealed class TestProcessLease(uint root) : IProcessLoopbackLease
        {
            private readonly HashSet<uint> tree = [root, 77];
            public volatile bool Current = true;
            public bool IsCurrent => Current;
            public int Disposed { get; private set; }
            public IReadOnlySet<uint> ReadTree() => tree;
            public void Dispose() => Disposed++;
        }
    }

    private sealed class TestProcessAdapter : IProcessLoopbackAdapter
    {
        public bool IsSupported { get; init; } = true;
        public bool ArtificialDelay { get; init; }
        public bool WaitUntilCancelled { get; init; }
        public bool ProvideClock { get; init; }
        public ManualResetEventSlim? ActivationGate { get; init; }
        public DuplicationError? Failure { get; init; }
        public TaskCompletionSource Entered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Task<object>? PendingActivation { get; init; }
        public Action<object>? ReleaseLateClient { get; init; }
        public TimeSpan ActivationLimit { get; init; } = Timeout;
        public TestProcessStream? Stream { get; private set; }
        public int Opens { get; private set; }
        public uint SelectedPid { get; private set; }

        public IDuplicationCapture Open(uint processId, CancellationToken token)
        {
            Opens++;
            SelectedPid = processId;
            Entered.TrySetResult();
            if (PendingActivation is { } pending)
                ProcessActivationWait.Take(pending, ActivationLimit, token, ReleaseLateClient!);
            if (ActivationGate is not null)
                ActivationGate.Wait(token);
            if (Failure is { } error)
                throw new DuplicationFailure(error, new COMException());
            if (ArtificialDelay)
                ProcessActivationWait.Take(Task.Delay(12).ContinueWith(_ => true, TaskScheduler.Default),
                    Timeout, token, _ => { });
            return Stream = new(ProvideClock, WaitUntilCancelled);
        }
    }

    private sealed class TestProcessStream(bool clock, bool waitUntilCancelled) : IDuplicationCapture
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private readonly ulong epoch = DuplicationTime.Now;
        private bool emitted;
        private bool shortPacket;
        public bool Started { get; private set; }
        public int Disposed { get; private set; }
        public int ThreadViolations { get; private set; }
        public int Mode;
        public int Discontinue;
        public int EmptyPackets;
        public TaskCompletionSource Waiting { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public void WaitForPacket(CancellationToken token)
        {
            CheckEndpoint();
            if (waitUntilCancelled)
            {
                Waiting.TrySetResult();
                if (!token.WaitHandle.WaitOne(Timeout))
                    throw new TimeoutException();
            }
            else
                token.WaitHandle.WaitOne(5);
        }

        public DuplicationFormat Format { get; } = new(44100, 2, 16, 16, PcmEncoding.Integer);
        public int Capacity => 221;
        public void Start() { CheckEndpoint(); Started = true; }
        public void Dispose() { CheckEndpoint(); Disposed++; }
        public void CheckEndpoint()
        {
            if (Environment.CurrentManagedThreadId != thread)
                ThreadViolations++;
        }

        public DuplicationClockSample? ReadClock()
        {
            if (!clock)
                return null;
            var now = DuplicationTime.Now;
            return new((ulong)Math.Round((now - epoch) * (44100d / DuplicationTime.UnitsPerSecond)), 44100, now);
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            CheckEndpoint();
            var mode = Volatile.Read(ref Mode);
            silent = mode == 1;
            discontinuity = false;
            if (mode == 2 || emitted)
            {
                if (mode == 2)
                    Interlocked.Increment(ref EmptyPackets);
                emitted = false;
                return 0;
            }
            emitted = true;
            discontinuity = Interlocked.Exchange(ref Discontinue, 0) != 0;
            shortPacket = !shortPacket;
            var frames = shortPacket ? 220 : Capacity;
            if (!silent)
            {
                for (var i = 0; i < frames * Format.FrameBytes; i += sizeof(short))
                    BinaryPrimitives.WriteInt16LittleEndian(buffer.AsSpan(i), 16384);
            }
            return frames;
        }
    }
}
