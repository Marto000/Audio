using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IMicrophoneBackend
{
    IDisposable Acquire();
    IMicrophoneStream Open(string endpointId, CancellationToken cancellation);
}

internal interface IMicrophoneStream : IDisposable
{
    MicrophoneFormat Format { get; }
    int Capacity { get; }
    void Start(CancellationToken cancellation);
    void Wait(CancellationToken cancellation);
    MicrophonePacket Read(byte[] buffer);
}

internal sealed class MicrophoneFailure(MicrophoneError error, int code = 0) : Exception
{
    public MicrophoneError Error { get; } = error;
    public int Code { get; } = code;
}

public sealed class MicrophoneEngine : IMicrophoneCapture, IMicrophoneProcessingControl, IVirtualMicrophoneControl
{
    internal const int MaximumFrames = 32768;
    internal static readonly TimeSpan PublishInterval = TimeSpan.FromMilliseconds(100);
    private readonly object gate = new();
    private readonly IMicrophoneBackend backend;
    private readonly TimeSpan deadline;
    private readonly IMicrophoneBackend? synthetic, driverSynthetic;
    private readonly IVirtualMicrophoneTransport? simulation, driver;
    private VirtualMicrophoneSnapshot virtualSnapshot;
    private bool suspended;
    private bool closed;
    private bool simulationSessionLocked;
    private Session? session;
    private MicrophoneSnapshot snapshot;
    private MicrophoneProcessingSettings processing = MicrophoneProcessingSettings.Default;

    private readonly bool neuralAvailable, echoAvailable;
    public MicrophoneEngine(bool enabled, bool neuralAvailable = false, bool echoAvailable = false,
        bool enableVirtualSimulation = false, bool enableVirtualDriver = false) : this(enabled, new WindowsMicrophoneBackend(),
        synthetic: enableVirtualSimulation ? new SyntheticMicrophoneBackend(() =>
            new WindowsMicrophoneBackend.Lease(WindowsMicrophoneBackend.LeaseName)) : null,
        simulation: enableVirtualSimulation ? new SimulatedVirtualMicrophoneTransport(
            new WindowsDuplicationBackend().AcquireSession) : null,
        driver: enableVirtualDriver ? new DriverVirtualMicrophoneTransport() : null,
        driverSynthetic: enableVirtualDriver ? new SyntheticMicrophoneBackend(() =>
            new WindowsMicrophoneBackend.Lease(WindowsMicrophoneBackend.LeaseName), pairedEcho: true) : null)
    {
        this.neuralAvailable = enabled && neuralAvailable;
        this.echoAvailable = enabled && echoAvailable;
    }

    internal MicrophoneEngine(bool enabled, IMicrophoneBackend backend, TimeSpan? deadline = null,
        IMicrophoneBackend? synthetic = null, IVirtualMicrophoneTransport? simulation = null,
        IVirtualMicrophoneTransport? driver = null, IMicrophoneBackend? driverSynthetic = null)
    {
        Enabled = enabled;
        this.backend = backend;
        this.deadline = deadline ?? TimeSpan.FromSeconds(3);
        this.synthetic = synthetic;
        this.simulation = simulation;
        this.driver = driver;
        this.driverSynthetic = driverSynthetic ?? synthetic;
    }

    public static bool ValidationRequested(IEnumerable<string> arguments) =>
        arguments.Contains("--validate-microphone", StringComparer.Ordinal);

    public bool Enabled { get; private set; }

    public void DisableAfterPowerNotificationFailure()
    {
        lock (gate)
        {
            Enabled = false;
            if (session is null)
                snapshot = new(MicrophoneState.Error, MicrophoneError.PowerNotificationsUnavailable);
            else
            {
                snapshot = snapshot with { Error = MicrophoneError.PowerNotificationsUnavailable };
                RequestStop();
            }
        }
    }
    public MicrophoneSnapshot Snapshot { get { lock (gate) return snapshot; } }
    public MicrophoneProcessingSettings ProcessingSettings => Volatile.Read(ref processing);

    public void UpdateProcessing(MicrophoneProcessingSettings settings)
    {
        if (Enabled)
            Volatile.Write(ref processing, settings.Normalize());
    }

    public bool SimulationAvailable
    {
        get { lock (gate) return Enabled && !closed && !simulationSessionLocked && !suspended && synthetic is not null && simulation is not null; }
    }

    public bool DriverAvailable
    {
        get { lock (gate) return Enabled && !closed && !simulationSessionLocked && !suspended &&
            driverSynthetic is not null && driver is not null; }
    }

    public VirtualMicrophoneSnapshot VirtualSnapshot
    {
        get
        {
            lock (gate)
            {
                if (session?.Virtual is not { } output)
                    return virtualSnapshot;
                var current = output.Snapshot;
                return snapshot.State switch
                {
                    MicrophoneState.Stopping => current with { State = VirtualMicrophoneState.Stopping },
                    MicrophoneState.ReleasePending => current with { State = VirtualMicrophoneState.ReleasePending },
                    _ => current
                };
            }
        }
    }

