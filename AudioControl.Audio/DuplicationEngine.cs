using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IDuplicationBackend
{
    IDisposable AcquireSession();
    IDuplicationCapture OpenCapture(string endpointId);
    IDuplicationRender OpenRender(string endpointId);
}

// Each stream and all its native operations stay on the worker that opened it.
internal interface IDuplicationStream : IDisposable
{
    DuplicationFormat Format { get; }
    int Capacity { get; }
    void Start();
    void CheckEndpoint();
}

internal interface IDuplicationCapture : IDuplicationStream, IDuplicationDeviceClock
{
    int Capture(byte[] buffer, out bool silent, out bool discontinuity);
    // Called after draining all available packets. Event-driven streams may wake earlier.
    void WaitForPacket(CancellationToken token) => token.WaitHandle.WaitOne(5);
}

internal interface IDuplicationRender : IDuplicationStream, IDuplicationDeviceClock
{
    double? StreamMaximumMs => null;
    int WritableFrames { get; }
    void Render(byte[] buffer, int frames);
    void RenderGuarded(byte[] buffer, int frames, bool silent, Func<bool> canCommit) =>
        throw new NotSupportedException();
}

internal sealed class DuplicationFailure(DuplicationError error, Exception? inner = null, Task? pendingCleanup = null)
    : Exception(error.ToString(), inner)
{
    public DuplicationError Error { get; } = error;
    public Task? PendingCleanup { get; } = pendingCleanup;

    public static DuplicationFault Describe(Exception failure, DuplicationError fallback, DuplicationComponent component,
        DuplicationOperation operation)
    {
        if (failure is not DuplicationFailure known)
            return new(fallback, component, operation, failure.HResult);
        return new(known.Error, component, operation, known.InnerException?.HResult);
    }
}

public sealed class DuplicationEngine : IAudioDuplication
{
    internal const int DestinationLimit = 4;
    internal static readonly StringComparer EndpointComparer = StringComparer.OrdinalIgnoreCase;
    private static readonly TimeSpan WatchdogInterval = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan InitializationLimit = TimeSpan.FromSeconds(8);
    private static readonly TimeSpan WorkerLimit = TimeSpan.FromSeconds(3);
    private readonly object gate = new();
    private readonly IDuplicationBackend? backend;
    private readonly ProcessLoopbackSource? processSource;
    private readonly TimeProvider time;
    private readonly Action<DuplicationDiagnostic>? report;
    private DuplicationSnapshot snapshot;
    private Session? active;
    private bool suspended;
    private bool closed;

    public DuplicationEngine(bool validationEnabled) : this(validationEnabled ? new WindowsDuplicationBackend() : null) { }

    public DuplicationEngine(bool validationEnabled, ProcessLoopbackCatalog catalog, IProcessLoopbackGuard guard,
        Action<DuplicationDiagnostic>? report = null)
        : this(validationEnabled ? new WindowsDuplicationBackend() : null, processSource:
            new ProcessLoopbackSource(catalog, guard, new WindowsProcessLoopbackAdapter()), report: report) { }

