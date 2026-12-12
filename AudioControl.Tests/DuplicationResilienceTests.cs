using System.Collections.Concurrent;
using System.Diagnostics;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class DuplicationEngineTests
{
    [Fact]
    public async Task DisabledEngineDoesNotAdvertiseAvailableProcessCapture()
    {
        var fixture = new ProcessFixture(4);
        var engine = new DuplicationEngine(backend: null, processSource: new(fixture.Catalog, fixture.Guard, fixture.Adapter));
        Assert.False(engine.SupportsApplicationCapture);
        Assert.Equal(DuplicationError.Disabled, (await engine.StartAsync(fixture.Request)).Error);
        Assert.Equal(0, fixture.Guard.Opens);
        Assert.Equal(0, fixture.Adapter.Opens);
    }

    [Fact]
    public async Task CancellationWhileAcquiringLeaseDoesNotOpenAnyEndpoint()
    {
        using var cancel = new CancellationTokenSource();
        var backend = new FakeBackend { SessionAcquired = cancel.Cancel };
        var engine = new DuplicationEngine(backend);
        var result = await engine.StartAsync(Request(4), cancel.Token).WaitAsync(Timeout);
        Assert.Equal(DuplicationError.Cancelled, result.Error);
        Assert.Equal(DuplicationStopReason.Cancelled, engine.Snapshot.StopReason);
        Assert.Equal(0, backend.Captures);
        Assert.Equal(0, backend.ActiveLeases);
        Assert.Empty(backend.Renders);
        try { await StartAll(engine, 4); }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Fact]
    public async Task StoppingUnopenedOutputDoesNotWaitForSourceActivationOrStartItsWorker()
    {
        using var resume = new ManualResetEventSlim();
        var fixture = new ProcessFixture(4, new TestProcessAdapter { ActivationGate = resume });
        var engine = fixture.Engine;
        var start = engine.StartAsync(fixture.Request);
        try
        {
            await fixture.Adapter.Entered.Task.WaitAsync(Timeout);
            var stop = engine.StopDestinationAsync("output-2");
            Assert.True(stop.IsCompletedSuccessfully);
            Assert.Equal(DuplicationState.Stopped, Destination(engine, 2).State);
            Assert.False(start.IsCompleted);
            resume.Set();
            Assert.True((await start.WaitAsync(Timeout)).Started);
            await Eventually(() => engine.Snapshot.Destinations.Count(row => row.State == DuplicationState.Running) == 3);
            Assert.Equal(DuplicationState.Partial, engine.Snapshot.State);
            Assert.False(fixture.Backend.Renders.ContainsKey("output-2"));
        }
        finally
        {
            resume.Set();
            await engine.StopAsync().WaitAsync(Timeout);
        }
        fixture.AssertReleased(3);
    }

    [Fact]
    public async Task PacketBurstIsDrainedBeforeWaitingAndExternalCancellationUnblocksCapture()
    {
        using var cancellation = new CancellationTokenSource();
        BurstCapture? stream = null;
        var backend = new FakeBackend { CaptureFactory = () => stream = new BurstCapture() };
        var engine = new DuplicationEngine(backend, time: new WatchdogTime());
        try
        {
            Assert.True((await engine.StartAsync(Request(4), cancellation.Token).WaitAsync(Timeout)).Started);
            await Eventually(() => engine.Snapshot.Destinations.All(row => row.State == DuplicationState.Running));
            Assert.Equal(33, await stream!.FirstWait.Task.WaitAsync(Timeout));
            cancellation.Cancel();
            await Eventually(() => !engine.Snapshot.ResourcesInUse);
            Assert.Equal(DuplicationStopReason.Cancelled, engine.Snapshot.StopReason);
            Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
            Assert.Equal(1, stream.Disposed);
            Assert.Equal(0, stream.ThreadViolations);
            Assert.Equal(0, backend.ActiveLeases);
            Assert.All(backend.Renders.Values, render => Assert.Equal(1, render.Disposed));
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    private sealed class BurstCapture() : FakeStream(MonoFloat), IDuplicationCapture
    {
        private int packets;
        public TaskCompletionSource<int> FirstWait { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            CheckThread();
            silent = true;
            discontinuity = false;
            if (packets == 33)
                return 0;
            packets++;
            return Capacity;
        }

        public void WaitForPacket(CancellationToken token)
        {
            CheckThread();
            FirstWait.TrySetResult(packets);
            if (!token.WaitHandle.WaitOne(Timeout))
                throw new TimeoutException();
        }
    }

    [Fact]
    public async Task WatchdogKeepsTheLeaseAcrossAnUnresponsiveInitialization()
    {
        using var release = new ManualResetEventSlim();
        var time = new WatchdogTime();
        var backend = new FakeBackend { CaptureStartGate = release };
        var events = new ConcurrentQueue<DuplicationDiagnostic>();
        var engine = new DuplicationEngine(backend, time: time, report: events.Enqueue);
        var starting = engine.StartAsync(Request(4));
        try
        {
            await backend.CaptureEntered.Task.WaitAsync(Timeout);
            time.Advance(TimeSpan.FromSeconds(7));
            Assert.False(starting.IsCompleted);
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(DuplicationError.InitializationTimeout, (await starting.WaitAsync(Timeout)).Error);
            Assert.Equal(DuplicationState.InterventionRequired, engine.Snapshot.State);
            Assert.False(engine.Snapshot.CanRestart);
            Assert.True(engine.Snapshot.ResourcesInUse);
            Assert.Equal(1, backend.ActiveLeases);
            Assert.Same(engine.StopAsync(), engine.StopAsync());
            Assert.False(engine.StopAsync().IsCompleted);
            Assert.Equal(DuplicationError.Busy, (await engine.StartAsync(Request(1))).Error);
            Assert.Empty(backend.Renders);
        }
        finally
        {
            release.Set();
            await engine.StopAsync().WaitAsync(Timeout);
        }

        AssertReleased(backend, 0);
        Assert.Equal(DuplicationState.Error, engine.Snapshot.State);
        Assert.True(engine.Snapshot.CanRestart);
        try { await StartAll(engine, 1); }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 1);
        Assert.Contains(events, e => e.Fault.Operation == DuplicationOperation.Recovery && e.Recovered == true);
    }

    [Fact]
    public async Task ABlockedRenderIsIsolatedAndCloseTracksItUntilItReturns()
    {
        using var release = new ManualResetEventSlim();
        var time = new WatchdogTime();
        var backend = new FakeBackend
        {
            RenderFactory = id => new(MonoFloat) { BlockRender = id == "output-1" ? release : null }
        };
        var engine = new DuplicationEngine(backend, time: time);
        try
        {
            await StartAll(engine, 2);
            var held = backend.Renders["output-1"];
            var healthy = backend.Renders["output-2"];
            await held.RenderBlocked.Task.WaitAsync(Timeout);

            // Move the healthy worker's heartbeat forward while the first one is blocked.
            for (var i = 0; i < 2; i++)
            {
                time.Advance(TimeSpan.FromSeconds(1));
                var writes = healthy.Rendered;
                await Eventually(() => healthy.Rendered > writes);
            }
            // Let the source resume at this timestamp too before advancing past the threshold.
            await Eventually(() => healthy.Rendered >= 15);
            time.Advance(TimeSpan.FromSeconds(1));
            Assert.Equal(DuplicationState.Partial, engine.Snapshot.State);
            Assert.Equal(DuplicationState.InterventionRequired, Destination(engine, 1).State);
            Assert.Equal(DuplicationError.WorkerTimeout, Destination(engine, 1).Error);
            await WaitForGains([healthy], 0.1f);

            var closing = engine.CloseAsync();
            Assert.Same(closing, engine.StopAsync());
            time.Advance(TimeSpan.FromSeconds(3));
            Assert.Equal(DuplicationState.InterventionRequired, engine.Snapshot.State);
            Assert.Equal(DuplicationStopReason.Closing, engine.Snapshot.StopReason);
            Assert.False(closing.IsCompleted);
            Assert.Equal(1, backend.ActiveLeases);
        }
        finally
        {
            release.Set();
            await engine.CloseAsync().WaitAsync(Timeout);
        }
        AssertReleased(backend, 2);
        Assert.Equal(DuplicationError.Closed, (await engine.StartAsync(Request(1))).Error);
    }

    [Fact]
    public Task DefaultRolesDoNotMoveTheExplicitSourceAndPartialStateOffersManualRecovery() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var backend = new FakeBackend();
            var engine = new DuplicationEngine(backend);
            var viewModel = new DuplicationViewModel(engine, key => key, dispatcher);
            var source = new AudioDevice(SourceId, "Source", AudioDirection.Output, AudioDeviceState.Active,
                AudioDeviceRoles.Multimedia, null, null);
            var output1 = source with { Id = "output-1", Name = "First output", DefaultRoles = AudioDeviceRoles.None };
            var output2 = output1 with { Id = "output-2", Name = "Second output" };
            viewModel.SetEndpoints(new([source, output1, output2]));
            viewModel.SourceId = source.Id;
            viewModel.CandidateId = output1.Id;
            viewModel.Add.Execute(null);
            viewModel.CandidateId = output2.Id;
            viewModel.Add.Execute(null);
            try
            {
                viewModel.Start.Execute(null);
                await Eventually(() => engine.Snapshot.Destinations.All(row => row.State == DuplicationState.Running));
                viewModel.SetEndpoints(new([source with { DefaultRoles = AudioDeviceRoles.None },
                    output1 with { DefaultRoles = AudioDeviceRoles.Multimedia }, output2]));
                Assert.Equal(source.Id, viewModel.SourceId);
                Assert.Equal(1, backend.Captures);

                backend.Renders[output1.Id].Failure = DuplicationError.FormatChanged;
                await Eventually(() => viewModel.Status == "DuplicationPartial");
                Assert.Equal("DuplicationPartialAction", viewModel.RecoveryAction);
                Assert.Equal("DuplicationFailureFormatChanged", viewModel.Destinations[0].Error);
                Assert.Equal("DuplicationRunning", viewModel.Destinations[1].Status);
                Assert.False(viewModel.Start.CanExecute(null));
                viewModel.Stop.Execute(null);
                await Eventually(() => viewModel.Start.CanExecute(null));
                Assert.Equal(1, backend.Captures);
                AssertReleased(backend, 2);
            }
            finally { await viewModel.CloseAsync().WaitAsync(Timeout); }
        });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnOutstandingProcessActivationRetainsExclusionUntilLateClientRelease(bool cancel)
    {
        var time = new WatchdogTime();
        var pending = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var released = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var adapter = new TestProcessAdapter
        {
            PendingActivation = pending.Task,
            ReleaseLateClient = item => released.SetResult(item),
            ActivationLimit = cancel ? Timeout : TimeSpan.FromMilliseconds(20)
        };
        var fixture = new ProcessFixture(1, adapter, time);
        var engine = fixture.Engine;
        using var cancellation = new CancellationTokenSource();
        var starting = engine.StartAsync(fixture.Request, cancellation.Token);
        var client = new object();
        try
        {
            await adapter.Entered.Task.WaitAsync(Timeout);
            if (cancel)
            {
                cancellation.Cancel();
                time.Advance(TimeSpan.FromMilliseconds(250));
                time.Advance(TimeSpan.FromSeconds(3));
            }
            var expected = cancel ? DuplicationError.WorkerTimeout : DuplicationError.ProcessActivationTimeout;
            Assert.Equal(expected, (await starting.WaitAsync(Timeout)).Error);
            Assert.Equal(DuplicationState.InterventionRequired, engine.Snapshot.State);
            Assert.Equal(1, fixture.Backend.ActiveLeases);
            Assert.Equal(DuplicationError.Busy, (await engine.StartAsync(Request(1))).Error);
            Assert.False(engine.StopAsync().IsCompleted);
            Assert.Null(adapter.Stream);
            Assert.Empty(fixture.Backend.Renders);
        }
        finally
        {
            pending.TrySetResult(client);
            await engine.StopAsync().WaitAsync(Timeout);
        }
        Assert.Same(client, await released.Task.WaitAsync(Timeout));
        Assert.Equal(0, fixture.Backend.ActiveLeases);
        Assert.Equal(1, fixture.Guard.Lease!.Disposed);
        Assert.Equal(0, fixture.Backend.Captures);
        Assert.Null(adapter.Stream);
        Assert.True(engine.Snapshot.CanRestart);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SuspendOrResumeStopsAnExistingSessionAndOnlyExplicitStartRecovers(bool receivesSuspend)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            engine.SetSuspended(receivesSuspend);
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationStopReason.Suspended, engine.Snapshot.StopReason);
            Assert.Equal(DuplicationError.SystemSuspended, engine.Snapshot.Error);
            AssertReleased(backend, 2);
            if (receivesSuspend)
            {
                Assert.False(engine.Snapshot.CanRestart);
                Assert.Equal(DuplicationError.SystemSuspended, (await engine.StartAsync(Request(2))).Error);
                engine.SetSuspended(false);
            }
            Assert.Equal(1, backend.Captures);
            Assert.True(engine.Snapshot.CanRestart);
            await StartAll(engine, 2);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 2);
        Assert.Equal(2, backend.Captures);
    }

    [Theory]
    [InlineData(DuplicationError.AudioServiceUnavailable)]
    [InlineData(DuplicationError.FormatChanged)]
    public async Task SourceInvalidationRequiresAnExplicitStartAndReopensTheEndpoints(DuplicationError error)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 4);
            var oldCapture = backend.Capture;
            oldCapture.Failure = error;
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(error, engine.Snapshot.Error);
            Assert.Equal(DuplicationOperation.Validate, engine.Snapshot.Fault?.Operation);
            Assert.All(engine.Snapshot.Destinations, row => Assert.Equal(0, row.Metrics.BufferedFrames));
            AssertReleased(backend, 4);
            Assert.Equal(1, backend.Captures);
            if (error == DuplicationError.AudioServiceUnavailable)
            {
                backend.CaptureOpenError = error;
                Assert.Equal(error, (await engine.StartAsync(Request(4)).WaitAsync(Timeout)).Error);
                Assert.Equal(0, backend.ActiveLeases);
                backend.CaptureOpenError = DuplicationError.None;
            }
            await StartAll(engine, 4);
            Assert.NotSame(oldCapture, backend.Capture);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Fact]
    public async Task DeniedProcessQueryReportsAccessFailureAndNeverFallsBack()
    {
        var fixture = new ProcessFixture(1);
        fixture.Guard.DenyAccess = true;
        var result = await fixture.Engine.StartAsync(fixture.Request).WaitAsync(Timeout);
        Assert.Equal(DuplicationError.AccessDenied, result.Error);
        Assert.Equal(DuplicationComponent.Source, fixture.Engine.Snapshot.Fault?.Component);
        Assert.Equal(0, fixture.Adapter.Opens);
        Assert.Equal(0, fixture.Backend.Captures);
        Assert.Equal(0, fixture.Backend.ActiveLeases);
        Assert.Empty(fixture.Backend.Renders);
    }

    [Fact]
    public async Task AReusedPidInTheInventoryStopsTheCopiesWithoutAdoptingTheNewProcess()
    {
        var fixture = new ProcessFixture(1);
        try
        {
            await StartAll(fixture.Engine, fixture.Request);
            fixture.Catalog.Publish(new([fixture.Observed with { ProcessCreation = 57 }]));
            await Eventually(() => fixture.Engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.ProcessIdentityChanged, fixture.Engine.Snapshot.Error);
            Assert.Equal(DuplicationError.ProcessIdentityChanged, (await fixture.Engine.StartAsync(fixture.Request)).Error);
            Assert.Equal(1, fixture.Adapter.Opens);
            Assert.Equal(0, fixture.Backend.Captures);
        }
        finally { await fixture.Engine.StopAsync().WaitAsync(Timeout); }
        Assert.Equal(0, fixture.Backend.ActiveLeases);
        Assert.Equal(1, fixture.Adapter.Stream!.Disposed);
        Assert.Equal(1, fixture.Guard.Lease!.Disposed);
    }

    [Theory]
    [InlineData(unchecked((int)0x88890004), DuplicationError.DestinationDisconnected)]
    [InlineData(unchecked((int)0x88890026), DuplicationError.DestinationDisconnected)]
    [InlineData(unchecked((int)0x88890010), DuplicationError.AudioServiceUnavailable)]
    [InlineData(unchecked((int)0x80070005), DuplicationError.AccessDenied)]
    public void NativeFaultClassificationPreservesTheHResult(int code, DuplicationError error)
    {
        var failure = Assert.Throws<DuplicationFailure>(() =>
            WindowsDuplicationBackend.CheckEndpoint(code, DuplicationError.DestinationDisconnected));
        var diagnostic = DuplicationFailure.Describe(failure, DuplicationError.PlaybackFailed,
            DuplicationComponent.Destination, DuplicationOperation.Write);
        Assert.Equal(new(error, DuplicationComponent.Destination, DuplicationOperation.Write, code), diagnostic);
    }

    [Fact]
    public async Task SimultaneousEndpointLossReleasesAllWorkersAndReportsNoDestinations()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 4);
            await Task.WhenAll(backend.Renders.Values.Select(render =>
                Task.Run(() => render.Failure = DuplicationError.DestinationDisconnected)));
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.NoActiveDestinations, engine.Snapshot.Error);
            Assert.All(engine.Snapshot.Destinations, row =>
                Assert.Equal(DuplicationError.DestinationDisconnected, row.Error));
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Theory]
    [InlineData(false, 1)]
    [InlineData(false, 4)]
    [InlineData(true, 1)]
    [InlineData(true, 4)]
    public async Task OneHundredSeededRecoveryCycles(bool application, int count)
    {
        const int cycles = 100;
        var random = new Random(0x3F);
        var fixture = application ? new ProcessFixture(count) : null;
        var backend = fixture?.Backend ?? new FakeBackend();
        var engine = fixture?.Engine ?? new DuplicationEngine(backend);
        var starts = new List<double>();
        var stops = new List<double>();
        var injected = 0;
        DuplicationError[] failures = [DuplicationError.PlaybackFailed, DuplicationError.DestinationDisconnected,
            DuplicationError.FormatChanged, DuplicationError.AudioServiceUnavailable];
        var recoveryFailures = 0;
        var handlesBefore = HandlesAfterCollection();
        using var process = Process.GetCurrentProcess();
        var cpu = process.TotalProcessorTime;
        var clock = new Stopwatch();
        for (var i = 0; i < cycles; i++)
        {
            var request = (fixture?.Request ?? Request(count)) with
            {
                GeneralVolume = new(DuplicationVolume.DefaultGeneralPercent),
                LatencyProfile = (DuplicationLatencyProfile)random.Next(3),
                AutomaticCompensation = random.Next(2) == 1
            };
            request = request with { Destinations = request.Destinations.Select(row => row with
            {
                DelayMs = random.Next(151),
                Volume = new(DuplicationVolume.SafeDestinationPercent)
            }).ToArray() };
            try
            {
                clock.Restart();
                var result = await engine.StartAsync(request).WaitAsync(Timeout);
                starts.Add(clock.Elapsed.TotalMilliseconds);
                if (!result.Started)
                    recoveryFailures++;
                Assert.True(result.Started);
                await Eventually(() => engine.Snapshot.Destinations.All(row => row.State == DuplicationState.Running));
                for (var update = 0; update < 20; update++)
                {
                    request.GeneralVolume.SetPercent(random.Next(101));
                    foreach (var row in request.Destinations)
                        row.Volume.SetPercent(random.Next(DuplicationVolume.SafeDestinationPercent + 1));
                }

                if (random.Next(4) == 0)
                {
                    injected++;
                    var fault = failures[random.Next(failures.Length)];
                    backend.Renders[$"output-{random.Next(1, count + 1)}"].Failure = fault;
                    await Eventually(() => engine.Snapshot.Destinations.Any(row => row.Error == fault));
                    if (count > 1)
                        Assert.Equal(DuplicationState.Partial, engine.Snapshot.State);
                }

                Assert.All(engine.Snapshot.Destinations, row => Assert.InRange(row.Metrics.BufferedFrames, 0, row.Metrics.CapacityFrames));
                Assert.All(backend.Renders.Values, render => Assert.InRange(render.LastSample, 0f, 0.100001f));
            }
            finally
            {
                clock.Restart();
                await Task.WhenAll(engine.StopAsync(), engine.StopAsync()).WaitAsync(Timeout);
                stops.Add(clock.Elapsed.TotalMilliseconds);
            }

            if (fixture is null)
                AssertReleased(backend, count);
            else
                fixture.AssertReleased(count);
            Assert.All(engine.Snapshot.Destinations, row => Assert.Equal(0, row.Metrics.BufferedFrames));
        }
        Assert.Equal(cycles, backend.Leases);
        Assert.Equal(application ? 0 : cycles, backend.Captures);
        Assert.True(injected > 0);
        Assert.Equal(0, recoveryFailures);
        process.Refresh();
        output.WriteLine($"100 cycles, {injected} injected render faults, {recoveryFailures} failed restarts. " +
            $"Start mean/max {starts.Average():F2}/{starts.Max():F2} ms, stop mean/max {stops.Average():F2}/{stops.Max():F2} ms. " +
            $"Testhost CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F2} ms, " +
            $"resident/private {process.WorkingSet64 / 1048576d:F2}/{process.PrivateMemorySize64 / 1048576d:F2} MiB, " +
            $"threads/handles {process.Threads.Count}/{process.HandleCount}. " +
            $"Handles after collection before/after {handlesBefore}/{HandlesAfterCollection()}.");
    }

    private sealed class WatchdogTime : TimeProvider
    {
        private long ticks;
        private WatchdogTimer? timer;
        public override long TimestampFrequency => TimeSpan.TicksPerSecond;
        public override long GetTimestamp() => Volatile.Read(ref ticks);

        public override ITimer CreateTimer(TimerCallback callback, object? state, TimeSpan dueTime, TimeSpan period)
        {
            timer = new(callback, state);
            return timer;
        }

        public void Advance(TimeSpan interval)
        {
            Interlocked.Add(ref ticks, interval.Ticks);
            timer?.Tick();
        }

        private sealed class WatchdogTimer(TimerCallback callback, object? state) : ITimer
        {
            private int disposed;
            public void Tick()
            {
                if (Volatile.Read(ref disposed) == 0)
                    callback(state);
            }

            public bool Change(TimeSpan dueTime, TimeSpan period) => throw new NotSupportedException();
            public void Dispose() => Volatile.Write(ref disposed, 1);
            public ValueTask DisposeAsync()
            {
                Dispose();
                return ValueTask.CompletedTask;
            }
        }
    }
}