    public bool Start(string? endpointId) => Start(endpointId, null);

    public bool StartSimulation() => SimulationAvailable && Start(SyntheticMicrophoneBackend.SourceId, simulation);
    public bool StartDriver() => DriverAvailable && Start(SyntheticMicrophoneBackend.SourceId, driver);

    private bool Start(string? endpointId, IVirtualMicrophoneTransport? transport)
    {
        lock (gate)
        {
            if (!Enabled || closed || suspended || session is not null ||
                (transport is not null && simulationSessionLocked))
                return false;

            if (string.IsNullOrWhiteSpace(endpointId))
            {
                snapshot = new(MicrophoneState.Error, MicrophoneError.Unavailable);
                return false;
            }

            var operation = new Session(transport, transport is not null && ReferenceEquals(transport, driver));
            session = operation;
            virtualSnapshot = default;
            snapshot = new(MicrophoneState.Preparing) { IsSimulation = transport is not null };
            operation.Watchdog = new Timer(_ => Watch(operation), null, 50, 50);
            operation.Worker = Task.Factory.StartNew(() => Run(operation, endpointId),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);
            return true;
        }
    }

    public void Stop()
    {
        lock (gate)
            RequestStop();
    }

    public void SetSimulationSessionLocked(bool value)
    {
        lock (gate)
        {
            simulationSessionLocked = value;
            if (value && session?.Virtual is not null)
                RequestStop();
        }
    }

    public void SetSuspended(bool value)
    {
        lock (gate)
        {
            suspended = value;
            if (value)
                RequestStop();
        }
    }

    public Task CloseAsync()
    {
        lock (gate)
        {
            closed = true;
            RequestStop();
            return session?.Worker ?? Task.CompletedTask;
        }
    }

    private void RequestStop()
    {
        if (session is null || session.StopRequested != 0)
            return;

        if (session.StopRequested == 0)
            session.StopRequested = Stopwatch.GetTimestamp();
        snapshot = snapshot with { State = MicrophoneState.Stopping };
        session.Cancellation.Cancel();
    }

