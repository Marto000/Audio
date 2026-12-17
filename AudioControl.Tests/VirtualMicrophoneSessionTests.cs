using System.Globalization;
using System.Resources;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using DesktopApp = AudioControl.App.App;

namespace AudioControl.Tests;

public sealed class VirtualMicrophoneSessionTests
{
    internal static readonly TimeSpan Timeout = TimeSpan.FromSeconds(8);

    [Fact]
    public async Task StopDuringWriteRevokesCommitAndKeepsLeasesUntilOwnerDisposes()
    {
        using var output = new Output { BlockVoice = true };
        var transport = new Transport(output);
        var engine = MakeEngine(transport, deadline: TimeSpan.FromMilliseconds(500));
        try
        {
            var attempts = await Task.WhenAll(Enumerable.Range(0, 12).Select(_ => Task.Run(engine.StartSimulation)));
            Assert.Single(attempts, started => started);
            await output.Entered.Task.WaitAsync(Timeout);
            engine.Stop();
            engine.Stop();
            await Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.ReleasePending);
            Assert.False(engine.StartSimulation());
            Assert.Equal(0, transport.Released);
            output.Resume.Set();
            await Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Idle);
            Assert.Equal(0, output.Voice);
            Assert.Equal(1, transport.Released);
            Assert.Equal(1, output.Disposed);
            Assert.Equal(output.OwnerThread, output.DisposingThread);
        }
        finally
        {
            output.Resume.Set();
            await engine.CloseAsync().WaitAsync(Timeout);
        }
    }

    [Fact]
    public async Task DeviceLossStopsBothWorkersAndRequiresManualReactivation()
    {
        using var output = new Output();
        using var recovery = new Output();
        var transport = new Transport(output, recovery);
        var local = new LocalCapture();
        var engine = MakeEngine(transport, local);
        try
        {
            Assert.True(engine.StartSimulation());
            await Until(() => output.Voice > 0);
            output.Lost = true;
            await Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Error);
            Assert.Equal(VirtualMicrophoneError.Output, engine.VirtualSnapshot.Error);
            Assert.Equal(1, transport.Opened);
            Assert.Equal(1, output.Disposed);
            Assert.Equal(0, local.Opens);

            Assert.True(engine.Start("fake-local"));
            await Until(() => engine.Snapshot.State == MicrophoneState.Capturing);
            Assert.False(engine.StartSimulation());
            engine.Stop();
            await Until(() => !engine.Snapshot.ResourcesInUse);

            Assert.True(engine.StartSimulation());
            await Until(() => recovery.Voice > 0);
            engine.SetSuspended(true);
            await Until(() => !engine.VirtualSnapshot.Active);
            Assert.False(engine.StartSimulation());
            engine.SetSuspended(false);
            Assert.Equal(2, transport.Opened);
            Assert.Equal(1, recovery.Disposed);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task LockCancelsPreparationAndPreventsAutomaticRestart()
    {
        using var output = new Output();
        using var opening = new ManualResetEventSlim();
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var transport = new Transport(output)
        {
            Opening = token =>
            {
                entered.TrySetResult();
                opening.Wait(token);
            }
        };
        var engine = MakeEngine(transport);
        try
        {
            Assert.True(engine.StartSimulation());
            await entered.Task.WaitAsync(Timeout);
            engine.SetSimulationSessionLocked(true);
            Assert.False(engine.StartSimulation());
            await Until(() => !engine.VirtualSnapshot.Active);
            engine.SetSimulationSessionLocked(false);
            Assert.Equal(0, transport.Opened);
            Assert.Equal(1, transport.Released);
            Assert.Equal(0, output.Voice);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    [Fact]
    public async Task OutputReservationFailurePrecedesCaptureOpen()
    {
        using var output = new Output();
        var transport = new Transport(output) { Busy = true };
        var source = new LocalCapture();
        var engine = new MicrophoneEngine(true, new LocalCapture(), synthetic: source, simulation: transport);
        try
        {
            Assert.True(engine.StartSimulation());
            await Until(() => engine.VirtualSnapshot.State == VirtualMicrophoneState.Error);
            Assert.Equal(VirtualMicrophoneError.Busy, engine.VirtualSnapshot.Error);
            Assert.Equal(0, source.Opens);
            Assert.Equal(0, transport.Opened);
        }
        finally { await engine.CloseAsync().WaitAsync(Timeout); }
    }

    internal static MicrophoneEngine MakeEngine(Transport transport, IMicrophoneBackend? local = null, TimeSpan? deadline = null) =>
        new(true, local ?? new LocalCapture(), deadline, new SyntheticMicrophoneBackend(() => new Lease()), transport);

    internal static async Task Until(Func<bool> ready)
    {
        using var deadline = new CancellationTokenSource(Timeout);
        while (!ready())
            await Task.Delay(5, deadline.Token);
    }

    private sealed class Lease(Action? release = null) : IDisposable
    {
        public void Dispose() => release?.Invoke();
    }

    private sealed class LocalCapture : IMicrophoneBackend
    {
        public int Opens;
        public IDisposable Acquire() => new Lease();
        public IMicrophoneStream Open(string endpointId, CancellationToken cancellation)
        {
            Interlocked.Increment(ref Opens);
            return new Stream();
        }

        private sealed class Stream : IMicrophoneStream
        {
            public MicrophoneFormat Format => new(48000, 1, 16, 16, false);
            public int Capacity => 480;
            public void Start(CancellationToken cancellation) => cancellation.ThrowIfCancellationRequested();
            public void Wait(CancellationToken cancellation) => cancellation.WaitHandle.WaitOne(5);
            public MicrophonePacket Read(byte[] buffer) => default;
            public void Dispose() { }
        }
    }

    internal sealed class Transport(params Output[] outputs) : IVirtualMicrophoneTransport
    {
        public Action<CancellationToken>? Opening { get; init; }
        public bool Busy { get; init; }
        public int Opened;
        public int Released;
        public IDisposable Reserve() => Busy ? throw new DuplicationFailure(DuplicationError.Busy) :
            new Lease(() => Interlocked.Increment(ref Released));
        public IVirtualMicrophoneOutput Open(CancellationToken token)
        {
            Opening?.Invoke(token);
            return outputs[Interlocked.Increment(ref Opened) - 1];
        }
    }

    internal sealed class Output : IVirtualMicrophoneOutput
    {
        public bool BlockVoice;
        public volatile bool Lost;
        public int Voice;
        public int Disposed;
        public int OwnerThread;
        public int DisposingThread;
        public readonly TaskCompletionSource Entered = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public readonly ManualResetEventSlim Resume = new();
        private ulong next;
        public DuplicationFormat Format => new(48000, 1, 32, 32, PcmEncoding.Float);
        public int Capacity => 480;
        public int WritableFrames => DuplicationTime.Now >= next ? Capacity : 0;
        public void Start()
        {
            OwnerThread = Environment.CurrentManagedThreadId;
            next = DuplicationTime.Now;
        }
        public void CheckEndpoint()
        {
            if (Lost)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Output);
        }
        public void Write(byte[] pcm, int frames, bool silent, Func<bool> canCommit)
        {
            next += 100_000;
            if (silent)
                return;
            if (BlockVoice)
            {
                Entered.TrySetResult();
                Resume.Wait(Timeout);
            }
            if (canCommit())
                Interlocked.Increment(ref Voice);
        }
        public void Dispose()
        {
            DisposingThread = Environment.CurrentManagedThreadId;
            Interlocked.Increment(ref Disposed);
        }
    }
}

public sealed class VirtualMicrophoneViewModelTests
{
    [Theory]
    [InlineData(true, false, false)]
    [InlineData(false, true, false)]
    [InlineData(false, false, true)]
    public void ArgumentsOnlyExposeThePrivateSimulation(bool isPublic, bool validation, bool expected)
    {
        Assert.False(DesktopApp.ShowVirtualMicrophoneSimulation([], isPublic, validation));
        Assert.Equal(expected, DesktopApp.ShowVirtualMicrophoneSimulation(["--validate-virtual-microphone"], isPublic, validation));
    }

    [Fact]
    public Task ConsentIsOneShotAndDetailPreferenceCannotStartAudio() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            using var output = new VirtualMicrophoneSessionTests.Output();
            var transport = new VirtualMicrophoneSessionTests.Transport(output);
            var engine = VirtualMicrophoneSessionTests.MakeEngine(transport);
            bool? saved = null;
            var resources = new ResourceManager("AudioControl.App.Resources.Strings", typeof(DesktopApp).Assembly);
            var language = CultureInfo.GetCultureInfo("es");
            var view = new MicrophoneViewModel(engine, key => resources.GetString(key, language) ?? key,
                dispatcher, true, value => { saved = value; return true; });
            try
            {
                Assert.True(view.ShowVirtualMicrophone);
                Assert.True(view.VirtualDetails);
                Assert.Equal("Micrófono virtual", view.VirtualTitle);
                language = CultureInfo.GetCultureInfo("en");
                view.UpdateLanguage();
                Assert.Equal("Virtual microphone", view.VirtualTitle);
                view.VirtualDetails = false;
                Assert.Equal(false, saved);
                view.StartSimulation.Execute(null);
                Assert.Equal(0, transport.Opened);

                view.SetEndpoints(new([new AudioDevice("physical", "Physical", AudioDirection.Input,
                    AudioDeviceState.Active, AudioDeviceRoles.None, null, null)]));
                view.Selected = Assert.Single(view.Endpoints);
                view.SimulationBlocked = () => true;
                view.SimulationConsent = true;
                Assert.False(view.StartSimulation.CanExecute(null));
                view.SimulationBlocked = () => false;
                view.SimulationConsent = true;
                Assert.True(view.StartSimulation.CanExecute(null));
                view.StartSimulation.Execute(null);
                Assert.False(view.SimulationConsent);
                await VirtualMicrophoneSessionTests.Until(() => output.Voice > 0 && engine.Snapshot.Peak > 0);
                view.Refresh();
                Assert.True(view.ShowActivity);
                Assert.Equal(resources.GetString("MicActive", language), view.Selected?.Category);
                Assert.Null(view.DiagnosticEndpointId);
                Assert.Equal(view.VirtualStatus, view.Status);
                Assert.False(view.StartSimulation.CanExecute(null));
                view.StopSimulation.Execute(null);
                await VirtualMicrophoneSessionTests.Until(() => !engine.VirtualSnapshot.Active);
                view.Refresh();
                Assert.Null(view.DiagnosticEndpointId);
                Assert.Equal(view.VirtualStatus, view.Status);
                view.SetEndpoints(new([]));
                view.UpdateLanguage();
                Assert.Equal(1, transport.Opened);
                Assert.False(view.StartSimulation.CanExecute(null));
            }
            finally { await view.CloseAsync().WaitAsync(VirtualMicrophoneSessionTests.Timeout); }
        });
}
