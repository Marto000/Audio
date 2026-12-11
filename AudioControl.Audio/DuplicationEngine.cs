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
}

internal interface IDuplicationRender : IDuplicationStream, IDuplicationDeviceClock
{
    double? StreamMaximumMs => null;
    int WritableFrames { get; }
    void Render(byte[] buffer, int frames);
}

internal sealed class DuplicationFailure(DuplicationError error, Exception? inner = null) : Exception(error.ToString(), inner)
{
    public DuplicationError Error { get; } = error;
}

public sealed class DuplicationEngine : IAudioDuplication
{
    internal const int DestinationLimit = 4;
    internal static readonly StringComparer EndpointComparer = StringComparer.OrdinalIgnoreCase;
    private readonly object gate = new();
    private readonly IDuplicationBackend? backend;
    private readonly ProcessLoopbackSource? processSource;
    private DuplicationSnapshot snapshot = new(DuplicationState.Stopped, []);
    private Session? active;

    public DuplicationEngine(bool validationEnabled) : this(validationEnabled ? new WindowsDuplicationBackend() : null) { }
    public DuplicationEngine(bool validationEnabled, ProcessLoopbackCatalog catalog, IProcessLoopbackGuard guard)
        : this(validationEnabled ? new WindowsDuplicationBackend() : null, processSource:
            new ProcessLoopbackSource(catalog, guard, new WindowsProcessLoopbackAdapter())) { }

