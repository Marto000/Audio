using System.Buffers.Binary;
using System.Diagnostics;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class DuplicationEngineTests(ITestOutputHelper output)
{
    private static readonly DuplicationRequest Request = new("render-source", "render-destination");
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    [Fact]
    public async Task DisabledEngineNeverStarts()
    {
        var engine = new DuplicationEngine(false);
        Assert.False(engine.IsEnabled);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        Assert.Equal(DuplicationError.Disabled, (await engine.StartAsync(Request)).Error);
        await engine.StopAsync();
    }

    [Fact]
    public async Task RejectsSameEndpointAndIncompleteSelectionBeforeOpeningDevices()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(DuplicationError.SameEndpoint, (await engine.StartAsync(new("test", "TEST"))).Error);
        Assert.Equal(DuplicationError.InvalidEndpoints, (await engine.StartAsync(new("test", " "))).Error);
        Assert.Equal(0, backend.Opens);
    }

    [Fact]
    public async Task StartsOnlyExplicitlyAndRepeatedStartDoesNotOpenAnotherStream()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        Assert.Equal(0, backend.Opens);
        try
        {
            Assert.True((await engine.StartAsync(Request).WaitAsync(Timeout)).Started);
            Assert.Equal(DuplicationState.Running, engine.Snapshot.State);
            Assert.Equal(DuplicationError.Busy, (await engine.StartAsync(new(Request.DestinationId, Request.SourceId))).Error);
            Assert.Equal(1, backend.Opens);
        }
        finally
        {
            await engine.StopAsync().WaitAsync(Timeout);
            await engine.StopAsync();
        }
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        Assert.Equal(1, backend.Stream.Disposals);
    }

    [Fact]
    public async Task StopCancelsPendingStartAndDisposesTheStream()
    {
        var backend = new FakeBackend();
        backend.Stream.WaitForCancellationOnStart = true;
        var engine = new DuplicationEngine(backend);
        var start = engine.StartAsync(Request);
        await backend.Stream.EnteredStart.Task.WaitAsync(Timeout);
        Assert.Equal(DuplicationState.Preparing, engine.Snapshot.State);
        await engine.StopAsync().WaitAsync(Timeout);
        Assert.Equal(DuplicationError.Cancelled, (await start).Error);
        Assert.Equal(1, backend.Stream.Disposals);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
    }

    [Fact]
    public async Task CancelledRequestDoesNotOpenDevices()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        var result = await engine.StartAsync(Request, new CancellationToken(true));
        Assert.Equal(DuplicationError.Cancelled, result.Error);
        Assert.Equal(0, backend.Opens);
    }

    [Theory]
    [InlineData(DuplicationError.UnsupportedEndpoint)]
    [InlineData(DuplicationError.SourceDisconnected)]
    [InlineData(DuplicationError.DestinationDisconnected)]
    public async Task ReportsDeviceValidationFailures(DuplicationError failure)
    {
        var backend = new FakeBackend { OpenError = failure };
        var engine = new DuplicationEngine(backend);
        Assert.Equal(failure, (await engine.StartAsync(Request).WaitAsync(Timeout)).Error);
        Assert.Equal(DuplicationState.Error, engine.Snapshot.State);
    }

    [Fact]
    public async Task IncompatibleFormatDisposesBeforeStarting()
    {
        var backend = new FakeBackend();
        backend.Stream.SourceFormat = new(96000, 6, 32, 32, PcmEncoding.Float);
        var engine = new DuplicationEngine(backend);
        Assert.Equal(DuplicationError.UnsupportedFormat, (await engine.StartAsync(Request).WaitAsync(Timeout)).Error);
        Assert.Equal(1, backend.Stream.Disposals);
        Assert.False(backend.Stream.EnteredStart.Task.IsCompleted);
    }

    [Theory]
    [InlineData(DuplicationError.CaptureFailed)]
    [InlineData(DuplicationError.PlaybackFailed)]
    [InlineData(DuplicationError.SourceDisconnected)]
    [InlineData(DuplicationError.DestinationDisconnected)]
    public async Task RuntimeFailureStopsOnceAndNeverResumesAutomatically(DuplicationError failure)
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            Assert.True((await engine.StartAsync(Request).WaitAsync(Timeout)).Started);
            backend.Stream.RuntimeError = failure;
            await WaitForState(engine, DuplicationState.Error);
            Assert.Equal(failure, engine.Snapshot.Error);
            Assert.Equal(1, backend.Stream.Disposals);
            Assert.Equal(failure == DuplicationError.CaptureFailed ? 1 : 0, engine.Snapshot.Metrics.CaptureErrors);
            Assert.Equal(failure == DuplicationError.PlaybackFailed ? 1 : 0, engine.Snapshot.Metrics.PlaybackErrors);
            backend.Stream.RuntimeError = DuplicationError.None;
            Assert.Equal(1, backend.Opens);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task PacketsCanResumeAfterTemporarySilenceAndGainIsInternal()
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        try
        {
            Assert.True((await engine.StartAsync(Request).WaitAsync(Timeout)).Started);
            await backend.Stream.RenderedSilence.Task.WaitAsync(Timeout);
            backend.Stream.SupplySignal = true;
            var rendered = await backend.Stream.RenderedSignal.Task.WaitAsync(Timeout);
            Assert.Equal(0.1f, rendered, 6);
            Assert.Equal(DuplicationState.Running, engine.Snapshot.State);
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public Task DispatcherNavigationAndClosingUseOnlyExplicitCommands() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var backend = new FakeBackend();
        var engine = new DuplicationEngine(backend);
        var vm = new DuplicationViewModel(engine, key => key, dispatcher);
        var view = new DuplicationView { DataContext = vm };
        var source = Assert.IsType<System.Windows.Controls.ComboBox>(view.FindName("Source"));
        var destination = Assert.IsType<System.Windows.Controls.ComboBox>(view.FindName("Destination"));
        var sourceDevice = new AudioDevice(Request.SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
        var targetDevice = sourceDevice with { Id = Request.DestinationId, Name = "Headset" };
        vm.SetEndpoints(new([sourceDevice, targetDevice, sourceDevice with { Id = "mic", Direction = AudioDirection.Input }]));
        Assert.Equal(2, vm.Endpoints.Count);
        await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
        Assert.Equal(2, source.Items.Count);
        source.SelectedIndex = 1;
        destination.SelectedIndex = 1;
        Assert.False(vm.Start.CanExecute(null));
        Assert.Equal("DuplicationFailureSameEndpoint", vm.SelectionHint);
        destination.SelectedIndex = 0;
        await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.DataBind);
        Assert.Equal(Request.SourceId, vm.SourceId);
        Assert.Equal(Request.DestinationId, vm.DestinationId);
        vm.SetEndpoints(new([sourceDevice with { Name = "Speakers renamed" }, targetDevice]));
        Assert.Equal(Request.SourceId, source.SelectedValue);
        Assert.Equal(Request.DestinationId, destination.SelectedValue);
        Assert.True(vm.Start.CanExecute(null));
        Assert.Equal(0, backend.Opens);
        Assert.False(vm.Stop.CanExecute(null));
        try
        {
            vm.Start.Execute(null);
            await WaitForState(engine, DuplicationState.Running);
            Assert.False(vm.Start.CanExecute(null));
        }
        finally { await vm.CloseAsync().WaitAsync(Timeout); }
        Assert.Equal(1, backend.Stream.Disposals);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        Assert.Equal(1, backend.Opens);
    });

    [Fact]
    public Task OrdinaryScreenCannotStartWithTwoAvailableOutputs() => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var engine = new DuplicationEngine(false);
        var vm = new DuplicationViewModel(engine, key => key, dispatcher);
        var source = new AudioDevice(Request.SourceId, "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, null, null);
        vm.SetEndpoints(new([source, source with { Id = Request.DestinationId }]));
        vm.SourceId = Request.SourceId;
        vm.DestinationId = Request.DestinationId;
        Assert.False(vm.CanSelect);
        Assert.False(vm.Start.CanExecute(null));
        vm.Start.Execute(null);
        Assert.Equal(DuplicationState.Stopped, engine.Snapshot.State);
        await vm.CloseAsync();
    });

    [Fact]
    public async Task RepeatedCyclesReleaseWorkersAndPermitFreshStarts()
    {
        var backend = new FakeBackend { CreateStreamPerOpen = true };
        var engine = new DuplicationEngine(backend);
        for (var i = 0; i < 40; i++)
        {
            try { Assert.True((await engine.StartAsync(Request).WaitAsync(Timeout)).Started); }
            finally { await engine.StopAsync().WaitAsync(Timeout); }
            Assert.Equal(1, backend.Stream.Disposals);
        }
        Assert.Equal(40, backend.Opens);

        // Optional comparable soak measurements. The backend generates synthetic PCM only.
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_MEASURE_DUPLICATION_TEST") != "1")
            return;
        try
        {
            Assert.True((await engine.StartAsync(Request).WaitAsync(Timeout)).Started);
            backend.Stream.SupplySignal = true;
            await Task.Delay(TimeSpan.FromSeconds(12));
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            double resident = 0;
            double privateMemory = 0;
            var threads = new List<int>();
            var handles = new List<int>();
            for (var i = 0; i <= 10; i++)
            {
                process.Refresh();
                resident += process.WorkingSet64;
                privateMemory += process.PrivateMemorySize64;
                threads.Add(process.Threads.Count);
                handles.Add(process.HandleCount);
                var metrics = engine.Snapshot.Metrics;
                Assert.InRange(metrics.BufferedFrames, 0, metrics.CapacityFrames);
                if (i != 10)
                    await Task.Delay(1000);
            }
            output.WriteLine($"Synthetic testhost, resident {resident / (11 * 1048576):F2} MiB, private {privateMemory / (11 * 1048576):F2} MiB, " +
                $"CPU {(process.TotalProcessorTime - cpu).TotalMilliseconds:F2} ms, threads {threads.Min()}–{threads.Max()}, " +
                $"handles {handles.Min()}–{handles.Max()}");
            var metricsAtExit = engine.Snapshot.Metrics;
            output.WriteLine($"Buffer {metricsAtExit.BufferedFrames}/{metricsAtExit.CapacityFrames}, overflows {metricsAtExit.OverflowEvents}, " +
                $"underflows {metricsAtExit.UnderflowEvents}, dropped {metricsAtExit.DroppedFrames}, missing {metricsAtExit.MissingFrames}");
        }
        finally { await engine.StopAsync().WaitAsync(Timeout); }
        Assert.Equal(1, backend.Stream.Disposals);
    }

    private static async Task WaitForState(DuplicationEngine engine, DuplicationState state)
    {
        using var limit = new CancellationTokenSource(Timeout);
        while (engine.Snapshot.State != state)
            await Task.Delay(5, limit.Token);
    }

    private sealed class FakeBackend : IDuplicationBackend
    {
        public FakeStream Stream { get; private set; } = new();
        public bool CreateStreamPerOpen { get; init; }
        public DuplicationError OpenError { get; init; }
        public int Opens { get; private set; }

        public IDuplicationStream Open(DuplicationRequest request, CancellationToken token)
        {
            Opens++;
            if (OpenError != DuplicationError.None)
                throw new DuplicationFailure(OpenError);
            if (CreateStreamPerOpen)
                Stream = new FakeStream();
            return Stream;
        }
    }

    private sealed class FakeStream : IDuplicationStream
    {
        private bool emittedPacket;
        public volatile DuplicationError RuntimeError;
        public volatile bool SupplySignal;
        public bool WaitForCancellationOnStart { get; set; }
        public TaskCompletionSource EnteredStart { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource RenderedSilence { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public TaskCompletionSource<float> RenderedSignal { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public DuplicationFormat SourceFormat { get; set; } = new(48000, 1, 32, 32, PcmEncoding.Float);
        public DuplicationFormat DestinationFormat => SourceFormat;
        public int CaptureCapacity => 240;
        public int RenderCapacity => 240;
        public int WritableFrames => RenderCapacity;
        public int Disposals { get; private set; }

        public void Start(CancellationToken token)
        {
            EnteredStart.TrySetResult();
            if (WaitForCancellationOnStart)
            {
                if (!token.WaitHandle.WaitOne(Timeout))
                    throw new TimeoutException();
                token.ThrowIfCancellationRequested();
            }
        }

        public void CheckEndpoints()
        {
            if (RuntimeError is DuplicationError.SourceDisconnected or DuplicationError.DestinationDisconnected)
                throw new DuplicationFailure(RuntimeError);
        }

        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            if (RuntimeError == DuplicationError.CaptureFailed)
                throw new InvalidOperationException();
            silent = discontinuity = false;
            if (!SupplySignal || emittedPacket)
            {
                emittedPacket = false;
                return 0;
            }
            emittedPacket = true;
            for (var i = 0; i < CaptureCapacity; i++)
                BinaryPrimitives.WriteSingleLittleEndian(buffer.AsSpan(i * sizeof(float)), 1f);
            return CaptureCapacity;
        }

        public void Render(byte[] buffer, int frames)
        {
            if (RuntimeError == DuplicationError.PlaybackFailed)
                throw new InvalidOperationException();
            var sample = BinaryPrimitives.ReadSingleLittleEndian(buffer);
            if (sample == 0)
                RenderedSilence.TrySetResult();
            else
                RenderedSignal.TrySetResult(sample);
        }

        public void Dispose() => Disposals++;
    }
}