    private void Watch(Session operation)
    {
        lock (gate)
        {
            if (session != operation)
                return;
            if (operation.StopRequested != 0)
            {
                if (Stopwatch.GetElapsedTime(operation.StopRequested) >= deadline)
                    snapshot = snapshot with { State = MicrophoneState.ReleasePending };
                return;
            }
            if (operation.Cancellation.IsCancellationRequested)
            {
                RequestStop();
                return;
            }
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref operation.Progress)) >= deadline ||
                (operation.Virtual is { } output && Stopwatch.GetElapsedTime(output.Progress) >= deadline))
            {
                snapshot = snapshot with { Error = MicrophoneError.TimedOut };
                RequestStop();
            }
        }
    }

    private void Run(Session operation, string endpointId)
    {
        var cancellation = operation.Cancellation.Token;
        var output = operation.Virtual;
        var capture = output is null ? backend : operation.Proprietary ? driverSynthetic! : synthetic!;
        var retiring = output is null ? null : new List<Task>(4);
        Task? renderer = null;
        IDisposable? outputLease = null;
        IDisposable? lease = null;
        IMicrophoneStream? stream = null;
        byte[]? buffer = null;
        MicrophoneSignal? signal = null;
        long started = 0;
        var error = MicrophoneError.None;
        var code = 0;
        var virtualError = VirtualMicrophoneError.None;
        var failureStage = MicrophoneError.InitializationFailed;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            lease = capture.Acquire();
            cancellation.ThrowIfCancellationRequested();
            outputLease = output?.Reserve();
            cancellation.ThrowIfCancellationRequested();
            stream = capture.Open(endpointId, cancellation);
            var format = stream.Format;
            var capacity = stream.Capacity;
            if (!format.Supported || capacity is <= 0 or > MaximumFrames)
                throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);

            buffer = new byte[capacity * format.FrameBytes];
            if (output is not null)
            {
                if (capacity > format.SampleRate * VirtualMicrophoneBuffer.MaximumMs / 1000)
                    throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnsupportedFormat);
                renderer = output.Start(format);
                output.WaitUntilReady();
            }
            signal = new MicrophoneSignal(format, capacity, neuralAvailable, echoAvailable, output,
                retiring is null ? null : retiring.Add, output is null ? null : live => new EchoStream(live, usePlayback: false),
                syntheticEcho: (stream as ISyntheticEchoSource)?.EchoReference);
            cancellation.ThrowIfCancellationRequested();
            stream.Start(cancellation);
            cancellation.ThrowIfCancellationRequested();
            started = Stopwatch.GetTimestamp();
            Volatile.Write(ref operation.Progress, started);
            var published = started;
            lock (gate)
            {
                cancellation.ThrowIfCancellationRequested();
                snapshot = new(MicrophoneState.Capturing, Format: format, Capacity: capacity) { IsSimulation = output is not null };
            }

            failureStage = MicrophoneError.CaptureFailed;
            while (!cancellation.IsCancellationRequested)
            {
                stream.Wait(cancellation);
                cancellation.ThrowIfCancellationRequested();
                MicrophonePacket packet;
                do
                {
                    cancellation.ThrowIfCancellationRequested();
                    packet = stream.Read(buffer);
                    var previousDropped = signal.Dropped;
                    try
                    {
                        cancellation.ThrowIfCancellationRequested();
                        signal.Measure(buffer, packet, ProcessingSettings);
                        if (retiring is not null)
                        {
                            retiring.RemoveAll(task => task.IsCompletedSuccessfully);
                            if (retiring.Count >= 4 || retiring.Exists(task => task.IsFaulted))
                                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Release);
                        }
                    }
                    finally
                    {
                        if (signal.Dropped != previousDropped)
                            Array.Clear(buffer);
                        else if (packet.Bytes > 0)
                            Array.Clear(buffer, 0, Math.Min(packet.Bytes, buffer.Length));
                    }
                    var now = Stopwatch.GetTimestamp();
                    // Malformed packets are not progress. The watchdog also covers a stalled driver.
                    if (packet.Frames > 0 && signal.Dropped == previousDropped)
                        Volatile.Write(ref operation.Progress, now);
                    if (Stopwatch.GetElapsedTime(published, now) >= PublishInterval)
                    {
                        lock (gate)
                            snapshot = signal.Publish(snapshot, Stopwatch.GetElapsedTime(started, now));
                        published = now;
                    }
                }
                while (packet.Frames > 0);
                output?.CaptureBatchComplete();
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (MicrophoneFailure failure) { error = failure.Error; code = failure.Code; }
        catch (VirtualMicrophoneFailure failure) { virtualError = failure.Error; }
        catch (DuplicationFailure failure) when (output is not null)
        {
            virtualError = failure.Error == DuplicationError.Busy ? VirtualMicrophoneError.Busy : VirtualMicrophoneError.Output;
        }
        catch (Exception failure) { error = failureStage; code = failure.HResult; }
        finally
        {
            lock (gate)
            {
                operation.StopRequested = operation.StopRequested == 0 ? Stopwatch.GetTimestamp() : operation.StopRequested;
                if (started != 0 && signal is not null)
                    snapshot = signal.Publish(snapshot, Stopwatch.GetElapsedTime(started));
                if (snapshot.State != MicrophoneState.ReleasePending)
                    snapshot = snapshot with { State = MicrophoneState.Stopping };
            }
            if (output is not null)
                operation.Cancellation.Cancel();
            signal?.Clear();
            if (buffer is not null)
                Array.Clear(buffer);

            try
            {
                try { stream?.Dispose(); }
                finally
                {
                    try
                    {
                        renderer?.GetAwaiter().GetResult();
                        output?.Clear();
                        if (retiring is { Count: > 0 })
                            Task.WhenAll(retiring).GetAwaiter().GetResult();
                    }
                    finally
                    {
                        try { outputLease?.Dispose(); }
                        finally { lease?.Dispose(); }
                    }
                }
            }
            catch (Exception failure)
            {
                error = MicrophoneError.ReleaseFailed;
                code = failure.HResult;
            }

            lock (gate)
            {
                if (error == MicrophoneError.None)
                    error = snapshot.Error;
                snapshot = snapshot with
                {
                    State = error == MicrophoneError.None ? MicrophoneState.Idle : MicrophoneState.Error,
                    Error = error, Code = code, Rms = 0, Peak = 0, Clipped = false, Occupied = 0, Echo = default, Processing = default
                };
                if (output is not null)
                {
                    virtualError = virtualError != VirtualMicrophoneError.None ? virtualError : output.Error;
                    if (virtualError == VirtualMicrophoneError.None)
                        virtualError = error switch
                        {
                            MicrophoneError.None => VirtualMicrophoneError.None,
                            MicrophoneError.Busy => VirtualMicrophoneError.Busy,
                            MicrophoneError.UnsupportedFormat => VirtualMicrophoneError.UnsupportedFormat,
                            MicrophoneError.TimedOut => VirtualMicrophoneError.TimedOut,
                            MicrophoneError.ReleaseFailed => VirtualMicrophoneError.Release,
                            _ => VirtualMicrophoneError.Capture
                        };
                    virtualSnapshot = output.Snapshot with
                    {
                        State = virtualError == VirtualMicrophoneError.None ? VirtualMicrophoneState.Idle : VirtualMicrophoneState.Error,
                        Error = virtualError
                    };
                }
                operation.Watchdog?.Dispose();
                operation.Cancellation.Dispose();
                session = null;
            }
        }
    }

    private sealed class Session
    {
        public Session(IVirtualMicrophoneTransport? transport, bool proprietary)
        {
            Proprietary = proprietary;
            if (transport is not null)
                Virtual = new(transport, Cancellation);
        }

        public CancellationTokenSource Cancellation { get; } = new();
        public bool Proprietary { get; }
        public VirtualMicrophoneSession? Virtual { get; }
        public Timer? Watchdog { get; set; }
        public Task Worker { get; set; } = Task.CompletedTask;
        public long Progress = Stopwatch.GetTimestamp();
        public long StopRequested;
    }
}