    internal DuplicationEngine(IDuplicationBackend? backend, int maxDestinations = DestinationLimit,
        ProcessLoopbackSource? processSource = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxDestinations, 1);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(maxDestinations, DestinationLimit);
        this.backend = backend;
        this.processSource = processSource;
        MaxDestinations = maxDestinations;
    }

    public bool IsEnabled => backend is not null;
    public int MaxDestinations { get; }
    public bool SupportsApplicationCapture => processSource?.IsSupported == true;
    public DuplicationSnapshot Snapshot => Volatile.Read(ref snapshot);

    public Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default)
    {
        lock (gate)
        {
            if (active is not null)
                return Task.FromResult(new DuplicationResult(false, DuplicationError.Busy));

            if (!IsEnabled)
                return Rejected(DuplicationError.Disabled);
            if (request.Destinations is null || request.GeneralVolume is null ||
                (request.Application is null ? string.IsNullOrWhiteSpace(request.SourceId) : !string.IsNullOrEmpty(request.SourceId)))
                return Rejected(DuplicationError.InvalidEndpoints);
            if (request.Application is not null && !SupportsApplicationCapture)
                return Rejected(DuplicationError.ProcessUnsupported);
            var destinations = request.Destinations.Take(MaxDestinations + 1).ToArray();
            if (destinations.Length > MaxDestinations)
                return Rejected(DuplicationError.TooManyDestinations);
            if (destinations.Length == 0 || destinations.Any(item => item is null ||
                    string.IsNullOrWhiteSpace(item.EndpointId) || item.Volume is null ||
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

            var session = new Session(request, destinations, token);
            active = session;
            Publish(session);
            session.Worker = StartWorker(() => Run(session));
            return session.Ready.Task;
        }
    }

    public Task StopAsync()
    {
        lock (gate)
        {
            if (active is not { } session)
                return Task.CompletedTask;
            session.State = DuplicationState.Stopping;
            session.Stop.Cancel();
            Publish(session);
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
            if (!lane.IsTerminal)
            {
                lane.Stop.Cancel();
                Publish(session);
            }
            return lane.Completed.Task;
        }
    }

    private Task<DuplicationResult> Rejected(DuplicationError error)
    {
        Volatile.Write(ref snapshot, new(DuplicationState.Error, [], error));
        return Task.FromResult(new DuplicationResult(false, error));
    }

    private void Run(Session session)
    {
        var error = DuplicationError.None;
        var workers = new List<Task>(session.Lanes.Length);
        try
        {
            session.Token.ThrowIfCancellationRequested();
            using var lease = backend!.AcquireSession();
            try { Capture(session, workers); }
            catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
            catch (DuplicationFailure failure) { error = failure.Error; }
            catch (Exception) { error = DuplicationError.InitializationFailed; }
            finally
            {
                BeginStopping(session);
                // The capture COM resources have already gone away. Keep the session lease
                // until all render workers have released their own COM references.
                Task.WhenAll(workers).GetAwaiter().GetResult();
            }
        }
        catch (OperationCanceledException) when (session.Token.IsCancellationRequested) { }
        catch (DuplicationFailure failure) { error = failure.Error; }
        catch (Exception) { error = DuplicationError.InitializationFailed; }
        finally
        {
            lock (gate)
            {
                foreach (var lane in session.Lanes)
                {
                    lane.CompleteIfUnopened();
                    lane.DisposeCancellation();
                }

                session.Clock.Stop();
                session.Error = error;
                session.State = error == DuplicationError.None ? DuplicationState.Stopped : DuplicationState.Error;
                Publish(session);
                active = null;
                session.Stop.Dispose();
                session.Ready.TrySetResult(new(false, error == DuplicationError.None ? DuplicationError.Cancelled : error));
            }
        }
    }

    private void Capture(Session session, List<Task> workers)
    {
        using var capture = session.Application is { } application
            ? processSource!.Open(application, session.OutputIds, session.Token)
            : backend!.OpenCapture(session.SourceId);
        ValidateStream(capture);
        var format = capture.Format;
        var buffer = new byte[capture.Capacity * format.FrameBytes];
        session.Token.ThrowIfCancellationRequested();
        capture.Start();
        try
        {
            session.Token.ThrowIfCancellationRequested();
            lock (gate)
            {
                session.SourceFormat = format;
                session.Clock.Start();
            }

            foreach (var lane in session.Lanes)
                workers.Add(StartWorker(() => lane.Run(backend!, format, () => session.SourceClock, () => OnDestinationChanged(session, lane))));

            Distribute(session, capture, buffer);
        }
        finally { BeginStopping(session); }
    }

    private void Distribute(Session session, IDuplicationCapture capture, byte[] buffer)
    {
        long nextCheck = 0;
        var sourceClock = new DuplicationClockEstimator(capture.Format.SampleRate);
        while (!session.Token.IsCancellationRequested && session.Lanes.Any(lane => !lane.IsTerminal))
        {
            for (var packet = 0; packet < 16 && !session.Token.IsCancellationRequested; packet++)
            {
                var (frames, silent, discontinuity) = Read(capture, buffer);
                if (frames == 0)
                    break;
                if (discontinuity)
                {
                    sourceClock.Reset();
                    session.SourceClock = sourceClock.Read(DuplicationTime.Now);
                }
                foreach (var lane in session.Lanes)
                    lane.Feed(buffer, frames, silent, discontinuity);
            }

            if (session.Clock.ElapsedMilliseconds >= nextCheck && !session.Token.IsCancellationRequested)
            {
                capture.CheckEndpoint();
                var now = DuplicationTime.Now;
                sourceClock.Observe(capture.ReadClock(), now);
                session.SourceClock = sourceClock.Read(now);
                lock (gate)
                    Publish(session);
                nextCheck = session.Clock.ElapsedMilliseconds + 250;
            }
            session.Token.WaitHandle.WaitOne(5);
        }

        if (!session.Token.IsCancellationRequested && session.Lanes.Any(lane => lane.View.Error != DuplicationError.None))
            throw new DuplicationFailure(session.Lanes.Length == 1 ? session.Lanes[0].View.Error : DuplicationError.NoActiveDestinations);
    }

    private void BeginStopping(Session session)
    {
        lock (gate)
        {
            if (session.State == DuplicationState.Stopping)
                return;
            session.State = DuplicationState.Stopping;
            session.Stop.Cancel();
            Publish(session);
        }
    }

    private void OnDestinationChanged(Session session, DuplicationRenderLane lane)
    {
        lock (gate)
        {
            var ready = session.State == DuplicationState.Preparing && !session.Token.IsCancellationRequested &&
                !lane.Token.IsCancellationRequested && lane.View.State == DuplicationState.Running;
            if (ready)
                session.State = DuplicationState.Running;
            Publish(session);
            if (ready)
                session.Ready.TrySetResult(new(true));
        }
    }

    private void Publish(Session session)
    {
        var destinations = Array.AsReadOnly(session.Lanes.Select(lane => lane.VisibleView).ToArray());
        Volatile.Write(ref snapshot, new(session.State, destinations, session.Error, session.SourceFormat,
            session.Clock.Elapsed, session.Error == DuplicationError.CaptureFailed ? 1 : 0, session.SourceClock));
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

        public Session(DuplicationRequest request, DuplicationDestination[] destinations, CancellationToken externalToken)
        {
            SourceId = request.SourceId;
            Application = request.Application;
            OutputIds = destinations.Select(destination => destination.EndpointId).ToHashSet(EndpointComparer);
            Stop = CancellationTokenSource.CreateLinkedTokenSource(externalToken);
            Token = Stop.Token;
            var settings = DuplicationLatencySettings.For(request.LatencyProfile);
            Lanes = destinations.Select(destination => new DuplicationRenderLane(destination, request.GeneralVolume,
                settings, request.AutomaticCompensation, Token)).ToArray();
        }

        public DuplicationClockMetrics SourceClock
        {
            get => Volatile.Read(ref sourceClock).Metrics;
            set => Volatile.Write(ref sourceClock, new(value));
        }

        public string SourceId { get; }
        public ProcessLoopbackIdentity? Application { get; }
        public IReadOnlySet<string> OutputIds { get; }
        public CancellationTokenSource Stop { get; }
        public CancellationToken Token { get; }
        public DuplicationRenderLane[] Lanes { get; }
        public TaskCompletionSource<DuplicationResult> Ready { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public Stopwatch Clock { get; } = new();
        public Task Worker { get; set; } = Task.CompletedTask;
        public DuplicationState State { get; set; } = DuplicationState.Preparing;
        public DuplicationError Error { get; set; }
        public DuplicationFormat? SourceFormat { get; set; }
    }
}
