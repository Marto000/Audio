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

public sealed class MicrophoneEngine : IMicrophoneCapture, IMicrophoneProcessingControl
{
    internal const int MaximumFrames = 32768;
    internal static readonly TimeSpan PublishInterval = TimeSpan.FromMilliseconds(100);
    private readonly object gate = new();
    private readonly IMicrophoneBackend backend;
    private readonly TimeSpan deadline;
    private bool suspended;
    private bool closed;
    private Session? session;
    private MicrophoneSnapshot snapshot;
    private MicrophoneProcessingSettings processing = MicrophoneProcessingSettings.Default;

    private readonly bool neuralAvailable, echoAvailable;
    public MicrophoneEngine(bool enabled, bool neuralAvailable = false, bool echoAvailable = false) : this(enabled, new WindowsMicrophoneBackend())
    {
        this.neuralAvailable = enabled && neuralAvailable;
        this.echoAvailable = enabled && echoAvailable;
    }

    internal MicrophoneEngine(bool enabled, IMicrophoneBackend backend, TimeSpan? deadline = null)
    {
        Enabled = enabled;
        this.backend = backend;
        this.deadline = deadline ?? TimeSpan.FromSeconds(3);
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

    public bool Start(string? endpointId)
    {
        lock (gate)
        {
            if (!Enabled || closed || suspended || session is not null)
                return false;

            if (string.IsNullOrWhiteSpace(endpointId))
            {
                snapshot = new(MicrophoneState.Error, MicrophoneError.Unavailable);
                return false;
            }

            var operation = new Session();
            session = operation;
            snapshot = new(MicrophoneState.Preparing);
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
        if (session is null || session.Cancellation.IsCancellationRequested)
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
            if (Stopwatch.GetElapsedTime(Volatile.Read(ref operation.Progress)) >= deadline)
            {
                snapshot = snapshot with { Error = MicrophoneError.TimedOut };
                RequestStop();
            }
        }
    }

    private void Run(Session operation, string endpointId)
    {
        var cancellation = operation.Cancellation.Token;
        IDisposable? lease = null;
        IMicrophoneStream? stream = null;
        byte[]? buffer = null;
        MicrophoneSignal? signal = null;
        long started = 0;
        var error = MicrophoneError.None;
        var code = 0;
        var failureStage = MicrophoneError.InitializationFailed;
        try
        {
            cancellation.ThrowIfCancellationRequested();
            lease = backend.Acquire();
            cancellation.ThrowIfCancellationRequested();
            stream = backend.Open(endpointId, cancellation);
            var format = stream.Format;
            var capacity = stream.Capacity;
            if (!format.Supported || capacity is <= 0 or > MaximumFrames)
                throw new MicrophoneFailure(MicrophoneError.UnsupportedFormat);

            buffer = new byte[capacity * format.FrameBytes];
            signal = new MicrophoneSignal(format, capacity, neuralAvailable, echoAvailable);
            cancellation.ThrowIfCancellationRequested();
            stream.Start(cancellation);
            cancellation.ThrowIfCancellationRequested();
            started = Stopwatch.GetTimestamp();
            Volatile.Write(ref operation.Progress, started);
            var published = started;
            lock (gate)
            {
                cancellation.ThrowIfCancellationRequested();
                snapshot = new(MicrophoneState.Capturing, Format: format, Capacity: capacity);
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
            }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { }
        catch (MicrophoneFailure failure) { error = failure.Error; code = failure.Code; }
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
            signal?.Clear();
            if (buffer is not null)
                Array.Clear(buffer);

            try
            {
                try { stream?.Dispose(); }
                finally { lease?.Dispose(); }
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
                operation.Watchdog?.Dispose();
                operation.Cancellation.Dispose();
                session = null;
            }
        }
    }

    private sealed class Session
    {
        public CancellationTokenSource Cancellation { get; } = new();
        public Timer? Watchdog { get; set; }
        public Task Worker { get; set; } = Task.CompletedTask;
        public long Progress = Stopwatch.GetTimestamp();
        public long StopRequested;
    }
}