    internal DuplicationEngine(IDuplicationBackend? backend, int maxDestinations = DestinationLimit,
        ProcessLoopbackSource? processSource = null, TimeProvider? time = null, Action<DuplicationDiagnostic>? report = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDestinations, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxDestinations, DestinationLimit);
        this.backend = backend;
        this.processSource = processSource;
        this.time = time ?? TimeProvider.System;
        this.report = report;
        MaxDestinations = maxDestinations;
        snapshot = new(DuplicationState.Stopped, [], CanRestart: IsEnabled);
    }

    public bool IsEnabled => backend is not null;
    public int MaxDestinations { get; }
    public bool SupportsApplicationCapture => IsEnabled && processSource?.IsSupported == true;
    public DuplicationSnapshot Snapshot => Volatile.Read(ref snapshot);

    public Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default)
    {
        lock (gate)
        {
            if (active is not null)
                return Task.FromResult(new DuplicationResult(false, DuplicationError.Busy));
            if (closed)
                return Rejected(DuplicationError.Closed);
            if (suspended)
                return Rejected(DuplicationError.SystemSuspended);
            if (!IsEnabled)
                return Rejected(DuplicationError.Disabled);
            if (request?.Destinations is null || request.GeneralVolume is null || !Enum.IsDefined(request.LatencyProfile) ||
                (request.Application is null ? InvalidEndpointId(request.SourceId) : !string.IsNullOrEmpty(request.SourceId)))
                return Rejected(DuplicationError.InvalidEndpoints);
            if (request.Application is not null && !SupportsApplicationCapture)
                return Rejected(DuplicationError.ProcessUnsupported);
            var destinations = request.Destinations.Take(MaxDestinations + 1).ToArray();
            if (destinations.Length > MaxDestinations)
                return Rejected(DuplicationError.TooManyDestinations);
            if (destinations.Length == 0 || destinations.Any(item => item is null ||
                    InvalidEndpointId(item.EndpointId) || item.Volume is null ||
                    item.DelayMs is < 0 or > DuplicationSynchronizationLimits.MaximumDelayMs) ||
                destinations.Any(item => ReferenceEquals(item.Volume, request.GeneralVolume)) ||
                destinations.DistinctBy(item => item.Volume).Count() != destinations.Length)
                return Rejected(DuplicationError.InvalidEndpoints);
            if (destinations.Any(item => EndpointComparer.Equals(item.EndpointId, request.SourceId)))
                return Rejected(DuplicationError.SameEndpoint);
            if (destinations.DistinctBy(item => item.EndpointId, EndpointComparer).Count() != destinations.Length)
                return Rejected(DuplicationError.DuplicateDestination);
            if (token.IsCancellationRequested)
                return Rejected(DuplicationError.Cancelled);

            var session = new Session(request, destinations, token, time, RecoveryPending);
            active = session;
            Publish(session);
            try
            {
                session.Watchdog = time.CreateTimer(_ => CheckProgress(session), null, WatchdogInterval, WatchdogInterval);
                session.Worker = StartWorker(() => Run(session));
            }
            catch (Exception failure)
            {
                session.Watchdog?.Dispose();
                foreach (var lane in session.Lanes)
                    lane.DisposeCancellation();
                session.Stop.Dispose();
                active = null;
                return Rejected(DuplicationError.InitializationFailed,
                    new(DuplicationError.InitializationFailed, DuplicationComponent.Engine, DuplicationOperation.Start, failure.HResult),
                    session.Recovering);
            }
            return session.Ready.Task;
        }
    }

    // Prevent ID aliases caused by truncation in native string parameters.
    private static bool InvalidEndpointId(string id) => string.IsNullOrWhiteSpace(id) || id.Contains('\0');

    public Task StopAsync() => RequestStop(DuplicationStopReason.Requested);

    public Task CloseAsync() => RequestStop(DuplicationStopReason.Closing);

    public void SetSuspended(bool value)
    {
        lock (gate)
        {
            suspended = value;
            // Also stop on resume if Windows did not deliver the suspend notification.
            if (active is { } session)
                BeginStopping(session, DuplicationStopReason.Suspended,
                    new(DuplicationError.SystemSuspended, DuplicationComponent.Engine, DuplicationOperation.Stop));
            else
                PublishAvailability();
        }
    }

    private Task RequestStop(DuplicationStopReason reason)
    {
        lock (gate)
        {
            if (reason == DuplicationStopReason.Closing)
                closed = true;
            if (active is not { } session)
            {
                PublishAvailability();
                return Task.CompletedTask;
            }

            BeginStopping(session, reason);
            return session.Worker;
        }
    }

    public Task StopDestinationAsync(string endpointId)
    {
        lock (gate)
        {
            if (active is not { } session)
                return Task.CompletedTask;
            var lane = session.Lanes.FirstOrDefault(lane => EndpointComparer.Equals(lane.View.EndpointId, endpointId));
            if (lane is null)
                return Task.CompletedTask;
            lane.RequestStop();
            // No render worker owns this lane until the source is ready.
            if (session.SourceFormat is null)
                lane.CompleteIfUnopened();
            UpdateDestinationState(session);
            return lane.Completed.Task;
        }
    }

    private void PublishAvailability() =>
        Volatile.Write(ref snapshot, Snapshot with { CanRestart = IsEnabled && !closed && !suspended });

    private bool RecoveryPending => Snapshot.State == DuplicationState.Error ||
        Snapshot.Destinations.Any(lane => lane.Error != DuplicationError.None);

    private Task<DuplicationResult> Rejected(DuplicationError error, DuplicationFault? detail = null, bool? recovery = null)
    {
        var recovering = recovery ?? RecoveryPending;
        var fault = detail ?? new DuplicationFault(error, DuplicationComponent.Engine, DuplicationOperation.Selection);
        Volatile.Write(ref snapshot, new(DuplicationState.Error, [], error, Fault: fault, CanRestart: IsEnabled && !closed && !suspended));
        Report(snapshot.State, fault, DuplicationStopReason.None, recovering ? false : null);
        return Task.FromResult(new DuplicationResult(false, error));
    }

    private void Run(Session session)
    {
        try
        {
            session.Token.ThrowIfCancellationRequested();
            using var lease = backend!.AcquireSession();
            try
            {
                session.Token.ThrowIfCancellationRequested();
                Capture(session);
            }
            catch (Exception failure)
            {
                HandleSourceFailure(session, failure);
                // Async WASAPI activation cannot be cancelled by Windows. The lease stays owned until
                // the callback has relinquished the operation and any late client has been released.
                var cleanup = failure switch
                {
                    DuplicationFailure native => native.PendingCleanup,
                    ProcessActivationCancelled cancelled => cancelled.Cleanup,
                    _ => null
                };
                cleanup?.GetAwaiter().GetResult();
            }
            finally
            {
                lock (gate)
                    BeginStopping(session, DuplicationStopReason.NoDestinations);
                Task.WhenAll(session.RenderWorkers).GetAwaiter().GetResult();
                session.SourceProgress.Mark(DuplicationOperation.Release);
            }
        }
        catch (Exception failure)
        {
            HandleSourceFailure(session, failure);
        }
        finally
        {
            lock (gate)
            {
                session.Watchdog!.Dispose();
                foreach (var lane in session.Lanes)
                {
                    lane.CompleteIfUnopened();
                    lane.DisposeCancellation();
                }

                session.Clock.Stop();
                session.Stop.Dispose();
                active = null;
                session.Fault ??= session.WaitFault;
                session.State = session.Fault is null ? DuplicationState.Stopped : DuplicationState.Error;
                Publish(session);
                var error = session.Fault?.Error ?? DuplicationError.Cancelled;
                ReportRecovery(session, false);
                session.Ready.TrySetResult(new(false, error));
            }
        }
    }

    private void Capture(Session session)
    {
        session.SourceProgress.Mark(DuplicationOperation.Open);
        using var capture = session.Application is { } application
            ? processSource!.Open(application, session.OutputIds, session.Token)
            : backend!.OpenCapture(session.SourceId);
        try
        {
            ValidateStream(capture);
            var format = capture.Format;
            var buffer = new byte[capture.Capacity * format.FrameBytes];
            session.Token.ThrowIfCancellationRequested();
            session.SourceProgress.Mark(DuplicationOperation.Start);
            capture.Start();
            session.Token.ThrowIfCancellationRequested();
            session.SourceProgress.Mark(DuplicationOperation.Validate);
            capture.CheckEndpoint();
            lock (gate)
            {
                session.Token.ThrowIfCancellationRequested();
                session.SourceFormat = format;
                session.Clock.Start();
                foreach (var lane in session.Lanes)
                {
                    if (lane.IsTerminal)
                        continue;
                    lane.BeginOpen();
                    session.RenderWorkers.Add(StartWorker(() =>
                        lane.Run(backend!, format, () => session.SourceClock, () => OnDestinationChanged(session, lane))));
                }
            }

            Distribute(session, capture, buffer);
        }
        catch (Exception failure)
        {
            HandleSourceFailure(session, failure);
        }
        finally
        {
            lock (gate)
                BeginStopping(session, DuplicationStopReason.Cancelled);
            session.SourceProgress.Mark(DuplicationOperation.Release);
        }
    }

    private void HandleSourceFailure(Session session, Exception failure)
    {
        lock (gate)
        {
            if (session.Token.IsCancellationRequested && failure is OperationCanceledException)
            {
                BeginStopping(session, DuplicationStopReason.Cancelled);
                return;
            }

            var operation = session.SourceProgress.Operation;
            var fault = DuplicationFailure.Describe(failure, operation == DuplicationOperation.Read
                ? DuplicationError.CaptureFailed : DuplicationError.InitializationFailed,
                operation == DuplicationOperation.Acquire ? DuplicationComponent.Engine : DuplicationComponent.Source, operation);
            BeginStopping(session, DuplicationStopReason.Fault, fault);
            if (failure is DuplicationFailure { PendingCleanup: not null, Error: DuplicationError.ProcessActivationTimeout })
            {
                session.State = DuplicationState.InterventionRequired;
                Publish(session);
                session.Ready.TrySetResult(new(false, fault.Error));
            }
        }
    }

    private void Distribute(Session session, IDuplicationCapture capture, byte[] buffer)
    {
        // The source was validated just before starting the render workers.
        long nextCheck = 250;
        var sourceClock = new DuplicationClockEstimator(capture.Format.SampleRate);
        while (!session.Token.IsCancellationRequested)
        {
            if (session.Clock.ElapsedMilliseconds >= nextCheck)
            {
                session.SourceProgress.Mark(DuplicationOperation.Validate);
                capture.CheckEndpoint();
                var now = DuplicationTime.Now;
                sourceClock.Observe(capture.ReadClock(), now);
                session.SourceClock = sourceClock.Read(now);
                lock (gate)
                    Publish(session);
                nextCheck = session.Clock.ElapsedMilliseconds + 250;
            }

            for (var packet = 0; packet < 16 && !session.Token.IsCancellationRequested; packet++)
            {
                session.SourceProgress.Mark(DuplicationOperation.Read);
                var (frames, silent, discontinuity) = Read(capture, buffer);
                if (frames == 0)
                {
                    if (!session.Token.IsCancellationRequested)
                        capture.WaitForPacket(session.Token);
                    break;
                }
                if (discontinuity)
                {
                    sourceClock.Reset();
                    session.SourceClock = sourceClock.Read(DuplicationTime.Now);
                }
                foreach (var lane in session.Lanes)
                    if (!lane.IsTerminal)
                        lane.Feed(buffer, frames, silent, discontinuity);
            }
        }
    }

    // Called with gate held. Cancellation only signals internal tokens and async waits.
    private void BeginStopping(Session session, DuplicationStopReason reason, DuplicationFault? fault = null)
    {
        if (session.StoppingSince is null)
        {
            session.StoppingSince = time.GetTimestamp();
            session.Reason = reason;
            session.State = DuplicationState.Stopping;
            session.Stop.Cancel();
        }

        if (fault is { } value && session.Fault is null)
        {
            session.Fault = value;
            session.Reason = reason;
            Report(session.State, value, reason);
        }

        Publish(session);
    }

    private void CheckProgress(Session session)
    {
        lock (gate)
        {
            if (active != session)
                return;
            if (session.StoppingSince is null && session.Token.IsCancellationRequested)
                BeginStopping(session, DuplicationStopReason.Cancelled);

            var now = time.GetTimestamp();
            if (session.StoppingSince is { } stopping)
            {
                if (session.State != DuplicationState.InterventionRequired && time.GetElapsedTime(stopping, now) >= WorkerLimit)
                    Escalate(session, new(DuplicationError.WorkerTimeout, DuplicationComponent.Engine, DuplicationOperation.Stop));
                return;
            }

            var sourceInitialized = session.SourceFormat is not null;
            var sourceLimit = sourceInitialized ? WorkerLimit : InitializationLimit;
            var sourceSince = sourceInitialized ? session.SourceProgress.LastProgress : session.RequestedAt;
            if (time.GetElapsedTime(sourceSince, now) >= sourceLimit)
            {
                Escalate(session, new(sourceInitialized ? DuplicationError.WorkerTimeout : DuplicationError.InitializationTimeout,
                    DuplicationComponent.Source, session.SourceProgress.Operation));
                return;
            }

            if (!sourceInitialized)
                return;

            var changed = false;
            foreach (var lane in session.Lanes)
            {
                if (lane.Completed.Task.IsCompleted || lane.IsTerminal || lane.WatchdogFault is not null)
                    continue;

                var preparing = lane.View.State == DuplicationState.Preparing && !lane.Token.IsCancellationRequested;
                var since = lane.StopRequestedAt ?? (preparing ? lane.OpenRequestedAt : lane.Progress.LastProgress);
                if (time.GetElapsedTime(since, now) < (preparing ? InitializationLimit : WorkerLimit))
                    continue;

                var fault = new DuplicationFault(preparing ? DuplicationError.InitializationTimeout : DuplicationError.WorkerTimeout,
                    DuplicationComponent.Destination, lane.Progress.Operation);
                lane.Expire(fault);
                Report(session.State, fault, DuplicationStopReason.Fault);
                changed = true;
            }

            if (changed)
                UpdateDestinationState(session);
        }
    }

    private void Escalate(Session session, DuplicationFault fault)
    {
        if (session.StoppingSince is null)
            session.Fault = fault;
        BeginStopping(session, DuplicationStopReason.Fault);
        session.State = DuplicationState.InterventionRequired;
        session.WaitFault = fault;
        Report(session.State, fault, session.Reason);
        Publish(session);
        session.Ready.TrySetResult(new(false, session.Fault?.Error ?? fault.Error));
    }

    private void OnDestinationChanged(Session session, DuplicationRenderLane lane)
    {
        lock (gate)
        {
            if (lane.WatchdogFault is null && lane.View.Fault is { } fault)
                Report(session.State, fault, DuplicationStopReason.Fault);
            UpdateDestinationState(session);
        }
    }

    private void UpdateDestinationState(Session session)
    {
        if (session.StoppingSince is null && !session.Token.IsCancellationRequested)
        {
            var running = session.Lanes.Count(lane => !lane.Token.IsCancellationRequested && lane.View.State == DuplicationState.Running);
            var unavailable = session.Lanes.Count(lane => lane.Token.IsCancellationRequested || lane.IsTerminal);

            if (unavailable == session.Lanes.Length)
            {
                var faults = session.Lanes.Select(lane => lane.WatchdogFault ?? lane.View.Fault).OfType<DuplicationFault>().ToArray();
                DuplicationFault? fault = faults.Length == 0 ? null : session.Lanes.Length == 1 ? faults[0]
                    : new(DuplicationError.NoActiveDestinations, DuplicationComponent.Engine, DuplicationOperation.Stop);
                BeginStopping(session, fault is null ? DuplicationStopReason.NoDestinations : DuplicationStopReason.Fault, fault);
                return;
            }

            if (running > 0)
            {
                session.State = unavailable > 0 ? DuplicationState.Partial : DuplicationState.Running;
                Publish(session);
                if (running + unavailable == session.Lanes.Length)
                    ReportRecovery(session, unavailable == 0);
                session.Ready.TrySetResult(new(true));
                return;
            }
            session.State = DuplicationState.Preparing;
        }
        Publish(session);
    }

    private void ReportRecovery(Session session, bool succeeded)
    {
        if (!session.Recovering || session.RecoveryReported)
            return;
        session.RecoveryReported = true;
        var fault = new DuplicationFault(session.Fault?.Error ?? DuplicationError.None,
            DuplicationComponent.Engine, DuplicationOperation.Recovery, session.Fault?.NativeCode);
        Report(session.State, fault, session.Reason, succeeded);
    }

    private void Publish(Session session)
    {
        var destinations = Array.AsReadOnly(session.Lanes.Select(lane => lane.VisibleView).ToArray());
        var owned = active == session;
        var fault = owned ? session.WaitFault ?? session.Fault : session.Fault ?? session.WaitFault;
        Volatile.Write(ref snapshot, new(session.State, destinations, fault?.Error ?? DuplicationError.None, session.SourceFormat,
            session.Clock.Elapsed, session.Fault?.Error == DuplicationError.CaptureFailed ? 1 : 0, session.SourceClock,
            session.Reason, fault, owned, !owned && !closed && !suspended));
    }

    private void Report(DuplicationState state, DuplicationFault fault, DuplicationStopReason reason, bool? recovered = null)
    {
        // The application sink only enqueues bounded, sanitized metadata. No file I/O under gate.
        try { report?.Invoke(new(state, fault, reason, recovered)); }
        catch (Exception failure) { Debug.WriteLine(failure.GetType().Name); }
    }

    internal static void ValidateStream(IDuplicationStream stream)
    {
        if (!stream.Format.Supported || stream.Capacity <= 0 || stream.Capacity > stream.Format.SampleRate)
            throw new DuplicationFailure(DuplicationError.UnsupportedFormat);
    }

    private static (int Frames, bool Silent, bool Discontinuity) Read(IDuplicationCapture capture, byte[] buffer)
    {
        try
        {
            var frames = capture.Capture(buffer, out var silent, out var discontinuity);
            if (frames < 0 || frames > capture.Capacity)
                throw new DuplicationFailure(DuplicationError.CaptureFailed);
            return (frames, silent, discontinuity);
        }
        catch (DuplicationFailure) { throw; }
        catch (Exception failure) { throw new DuplicationFailure(DuplicationError.CaptureFailed, failure); }
    }

    private static Task StartWorker(Action work) =>
        Task.Factory.StartNew(work, CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default);

    private sealed class Session
    {
        private sealed record SourceClockReading(DuplicationClockMetrics Metrics);
        private SourceClockReading sourceClock = new(default(DuplicationClockMetrics));

        public Session(DuplicationRequest request, DuplicationDestination[] destinations, CancellationToken externalToken,
            TimeProvider time, bool recovering)
        {
            SourceId = request.SourceId;
            Application = request.Application;
            RequestedAt = time.GetTimestamp();
            Recovering = recovering;
            Stop = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            Token = Stop.Token;
            SourceProgress = new(time, DuplicationOperation.Acquire);
            var settings = DuplicationLatencySettings.For(request.LatencyProfile);
            Lanes = destinations.Select(destination => new DuplicationRenderLane(destination, request.GeneralVolume,
                settings, request.AutomaticCompensation, Token, time)).ToArray();
        }

        public DuplicationClockMetrics SourceClock
        {
            get => Volatile.Read(ref sourceClock).Metrics;
            set => Volatile.Write(ref sourceClock, new(value));
        }

        public string SourceId { get; }
        public ProcessLoopbackIdentity? Application { get; }
        public IReadOnlySet<string> OutputIds() =>
            Lanes.Where(lane => !lane.IsTerminal).Select(lane => lane.View.EndpointId).ToHashSet(EndpointComparer);
        public CancellationTokenSource Stop { get; }
        public CancellationToken Token { get; }
        public DuplicationRenderLane[] Lanes { get; }
        public List<Task> RenderWorkers { get; } = [];
        public TaskCompletionSource<DuplicationResult> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Stopwatch Clock { get; } = new();
        public DuplicationWorkerProgress SourceProgress { get; }
        public long RequestedAt { get; }
        public bool Recovering { get; }
        public bool RecoveryReported { get; set; }
        public ITimer? Watchdog { get; set; }
        public long? StoppingSince { get; set; }
        public Task Worker { get; set; } = Task.CompletedTask;
        public DuplicationState State { get; set; } = DuplicationState.Preparing;
        public DuplicationStopReason Reason { get; set; }
        public DuplicationFault? Fault { get; set; }
        public DuplicationFault? WaitFault { get; set; }
        public DuplicationFormat? SourceFormat { get; set; }
    }
}

internal sealed class DuplicationWorkerProgress(TimeProvider time, DuplicationOperation initialOperation)
{
    private long lastProgress = time.GetTimestamp();
    private int operation = (int)initialOperation;

    public long LastProgress => Volatile.Read(ref lastProgress);
    public DuplicationOperation Operation => (DuplicationOperation)Volatile.Read(ref operation);

    public void Mark(DuplicationOperation next)
    {
        Volatile.Write(ref operation, (int)next);
        Volatile.Write(ref lastProgress, time.GetTimestamp());
    }
}
