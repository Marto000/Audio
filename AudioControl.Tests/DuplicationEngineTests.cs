using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Threading;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed partial class DuplicationEngineTests(ITestOutputHelper output)
{
    private const string SourceId = "source";
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);
    private static readonly DuplicationFormat MonoFloat = new(48000, 1, 32, 32, PcmEncoding.Float);

    [Fact]
    public Task PolicyCoversDuplicationLevelsAndResets() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var policy = new VolumePolicy(false, 33);
        var vm = new DuplicationViewModel(new DuplicationEngine(false), key => key, dispatcher, volumePolicy: () => policy);
        try
        {
            var source = new AudioDevice(SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
            vm.SetEndpoints(new([source, source with { Id = "output-1" }]));
            vm.SourceId = source.Id;
            vm.CandidateId = "output-1";
            vm.Add.Execute(null);
            var row = Assert.Single(vm.Destinations);
            row.VolumePercent = 65;
            Assert.Equal(33, row.VolumePercent);
            vm.ResetLevels.Execute(null);
            Assert.Equal(33, vm.GeneralVolumePercent);
            Assert.Equal(10, row.VolumePercent);
            policy = new(true, 33);
            vm.RefreshVolumePolicy();
            vm.GeneralVolumePercent = 19;
            row.VolumePercent = 23;
            Assert.False(vm.ResetLevels.CanExecute(null));
            Assert.Equal(33, vm.GeneralVolumePercent);
            Assert.Equal(10, row.VolumePercent);
        }
        finally { await vm.CloseAsync(); }
    });

    [Fact]
    public async Task DisabledEngineNeverStarts()
    {
        var engine = new DuplicationEngine(false);
        Assert.False(engine.IsEnabled);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        Assert.Equal(DuplicationError.Disabled, (await engine.StartAsync(Request(2))).Error);
        await engine.StopAsync();
    }

    [Theory]
    [InlineData(DuplicationError.SameEndpoint, "SOURCE", "target")]
    [InlineData(DuplicationError.DuplicateDestination, "target", "TARGET")]
    [InlineData(DuplicationError.InvalidEndpoints, "target", " ")]
    [InlineData(DuplicationError.InvalidEndpoints, "target", "source\0alias")]
    public async Task RejectsInvalidCombinationsBeforeOpeningAnyDevices(DuplicationError error, string first, string second)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(error, (await engine.StartAsync(Request(SourceId, first, second))).Error);
        Assert.Equal(0, backend.Leases);
        Assert.Equal(0, backend.Captures);
    }

    [Fact]
    public async Task EnforcesMaximumAndRejectsAnEmptySelection()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(4, engine.MaxDestinations);
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(Request("source\0alias", "target"))).Error);
        var invalidProfile = Request(1) with { LatencyProfile = (DuplicationLatencyProfile)99 };
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(invalidProfile)).Error);
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(Request(0))).Error);
        Assert.Equal(DuplicationError.TooManyDestinations, (await engine.StartAsync(Request(5))).Error);
        var restricted = new DuplicationEngine(backend, 2);
        Assert.Equal(DuplicationError.TooManyDestinations, (await restricted.StartAsync(Request(3))).Error);
        var request = Request(2);
        var sharedGeneral = request with { GeneralVolume = request.Destinations[0].Volume };
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(sharedGeneral)).Error);
        var sharedCopies = request with
        {
            Destinations = [request.Destinations[0], request.Destinations[1] with { Volume = request.Destinations[0].Volume }]
        };
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(sharedCopies)).Error);
        Assert.Equal(0, backend.Leases);
    }

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task OneCaptureFeedsEveryEndpointAndClosesEachOwnedStream(int count)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(0, backend.Captures);
        try
        {
            await StartAll(engine, count);
            Assert.Equal(1, backend.Captures);
            Assert.Equal(1, backend.Leases);
            Assert.Equal(count, backend.Renders.Count);
            Assert.Equal(DuplicationError.Busy, (await engine.StartAsync(Request("output-1", SourceId))).Error);
            foreach (var render in backend.Renders.Values)
                Assert.Equal(0.1f, await render.Signal.Task.WaitAsync(Timeout), 6);
            Assert.Equal(count * 9600, engine.Snapshot.Destinations.Sum(item => item.Metrics.CapacityFrames));
        }
        finally
        {
            await engine.StopAsync().WaitAsync(Timeout);
            await engine.StopAsync();
        }
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        AssertReleased(backend, count);
    }

    [Fact]
    public async Task SourcePacketsAreConvertedIndependentlyToEachFormat()
    {
        var backend = new FakeBackend
        {
            RenderFactory = id => new(id == "output-1"
                ? new(44100, 2, 24, 24, PcmEncoding.Integer) : MonoFloat)
        };
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            var first = backend.Renders["output-1"];
            var second = backend.Renders["output-2"];
            Assert.Equal(0.1f, await first.Signal.Task.WaitAsync(Timeout), 6);
            Assert.Equal(0.1f, await first.RightSignal.Task.WaitAsync(Timeout), 6);
            Assert.Equal(0.1f, await second.Signal.Task.WaitAsync(Timeout), 6);
            Assert.Equal(8820, Destination(engine, 1).Metrics.CapacityFrames);
            Assert.Equal(9600, Destination(engine, 2).Metrics.CapacityFrames);
            Assert.Equal(first.Format, Destination(engine, 1).Format);
            Assert.Equal(second.Format, Destination(engine, 2).Format);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 2);
    }

    [Fact]
    public async Task SlowDestinationOverflowsIndependentlyWhileAnotherRenders()
    {
        var backend = new FakeBackend { RenderFactory = id => new(MonoFloat) { Slow = id == "output-1" } };
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            await backend.Renders["output-2"].Signal.Task.WaitAsync(Timeout);
            await Eventually(() => Destination(engine, 1).Metrics.OverflowEvents > 0);
            Assert.Equal(9600, Destination(engine, 1).Metrics.BufferedFrames);
            Assert.True(Destination(engine, 1).Metrics.DroppedFrames > 0);
            Assert.Equal(0, Destination(engine, 2).Metrics.OverflowEvents);
            Assert.Equal(0, Destination(engine, 2).Metrics.DroppedFrames);
            Assert.Equal(0, backend.Renders["output-1"].Rendered);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task BlockingRenderCallCannotHoldTheCaptureOrAnotherRenderWorker()
    {
        using var release = new ManualResetEventSlim();
        var backend = new FakeBackend { RenderFactory = id => new(MonoFloat) { BlockRender = id == "output-1" ? release : null } };
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            var blocked = backend.Renders["output-1"];
            await blocked.RenderEntered.Task.WaitAsync(Timeout);
            var healthy = backend.Renders["output-2"];
            var previousWrites = healthy.Rendered;
            await Eventually(() => healthy.Rendered > previousWrites + 10);
            Assert.Equal(0, blocked.Rendered);
        }
        finally
        {
            release.Set();
            await engine.StopAsync().WaitAsync(Timeout);
        }
        AssertReleased(backend, 2);
    }

    [Theory]
    [InlineData(DuplicationError.DestinationDisconnected)]
    [InlineData(DuplicationError.PlaybackFailed)]
    public async Task RuntimeFailureOnlyReleasesItsDestination(DuplicationError failure)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            var failing = backend.Renders["output-1"];
            var healthy = backend.Renders["output-2"];
            failing.Failure = failure;
            await Eventually(() => Destination(engine, 1).Error == failure);
            Assert.Equal(DuplicationState.Partial, engine.Snapshot.State);
            Assert.Equal(1, failing.Disposed);
            Assert.Equal(0, backend.Capture.Disposed);
            Assert.Equal(failure == DuplicationError.PlaybackFailed ? 1 : 0, Destination(engine, 1).Metrics.PlaybackErrors);
            var writes = healthy.Rendered;
            await Eventually(() => healthy.Rendered > writes);
            failing.Failure = DuplicationError.None;
            Assert.Equal(DuplicationState.Error, Destination(engine, 1).State);
            Assert.Equal(2, backend.Renders.Count);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task FailedPreparationOfOneEndpointDoesNotStopACompatibleCopy()
    {
        var backend = new FakeBackend
        {
            RenderFactory = id => new(id == "output-1" ? MonoFloat with { SampleRate = 96000 } : MonoFloat)
        };
        var engine = new DuplicationEngine(backend);
        try
        {
            Assert.True((await engine.StartAsync(Request(2)).WaitAsync(Timeout)).Started);
            await Eventually(() => Destination(engine, 1).State == DuplicationState.Error);
            Assert.Equal(DuplicationError.UnsupportedFormat, Destination(engine, 1).Error);
            Assert.False(backend.Renders["output-1"].Started);
            Assert.Equal(1, backend.Renders["output-1"].Disposed);
            Assert.Equal(DuplicationState.Running, Destination(engine, 2).State);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task WhenNoDestinationCanStartTheSourceIsReleasedAndStartReportsFailure()
    {
        var backend = new FakeBackend { RenderFactory = _ => new(MonoFloat with { SampleRate = 96000 }) };
        var engine = new DuplicationEngine(backend);
        var result = await engine.StartAsync(Request(2)).WaitAsync(Timeout);
        Assert.False(result.Started);
        Assert.Equal(DuplicationError.NoActiveDestinations, result.Error);
        Assert.All(engine.Snapshot.Destinations, item => Assert.Equal(DuplicationError.UnsupportedFormat, item.Error));
        AssertReleased(backend, 2);
    }

    [Fact]
    public async Task ADisconnectedOnlyDestinationRetainsThe3ASafetyBehavior()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 1);
            backend.Renders["output-1"].Failure = DuplicationError.DestinationDisconnected;
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.DestinationDisconnected, engine.Snapshot.Error);
            AssertReleased(backend, 1);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task AllDestinationFailuresStopCaptureAndPreserveIndividualErrors()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            backend.Renders["output-1"].Failure = DuplicationError.DestinationDisconnected;
            backend.Renders["output-2"].Failure = DuplicationError.PlaybackFailed;
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(DuplicationError.NoActiveDestinations, engine.Snapshot.Error);
            Assert.Equal(DuplicationError.DestinationDisconnected, Destination(engine, 1).Error);
            Assert.Equal(DuplicationError.PlaybackFailed, Destination(engine, 2).Error);
            AssertReleased(backend, 2);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Theory]
    [InlineData(DuplicationError.SourceDisconnected)]
    [InlineData(DuplicationError.CaptureFailed)]
    public async Task LosingTheSourceReleasesEveryDestination(DuplicationError failure)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 3);
            backend.Capture.Failure = failure;
            await Eventually(() => engine.Snapshot.State == DuplicationState.Error);
            Assert.Equal(failure, engine.Snapshot.Error);
            Assert.Equal(failure == DuplicationError.CaptureFailed ? 1 : 0, engine.Snapshot.CaptureErrors);
            Assert.All(engine.Snapshot.Destinations, item => Assert.Equal(DuplicationState.Stopped, item.State));
            AssertReleased(backend, 3);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Theory]
    [InlineData(DuplicationError.SourceDisconnected)]
    [InlineData(DuplicationError.UnsupportedEndpoint)]
    public async Task SourceValidationFailuresDoNotOpenAnyDestination(DuplicationError failure)
    {
        var backend = new FakeBackend { CaptureOpenError = failure };
        var engine = new DuplicationEngine(backend);
        Assert.Equal(failure, (await engine.StartAsync(Request(2)).WaitAsync(Timeout)).Error);
        Assert.Equal(0, backend.ActiveLeases);
        Assert.Empty(backend.Renders);
    }

    [Fact]
    public async Task CancellingDuringSourceStartPreventsDestinationOpens()
    {
        using var resumeSource = new ManualResetEventSlim();
        var backend = new FakeBackend { CaptureStartGate = resumeSource };
        var engine = new DuplicationEngine(backend);
        var result = engine.StartAsync(Request(2));
        await backend.CaptureEntered.Task.WaitAsync(Timeout);
        var stopping = engine.StopAsync();
        resumeSource.Set();
        await stopping.WaitAsync(Timeout);
        Assert.Equal(DuplicationError.Cancelled, (await result).Error);
        Assert.Empty(backend.Renders);
        Assert.Equal(1, backend.Capture.Disposed);
        Assert.Equal(0, backend.ActiveLeases);
    }

    [Fact]
    public async Task CancellingBeforeCallingStartLeavesAllDevicesUntouched()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(DuplicationError.Cancelled, (await engine.StartAsync(Request(2), new CancellationToken(true))).Error);
        Assert.Equal(0, backend.Leases);
    }

    [Fact]
    public async Task IndividualStopReleasesOnlyOneEndpointAndLastStopClosesCapture()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            await engine.StopDestinationAsync("OUTPUT-1").WaitAsync(Timeout);
            await engine.StopDestinationAsync("output-1");
            Assert.Equal(DuplicationState.Stopped, Destination(engine, 1).State);
            Assert.Equal(1, backend.Renders["output-1"].Disposed);
            Assert.Equal(DuplicationState.Running, Destination(engine, 2).State);
            Assert.Equal(0, backend.Capture.Disposed);
            await engine.StopDestinationAsync("output-2").WaitAsync(Timeout);
            await Eventually(() => engine.Snapshot.State == DuplicationState.Stopped);
            AssertReleased(backend, 2);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task TemporaryAbsenceOfPacketsProducesSilenceAndCanResume()
    {
        var backend = new FakeBackend { InitialSignal = false };
        var engine = new DuplicationEngine(backend);
        try
        {
            await StartAll(engine, 2);
            foreach (var render in backend.Renders.Values)
                await render.Silence.Task.WaitAsync(Timeout);
            backend.Capture.SupplySignal = true;
            foreach (var render in backend.Renders.Values)
                Assert.Equal(0.1f, await render.Signal.Task.WaitAsync(Timeout), 6);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task FourOutputsAdjustInPlaceAndKeepGeneralAndIndividualMuteIndependent()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        var request = Request(4);
        var destination = request.Destinations.Select(item => item.Volume).ToArray();
        request.GeneralVolume.SetPercent(60);
        destination[1].SetPercent(50);
        destination[2].SetPercent(100);
        destination[3].SetPercent(0);
        try
        {
            await StartAll(engine, request);
            var renders = Enumerable.Range(1, 4).Select(i => backend.Renders[$"output-{i}"]).ToArray();
            await WaitForGains(renders, 0.06f, 0.3f, 0.6f, 0f);

            destination[1].SetPercent(75);
            await WaitForGains(renders, 0.06f, 0.45f, 0.6f, 0f);
            destination[1].ToggleMute();
            await WaitForGains(renders, 0.06f, 0f, 0.6f, 0f);

            request.GeneralVolume.ToggleMute();
            destination[0].SetPercent(70);
            await WaitForGains(renders, 0f, 0f, 0f, 0f);
            Assert.Equal(new DuplicationLevel(75, true), destination[1].Level);
            Assert.Equal(new DuplicationLevel(70, false), destination[0].Level);

            request.GeneralVolume.ToggleMute();
            await WaitForGains(renders, 0.42f, 0f, 0.6f, 0f);
            destination[1].ToggleMute();
            await WaitForGains(renders, 0.42f, 0.45f, 0.6f, 0f);
            Assert.Equal(1, backend.Captures);
            Assert.All(renders, render => Assert.Equal(0, render.Disposed));
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Fact]
    public async Task ControlsRemainSafeThroughPreparationDisconnectAndStopping()
    {
        using var resumeSource = new ManualResetEventSlim();
        using var resumeRender = new ManualResetEventSlim(true);
        var backend = new FakeBackend
        {
            CaptureStartGate = resumeSource,
            RenderFactory = id => new(MonoFloat) { BlockRender = id == "output-2" ? resumeRender : null }
        };
        var engine = new DuplicationEngine(backend);
        var request = Request(2);
        var start = engine.StartAsync(request);
        try
        {
            await backend.CaptureEntered.Task.WaitAsync(Timeout);
            request.GeneralVolume.SetPercent(50);
            request.Destinations[0].Volume.SetPercent(50);
            Assert.Equal(DuplicationState.Preparing, engine.Snapshot.State);
            resumeSource.Set();
            Assert.True((await start.WaitAsync(Timeout)).Started);
            await Eventually(() => engine.Snapshot.Destinations.All(item => item.State == DuplicationState.Running));
            var first = backend.Renders["output-1"];
            var second = backend.Renders["output-2"];
            await WaitForGains([first, second], 0.25f, 0.05f);

            first.Failure = DuplicationError.DestinationDisconnected;
            await Eventually(() => Destination(engine, 1).State == DuplicationState.Error);
            request.Destinations[0].Volume.SetPercent(100);
            request.Destinations[1].Volume.SetPercent(70);
            await WaitForGains([second], 0.35f);
            Assert.Equal(1, first.Disposed);
            Assert.Equal(DuplicationState.Running, Destination(engine, 2).State);

            resumeRender.Reset();
            await second.RenderBlocked.Task.WaitAsync(Timeout);
            var stopping = engine.StopAsync();
            Assert.Equal(DuplicationState.Stopping, engine.Snapshot.State);
            request.GeneralVolume.ToggleMute();
            request.Destinations[1].Volume.SetPercent(20);
            resumeRender.Set();
            await stopping.WaitAsync(Timeout);
            Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        }
        finally
        {
            resumeSource.Set();
            resumeRender.Set();
            await engine.StopAsync().WaitAsync(Timeout);
        }
        AssertReleased(backend, 2);
    }

    [Fact]
    public Task SlidersAndSafeResetWorkBeforeStartAndPreserveBothMuteSettings() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var engine = new DuplicationEngine(false);
            var vm = new DuplicationViewModel(engine, key => key switch
            {
                "DuplicationPercent" => "{0:0.##}%",
                "DuplicationEffectiveVolume" => "{0}",
                _ => key
            }, dispatcher);
            var view = new DuplicationView { DataContext = vm };
            var source = new AudioDevice(SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
            vm.SetEndpoints(new([source, source with { Id = "output-1" }, source with { Id = "output-2" }]));
            vm.SourceId = source.Id;
            vm.CandidateId = "output-1";
            vm.Add.Execute(null);
            vm.CandidateId = "output-2";
            vm.Add.Execute(null);
            var row = vm.Destinations[0];
            var rows = Assert.IsType<ItemsControl>(view.FindName("DestinationRows"));
            var card = Assert.IsType<System.Windows.Controls.Border>(rows.ItemTemplate.LoadContent());
            card.DataContext = row;
            var general = Assert.IsType<Slider>(view.FindName("GeneralVolume"));
            var local = Assert.IsType<Slider>(card.FindName("CopyVolume"));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(100d, general.Value);
            Assert.Equal(10d, local.Value);

            general.SetCurrentValue(Slider.ValueProperty, 50d);
            local.SetCurrentValue(Slider.ValueProperty, 80d);
            Assert.Equal("40%", row.EffectiveVolumeText);
            row.ToggleMute.Execute(null);
            vm.ToggleGeneralMute.Execute(null);
            vm.Destinations[1].VolumePercent = 75;
            vm.ResetLevels.Execute(null);

            Assert.Equal(100d, general.Value);
            Assert.Equal(10d, local.Value);
            Assert.Equal(10d, vm.Destinations[1].VolumePercent);
            Assert.Equal("DuplicationUnmuteGeneral", vm.GeneralMuteLabel);
            Assert.Equal("DuplicationUnmuteCopy", row.MuteLabel);
            Assert.Equal("0%", row.EffectiveVolumeText);
            Assert.Equal("0%", vm.Destinations[1].EffectiveVolumeText);
            vm.ToggleGeneralMute.Execute(null);
            Assert.Equal("0%", row.EffectiveVolumeText);
            Assert.Equal("10%", vm.Destinations[1].EffectiveVolumeText);
            row.ToggleMute.Execute(null);
            Assert.Equal("10%", row.EffectiveVolumeText);
            Assert.False(vm.Start.CanExecute(null));
            Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
            await vm.CloseAsync();
        });

    [Fact]
    public async Task FrequentGainAndMuteChangesKeepFourBuffersBounded()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        var request = Request(4);
        var soak = Environment.GetEnvironmentVariable("AUDIOCONTROL_STRESS_DUPLICATION_TEST") == "1";
        var duration = TimeSpan.FromSeconds(soak ? 120 : 0.5);
        var changes = 0;
        var peakBuffered = 0;
        using var process = Process.GetCurrentProcess();
        using var interval = new PeriodicTimer(TimeSpan.FromMilliseconds(20));
        try
        {
            await StartAll(engine, request);
            process.Refresh();
            var cpuStart = process.TotalProcessorTime;
            var beforeHandles = process.HandleCount;
            var beforePrivate = process.PrivateMemorySize64;
            var clock = Stopwatch.StartNew();
            while (clock.Elapsed < duration)
            {
                await interval.WaitForNextTickAsync();
                request.GeneralVolume.SetPercent(100 - changes % 71);
                if (changes % 5 == 0)
                    request.GeneralVolume.ToggleMute();
                for (var i = 0; i < request.Destinations.Count; i++)
                {
                    var volume = request.Destinations[i].Volume;
                    volume.SetPercent((changes + i * 19) % 101);
                    if ((changes + i) % 7 == 0)
                        volume.ToggleMute();
                }
                changes++;

                var snapshot = engine.Snapshot;
                Assert.Equal(DuplicationState.Running, snapshot.State);
                Assert.All(snapshot.Destinations, item => Assert.InRange(item.Metrics.BufferedFrames, 0, 9600));
                peakBuffered = Math.Max(peakBuffered, snapshot.Destinations.Sum(item => item.Metrics.BufferedFrames));
            }

            process.Refresh();
            var metrics = engine.Snapshot.Destinations;
            output.WriteLine($"Stress {clock.Elapsed.TotalSeconds:F2}s, {changes} updates, " +
                $"peak buffered {peakBuffered}, dropped {metrics.Sum(item => item.Metrics.DroppedFrames)}, " +
                $"overflows {metrics.Sum(item => item.Metrics.OverflowEvents)}, " +
                $"CPU {(process.TotalProcessorTime - cpuStart).TotalMilliseconds:F2}ms, " +
                $"private memory {beforePrivate / 1048576d:F2}->{process.PrivateMemorySize64 / 1048576d:F2} MiB, " +
                $"handles {beforeHandles}->{process.HandleCount}");

            request.GeneralVolume.SetPercent(50);
            if (request.GeneralVolume.Level.IsMuted)
                request.GeneralVolume.ToggleMute();
            foreach (var target in request.Destinations)
            {
                target.Volume.SetPercent(20);
                if (target.Volume.Level.IsMuted)
                    target.Volume.ToggleMute();
            }
            await WaitForGains(Enumerable.Range(1, 4).Select(i => backend.Renders[$"output-{i}"]).ToArray(),
                0.1f, 0.1f, 0.1f, 0.1f);
            Assert.Equal(1, backend.Captures);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Fact]
    public Task DispatcherSelectsAndRemovesTargetsAndClosesAllActiveStreams() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        var vm = new DuplicationViewModel(engine, key => key, dispatcher);
        var view = new DuplicationView { DataContext = vm };
        var source = Assert.IsType<ComboBox>(view.FindName("Source"));
        var destination = Assert.IsType<ComboBox>(view.FindName("Destination"));
        var input = new AudioDevice(SourceId, "A speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
        var first = input with { Id = "output-1", Name = "B headset" };
        var second = input with { Id = "output-2", Name = "C speakers" };
        vm.SetEndpoints(new([input, first, second, input with { Id = "mic", Direction = AudioDirection.Input }]));
        await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
        Assert.Equal(3, source.Items.Count);
        source.SelectedIndex = 0;
        destination.SelectedIndex = 0;
        Assert.False(vm.Add.CanExecute(null));
        Assert.Equal("DuplicationFailureSameEndpoint", vm.SelectionHint);
        destination.SelectedIndex = 1;
        Assert.True(vm.Add.CanExecute(null));
        vm.Add.Execute(null);
        destination.SelectedIndex = 1;
        Assert.False(vm.Add.CanExecute(null));
        destination.SelectedIndex = 2;
        vm.Add.Execute(null);
        Assert.Equal(2, vm.Destinations.Count);
        vm.Destinations[1].Remove.Execute(null);
        Assert.Single(vm.Destinations);
        destination.SelectedIndex = 2;
        vm.Add.Execute(null);
        vm.SetEndpoints(new([input with { Name = "A renamed" }, first, second]));
        Assert.Equal(SourceId, source.SelectedValue);
        vm.SetRoutingBusy(true);
        vm.Start.Execute(null);
        Assert.False(vm.Start.CanExecute(null));
        vm.SetRoutingBusy(false);
        Assert.True(vm.Start.CanExecute(null));
        Assert.Equal(0, backend.Captures);
        try
        {
            vm.Start.Execute(null);
            await Eventually(() => engine.Snapshot.Destinations.Count(item => item.State == DuplicationState.Running) == 2);
            await Eventually(() => vm.Destinations.All(row => row.Stop.CanExecute(null)));
            Assert.False(vm.Start.CanExecute(null));
            Assert.False(vm.Destinations[0].Remove.CanExecute(null));
            var activeRenders = new[] { backend.Renders["output-1"], backend.Renders["output-2"] };
            vm.Destinations[0].VolumePercent = 80;
            vm.GeneralVolumePercent = 50;
            await WaitForGains(activeRenders, 0.4f, 0.05f);
            vm.ResetLevels.Execute(null);
            await WaitForGains(activeRenders, 0.1f, 0.1f);
            vm.Destinations[0].Stop.Execute(null);
            await Eventually(() => Destination(engine, 1).State == DuplicationState.Stopped);
            Assert.Equal(DuplicationState.Running, Destination(engine, 2).State);
        }
        finally { await vm.CloseAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 2);
    });

    [Fact]
    public Task OrdinaryScreenCannotStartWithAvailableOutputs() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var engine = new DuplicationEngine(false);
        var vm = new DuplicationViewModel(engine, key => key, dispatcher);
        var source = new AudioDevice(SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
        vm.SetEndpoints(new([source, source with { Id = "output-1" }]));
        vm.SourceId = source.Id;
        vm.CandidateId = "output-1";
        Assert.True(vm.CanSelect);
        Assert.True(vm.Add.CanExecute(null));
        vm.Add.Execute(null);
        Assert.Single(vm.Destinations);
        Assert.False(vm.Start.CanExecute(null));
        vm.Start.Execute(null);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        await vm.CloseAsync();
    });

    [Fact]
    public async Task WorksWithFourClocksAndReacquiresAfterCaptureDiscontinuity()
    {
        var backend = new FakeBackend
        {
            CaptureClockPpm = 80,
            RenderFactory = id => new(MonoFloat)
            {
                SimulatedClockPpm = id switch { "output-1" => -500, "output-2" => 0, "output-3" => 250, _ => 900 }
            }
        };
        var engine = new DuplicationEngine(backend);
        var request = Request(4);
        var destinations = request.Destinations.ToArray();
        destinations[3] = destinations[3] with { DelayMs = 150 };
        try
        {
            await StartAll(engine, request with { Destinations = destinations, LatencyProfile = DuplicationLatencyProfile.Stable });
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(8));
            while (engine.Snapshot.Destinations.Any(item => item.Synchronization.RelativeDriftPpm is null))
                await Task.Delay(20, timeout.Token);
            var view = engine.Snapshot;
            Assert.Equal(DuplicationClockState.Reliable, view.SourceClock.State);
            Assert.Equal(215, view.Destinations[3].Synchronization.TargetBufferMs);
            Assert.Equal(16800, view.Destinations[3].Metrics.CapacityFrames);
            Assert.InRange(view.Destinations[0].Synchronization.RelativeDriftPpm!.Value, -600, -560);
            Assert.InRange(view.Destinations[3].Synchronization.RelativeDriftPpm!.Value, 800, 840);

            Volatile.Write(ref backend.Capture.DiscontinueNextPacket, 1);
            await Eventually(() => engine.Snapshot.Destinations.All(item => item.Synchronization.Discontinuities == 1));
            Assert.All(engine.Snapshot.Destinations, item => Assert.Null(item.Synchronization.RelativeDriftPpm));
            Assert.Equal(DuplicationState.Running, engine.Snapshot.State);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, 4);
    }

    [Fact]
    public Task SynchronizationOptionsAreFixedDuringPlaybackAndResetTogether() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var backend = new FakeBackend();
            var engine = new DuplicationEngine(backend);
            var vm = new DuplicationViewModel(engine, key => key, dispatcher);
            var view = new DuplicationView { DataContext = vm };
            var source = new AudioDevice(SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
            vm.SetEndpoints(new([source, source with { Id = "output-1" }]));
            vm.SourceId = source.Id;
            vm.CandidateId = "output-1";
            vm.Add.Execute(null);
            var profiles = Assert.IsType<ComboBox>(view.FindName("LatencyProfile"));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(DuplicationLatencyProfile.Balanced, profiles.SelectedValue);
            profiles.SelectedIndex = 0;
            vm.AutomaticCompensation = false;
            vm.Destinations[0].DelayMs = 150;
            try
            {
                vm.Start.Execute(null);
                await Eventually(() => engine.Snapshot.Destinations is [{ Synchronization.Primed: true }]);
                Assert.False(vm.ResetSynchronization.CanExecute(null));
                vm.Destinations[0].DelayMs = 0;
                Assert.Equal(150, vm.Destinations[0].DelayMs);
                Assert.Equal(175, Destination(engine, 1).Synchronization.TargetBufferMs);
                Assert.Equal(DuplicationCompensationState.Disabled, Destination(engine, 1).Synchronization.State);
                Assert.Equal(0, Destination(engine, 1).Synchronization.CorrectionPpm);
                vm.Stop.Execute(null);
                await Eventually(() => vm.ResetSynchronization.CanExecute(null));
                vm.ResetSynchronization.Execute(null);
                Assert.Equal(DuplicationLatencyProfile.Balanced, vm.LatencyProfile);
                Assert.True(vm.AutomaticCompensation);
                Assert.Equal(0, vm.Destinations[0].DelayMs);
            }
            finally { await vm.CloseAsync().WaitAsync(Timeout); }
            AssertReleased(backend, 1);
        });

    [Theory]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task RepeatedCyclesAndOptionalSyntheticMeasurement(int count)
    {
        var backend = new FakeBackend { CaptureClockPpm = 0, RenderFactory = _ => new(MonoFloat) { SimulatedClockPpm = 0 } };
        var engine = new DuplicationEngine(backend);
        var measure = Environment.GetEnvironmentVariable("AUDIOCONTROL_MEASURE_DUPLICATION_TEST") == "1";
        var handlesBefore = measure ? HandlesAfterCollection() : 0;
        var activationTimes = new List<double>();
        var stopTimes = new List<double>();
        for (var i = 0; i < 20; i++)
        {
            var clock = Stopwatch.StartNew();
            try
            {
                Assert.True((await engine.StartAsync(Request(count)).WaitAsync(Timeout)).Started);
                activationTimes.Add(clock.Elapsed.TotalMilliseconds);
                await Eventually(() => engine.Snapshot.Destinations.Count(item => item.State == DuplicationState.Running) == count);
            }
            finally
            {
                clock.Restart();
                await engine.StopAsync().WaitAsync(Timeout);
                stopTimes.Add(clock.Elapsed.TotalMilliseconds);
            }
            AssertReleased(backend, count);
        }
        Assert.Equal(20, backend.Captures);
        Assert.Equal(20, backend.Leases);

        if (!measure)
            return;
        var handlesAfterCycles = HandlesAfterCollection();
        try
        {
            await StartAll(engine, count);
            await Task.Delay(TimeSpan.FromSeconds(12));
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            double resident = 0;
            double privateMemory = 0;
            var threads = new List<int>();
            var handles = new List<int>();
            var buffered = new List<int>();
            for (var i = 0; i <= 10; i++)
            {
                process.Refresh();
                resident += process.WorkingSet64;
                privateMemory += process.PrivateMemorySize64;
                threads.Add(process.Threads.Count);
                handles.Add(process.HandleCount);
                var targets = engine.Snapshot.Destinations;
                Assert.Equal(count * 9600, targets.Sum(item => item.Metrics.CapacityFrames));
                buffered.Add(targets.Sum(item => item.Metrics.BufferedFrames));
                Assert.All(targets, item => Assert.InRange(item.Metrics.BufferedFrames, 0, item.Metrics.CapacityFrames));
                if (i != 10)
                    await Task.Delay(1000);
            }
            var metrics = engine.Snapshot.Destinations;
            output.WriteLine($"Synthetic testhost, {count} destinations, resident {resident / (11 * 1048576):F2} MiB, " +
                $"private {privateMemory / (11 * 1048576):F2} MiB, CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F2} ms, " +
                $"threads {threads.Min()}–{threads.Max()}, handles {handles.Min()}–{handles.Max()}, " +
                $"buffered {buffered.Min()}–{buffered.Max()} (mean {buffered.Average():F0}), capacity {metrics.Sum(item => item.Metrics.CapacityFrames)}, " +
                $"overflows {metrics.Sum(item => item.Metrics.OverflowEvents)}, dropped {metrics.Sum(item => item.Metrics.DroppedFrames)}, " +
                $"silence {metrics.Sum(item => item.Metrics.MissingFrames)}, " +
                $"estimated drift [{string.Join(", ", metrics.Select(item => item.Synchronization.RelativeDriftPpm?.ToString("F1")))}], " +
                $"applied correction [{string.Join(", ", metrics.Select(item => item.Synchronization.CorrectionPpm.ToString("F1")))}]");
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        AssertReleased(backend, count);
        output.WriteLine($"Activation {activationTimes.Average():F2} ms, stop {stopTimes.Average():F2} ms.");
        output.WriteLine($"Handles after managed collection: before cycles {handlesBefore}, after 20 cycles {handlesAfterCycles}, " +
            $"after measurement and shutdown {HandlesAfterCollection()}");
    }

    private static int HandlesAfterCollection()
    {
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        using var process = Process.GetCurrentProcess();
        return process.HandleCount;
    }

    private static DuplicationRequest Request(int count) =>
        Request(SourceId, Enumerable.Range(1, count).Select(i => $"output-{i}").ToArray());

    private static DuplicationRequest Request(string source, params string[] ids) => new(source,
        ids.Select(id => new DuplicationDestination(id, new(DuplicationVolume.SafeDestinationPercent))).ToArray(),
        new(DuplicationVolume.DefaultGeneralPercent));

    private static DuplicationDestinationSnapshot Destination(DuplicationEngine engine, int n) =>
        engine.Snapshot.Destinations.Single(item => item.EndpointId == $"output-{n}");

    private static Task StartAll(DuplicationEngine engine, int count) => StartAll(engine, Request(count));

    private static async Task StartAll(DuplicationEngine engine, DuplicationRequest request)
    {
        Assert.True((await engine.StartAsync(request).WaitAsync(Timeout)).Started);
        await Eventually(() => engine.Snapshot.Destinations.Count(item => item.State == DuplicationState.Running) == request.Destinations.Count);
    }

    private static async Task WaitForGains(FakeRender[] renders, params float[] expected)
    {
        for (var i = 0; i < renders.Length; i++)
        {
            var render = renders[i];
            var gain = expected[i];
            var written = render.Rendered;
            await Eventually(() => render.Rendered >= written + 4 && Math.Abs(render.LastSample - gain) < 0.00001f);
        }
    }

    private static async Task Eventually(Func<bool> condition)
    {
        using var limit = new CancellationTokenSource(Timeout);
        while (!condition())
            await Task.Delay(5, limit.Token);
    }

    private static void AssertReleased(FakeBackend backend, int count)
    {
        Assert.Equal(0, backend.ActiveLeases);
        Assert.Equal(1, backend.Capture.Disposed);
        Assert.Equal(0, backend.Capture.ThreadViolations);
        Assert.Equal(count, backend.Renders.Count);
        Assert.All(backend.Renders.Values, item =>
        {
            Assert.Equal(1, item.Disposed);
            Assert.Equal(0, item.ThreadViolations);
        });
    }

    private sealed class FakeBackend : IDuplicationBackend
    {
        private int activeLeases;
        public int ActiveLeases => Volatile.Read(ref activeLeases);
        public int Leases { get; private set; }
        public int Captures { get; private set; }
        public FakeCapture Capture { get; private set; } = null!;
        public ConcurrentDictionary<string, FakeRender> Renders { get; } = new();
        public Func<string, FakeRender> RenderFactory { get; init; } = _ => new(MonoFloat);
        public Action? SessionAcquired { get; init; }
        public Func<IDuplicationCapture>? CaptureFactory { get; init; }
        public DuplicationError CaptureOpenError { get; set; }
        public ManualResetEventSlim? CaptureStartGate { get; init; }
        public bool InitialSignal { get; init; } = true;
        public int? CaptureClockPpm { get; init; }
        public TaskCompletionSource CaptureEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);

        public IDisposable AcquireSession()
        {
            if (Interlocked.Increment(ref activeLeases) != 1)
                throw new InvalidOperationException("Unexpected simultaneous capture.");
            Leases++;
            SessionAcquired?.Invoke();
            Renders.Clear();
            return new Lease(this);
        }

        public IDuplicationCapture OpenCapture(string endpointId)
        {
            Captures++;
            if (CaptureOpenError != DuplicationError.None)
                throw new DuplicationFailure(CaptureOpenError);
            if (CaptureFactory is not null)
                return CaptureFactory();
            Capture = new FakeCapture(CaptureEntered, CaptureStartGate) { SupplySignal = InitialSignal, SimulatedClockPpm = CaptureClockPpm };
            return Capture;
        }

        public IDuplicationRender OpenRender(string endpointId)
        {
            var stream = RenderFactory(endpointId);
            if (!Renders.TryAdd(endpointId, stream))
                throw new InvalidOperationException("Duplicate render stream.");
            return stream;
        }

        private sealed class Lease(FakeBackend owner) : IDisposable
        {
            private readonly int thread = Environment.CurrentManagedThreadId;
            public void Dispose()
            {
                if (Environment.CurrentManagedThreadId != thread)
                    throw new InvalidOperationException("Session lease changed worker.");
                Interlocked.Decrement(ref owner.activeLeases);
            }
        }
    }

    private abstract class FakeStream(DuplicationFormat format) : IDuplicationStream
    {
        private readonly int thread = Environment.CurrentManagedThreadId;
        private readonly ulong clockOrigin = DuplicationTime.Now;
        public int? SimulatedClockPpm { get; init; }
        public DuplicationFormat Format { get; } = format;

        public DuplicationClockSample? ReadClock()
        {
            CheckThread();
            if (SimulatedClockPpm is not int ppm)
                return null;
            var now = DuplicationTime.Now;
            var frames = (now - clockOrigin) / (double)DuplicationTime.UnitsPerSecond * Format.SampleRate * (1 + ppm * 1e-6);
            return new((ulong)Math.Round(frames), (ulong)Format.SampleRate, now);
        }
        public int Capacity => Format.SampleRate / 200;
        public int Disposed { get; private set; }
        public int ThreadViolations { get; private set; }
        public bool Started { get; private set; }
        public volatile DuplicationError Failure;

        public virtual void Start()
        {
            CheckThread();
            Started = true;
        }

        public void CheckEndpoint()
        {
            CheckThread();
            if (Failure is DuplicationError.SourceDisconnected or DuplicationError.DestinationDisconnected or
                DuplicationError.AudioServiceUnavailable or DuplicationError.FormatChanged)
                throw new DuplicationFailure(Failure);
        }

        public void Dispose()
        {
            CheckThread();
            Disposed++;
        }

        protected void CheckThread()
        {
            if (Environment.CurrentManagedThreadId != thread)
                ThreadViolations++;
        }
    }

    private sealed class FakeCapture(TaskCompletionSource entered, ManualResetEventSlim? startGate) : FakeStream(MonoFloat), IDuplicationCapture
    {
        private bool emittedPacket;
        public volatile bool SupplySignal;
        public int DiscontinueNextPacket;

        public override void Start()
        {
            entered.TrySetResult();
            if (startGate is not null && !startGate.Wait(Timeout))
                throw new TimeoutException();
            base.Start();
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            CheckThread();
            if (Failure == DuplicationError.CaptureFailed)
                throw new InvalidOperationException();
            silent = discontinuity = false;
            if (!SupplySignal || emittedPacket)
            {
                emittedPacket = false;
                return 0;
            }
            emittedPacket = true;
            discontinuity = Interlocked.Exchange(ref DiscontinueNextPacket, 0) != 0;
            for (var i = 0; i < Capacity; i++)
                BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(i * sizeof(float)), 1f);
            return Capacity;
        }
    }

    private sealed class FakeRender(DuplicationFormat format) : FakeStream(format), IDuplicationRender
    {
        private int rendered;
        private float lastSample;
        public float LastSample => Volatile.Read(ref lastSample);
        public bool Slow { get; init; }
        public ManualResetEventSlim? BlockRender { get; init; }
        public TaskCompletionSource RenderEntered { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource RenderBlocked { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource Silence { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<float> Signal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<float> RightSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public int Rendered => Volatile.Read(ref rendered);
        public int WritableFrames
        {
            get
            {
                CheckThread();
                return Slow ? 0 : Capacity;
            }
        }

        public void Render(byte[] buffer, int frames)
        {
            CheckThread();
            if (Failure == DuplicationError.PlaybackFailed)
                throw new InvalidOperationException();
            if (BlockRender is not null)
            {
                RenderEntered.TrySetResult();
                if (!BlockRender.IsSet)
                    RenderBlocked.TrySetResult();
                if (!BlockRender.Wait(Timeout))
                    throw new TimeoutException();
            }
            var sample = DuplicationPcmBuffer.Decode(buffer, Format);
            var end = (frames - 1) * Format.FrameBytes;
            Volatile.Write(ref lastSample, DuplicationPcmBuffer.Decode(buffer.AsSpan(end), Format));
            Interlocked.Increment(ref rendered);
            if (sample == 0)
                Silence.TrySetResult();
            else
            {
                Signal.TrySetResult(sample);
                if (Format.Channels == 2)
                    RightSignal.TrySetResult(DuplicationPcmBuffer.Decode(buffer.AsSpan(Format.Bits / 8), Format));
            }
        }
    }
}
