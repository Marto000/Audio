using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed class DuplicationRenderLane
{
    private readonly object bufferGate = new();
    private readonly DuplicationVolume generalVolume;
    private readonly DuplicationVolume volume;
    private readonly DuplicationLatencySettings settings;
    private readonly DuplicationDriftController controller;
    private readonly int delayMs;
    private DuplicationPcmBuffer? pipe;
    private DuplicationDestinationSnapshot view;
    private long discontinuities;
    private long seenDiscontinuities;
    private double captureProcessingMs;
    private double renderProcessingMs;
    private ulong lastControlTime;
    private readonly TimeProvider time;
    public DuplicationWorkerProgress Progress { get; }
    public long OpenRequestedAt { get; private set; }
    public long? StopRequestedAt { get; private set; }
    // Access to the watchdog fault and stop deadline is serialized by the engine.
    public DuplicationFault? WatchdogFault { get; private set; }

    public DuplicationRenderLane(DuplicationDestination destination, DuplicationVolume generalVolume,
        DuplicationLatencySettings settings, bool automaticCompensation, CancellationToken sessionToken, TimeProvider time)
    {
        this.generalVolume = generalVolume;
        this.time = time;
        Progress = new(time, DuplicationOperation.Open);
        volume = destination.Volume;
        this.settings = settings;
        delayMs = destination.DelayMs;
        controller = new(settings, automaticCompensation);
        view = new(destination.EndpointId, DuplicationState.Preparing,
            Synchronization: new(default, controller.State, 0, null, 0, 0, null, null, 0, false,
                settings.TargetMs + delayMs));
        Stop = CancellationTokenSource.CreateLinkedTokenSource(sessionToken);
        Token = Stop.Token;
    }

    public CancellationTokenSource Stop { get; }
    public CancellationToken Token { get; }
    public TaskCompletionSource Completed { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    public bool IsTerminal => View.State is DuplicationState.Stopped or DuplicationState.Error;
    public DuplicationDestinationSnapshot View => Volatile.Read(ref view);
    public DuplicationDestinationSnapshot VisibleView
    {
        get
        {
            var current = View;
            if (WatchdogFault is { } fault)
                return current with
                {
                    State = IsTerminal ? DuplicationState.Error : DuplicationState.InterventionRequired,
                    Error = fault.Error,
                    Fault = fault
                };
            return Token.IsCancellationRequested && current.State is DuplicationState.Running or DuplicationState.Preparing
                ? current with { State = DuplicationState.Stopping }
                : current;
        }
    }

    public void BeginOpen()
    {
        OpenRequestedAt = time.GetTimestamp();
        Progress.Mark(DuplicationOperation.Open);
    }

    public void RequestStop()
    {
        if (IsTerminal || Token.IsCancellationRequested)
            return;
        StopRequestedAt = time.GetTimestamp();
        Stop.Cancel();
    }

    public void Expire(DuplicationFault fault)
    {
        WatchdogFault = fault;
        RequestStop();
    }

    public void Feed(byte[] packet, int frames, bool silent, bool discontinuity)
    {
        lock (bufferGate)
        {
            if (Token.IsCancellationRequested || pipe is null)
                return;
            var started = Stopwatch.GetTimestamp();
            if (discontinuity)
            {
                discontinuities++;
                pipe.SetCorrection(0);
            }
            pipe.Add(packet, frames, silent, discontinuity);
            captureProcessingMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
    }

    public void Run(IDuplicationBackend backend, DuplicationFormat sourceFormat,
        Func<DuplicationClockMetrics> readSourceClock, Action changed)
    {
        DuplicationFault? fault = null;
        IDuplicationRender? render = null;
        try
        {
            Token.ThrowIfCancellationRequested();
            render = backend.OpenRender(View.EndpointId);
            DuplicationEngine.ValidateStream(render);
            var format = render.Format;
            var capacity = format.SampleRate * (DuplicationLatencySettings.BufferMs + delayMs) / 1000;
            var bytes = new byte[Math.Min(render.Capacity, capacity) * format.FrameBytes];
            Token.ThrowIfCancellationRequested();
            Progress.Mark(DuplicationOperation.Start);
            render.Start();
            Token.ThrowIfCancellationRequested();
            render.CheckEndpoint();
            Token.ThrowIfCancellationRequested();
            lock (bufferGate)
                pipe = new(sourceFormat, format, capacity, delayMs);
            Volatile.Write(ref view, View with { State = DuplicationState.Running, Format = format, Metrics = ReadMetrics() });
            changed();

            var gain = new DuplicationGainRamp(format.SampleRate, ReadGain());
            var primed = false;
            var prefillFrames = (int)Math.Ceiling(format.SampleRate * (settings.TargetMs + delayMs) / 1000d);
            var renderClock = new DuplicationClockEstimator(format.SampleRate);
            var clock = Stopwatch.StartNew();
            long nextCheck = 0;
            while (!Token.IsCancellationRequested)
            {
                var check = clock.ElapsedMilliseconds >= nextCheck;
                if (check)
                {
                    Progress.Mark(DuplicationOperation.Validate);
                    render.CheckEndpoint();
                    renderClock.Observe(render.ReadClock(), DuplicationTime.Now);
                    nextCheck = clock.ElapsedMilliseconds + 250;
                }
                if (!Token.IsCancellationRequested)
                {
                    Progress.Mark(DuplicationOperation.Write);
                    var available = render.WritableFrames;
                    if (available < 0 || available > render.Capacity)
                        throw new DuplicationFailure(DuplicationError.PlaybackFailed);
                    if (check)
                    {
                        var now = DuplicationTime.Now;
                        var clockMetrics = renderClock.Read(now);
                        var drift = RelativeDrift(readSourceClock(), clockMetrics, now);
                        UpdateSynchronization(render, available, clockMetrics, drift, primed);
                    }
                    if (available > 0 && !Token.IsCancellationRequested)
                        primed = Render(render, bytes, available, primed, prefillFrames, ref gain, renderClock);
                }
                Token.WaitHandle.WaitOne(5);
            }
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
        catch (Exception failure)
        {
            fault = DuplicationFailure.Describe(failure, DuplicationError.PlaybackFailed,
                DuplicationComponent.Destination, Progress.Operation);
        }
        finally
        {
            // Release the managed PCM immediately even if the native driver stalls during teardown.
            var metrics = ReadMetrics(releaseBuffer: true);
            Progress.Mark(DuplicationOperation.Release);
            try { render?.Dispose(); }
            catch (Exception failure)
            {
                fault ??= DuplicationFailure.Describe(failure, DuplicationError.PlaybackFailed,
                    DuplicationComponent.Destination, DuplicationOperation.Release);
            }

            var error = fault?.Error ?? DuplicationError.None;
            Volatile.Write(ref view, View with
            {
                State = error == DuplicationError.None ? DuplicationState.Stopped : DuplicationState.Error,
                Error = error,
                Fault = fault,
                Metrics = metrics with { BufferedFrames = 0, PlaybackErrors = error == DuplicationError.PlaybackFailed ? 1 : 0 },
                Synchronization = View.Synchronization with
                {
                    Primed = false, BufferMs = 0, NativePaddingMs = null, Discontinuities = discontinuities
                }
            });
            try { changed(); }
            finally { Completed.TrySetResult(); }
        }
    }

    public void CompleteIfUnopened()
    {
        if (Completed.Task.IsCompleted)
            return;
        Volatile.Write(ref view, View with { State = DuplicationState.Stopped });
        Completed.TrySetResult();
    }

    public void DisposeCancellation() => Stop.Dispose();

    private float ReadGain() => generalVolume.Level.Gain * volume.Level.Gain;

    private bool Render(IDuplicationRender render, byte[] buffer, int frames, bool primed, int prefillFrames, ref DuplicationGainRamp gain,
        DuplicationClockEstimator renderClock)
    {
        frames = Math.Min(frames, pipe!.Capacity);
        gain.Retarget(ReadGain());
        var bytes = buffer.AsSpan(0, frames * render.Format.FrameBytes);
        // Keep native calls outside the buffer lock, including the render call below.
        lock (bufferGate)
        {
            var started = Stopwatch.GetTimestamp();
            if (seenDiscontinuities != discontinuities)
            {
                seenDiscontinuities = discontinuities;
                controller.Reset();
                renderClock.Reset();
                primed = false;
            }
            primed = pipe.RenderBlock(bytes, ref gain, prefillFrames, primed);
            renderProcessingMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        if (!Token.IsCancellationRequested)
            render.Render(buffer, frames);
        return primed;
    }

    private void UpdateSynchronization(IDuplicationRender render, int available, DuplicationClockMetrics clock, double? drift, bool primed)
    {
        var now = DuplicationTime.Now;
        var elapsed = lastControlTime == 0 ? 0 : (now - lastControlTime) / (double)DuplicationTime.UnitsPerSecond;
        lastControlTime = now;
        var paddingMs = (render.Capacity - available) * 1000d / render.Format.SampleRate;
        var streamMaximumMs = render.StreamMaximumMs;
        lock (bufferGate)
        {
            var metrics = ReadBufferMetrics();
            var bufferedMs = metrics.BufferedFrames * 1000d / render.Format.SampleRate;
            // A capture discontinuity may have arrived after Render released this lock.
            primed &= seenDiscontinuities == discontinuities;
            controller.Update(bufferedMs - delayMs, elapsed, drift, primed);
            pipe!.SetCorrection(primed || seenDiscontinuities == discontinuities ? controller.CorrectionPpm : 0);
            Volatile.Write(ref view, View with
            {
                Metrics = metrics,
                Synchronization = new(clock, controller.State, controller.CorrectionPpm, drift, discontinuities,
                    bufferedMs, paddingMs, streamMaximumMs, captureProcessingMs + renderProcessingMs,
                    primed, settings.TargetMs + delayMs)
            });
        }
    }

    private static double? RelativeDrift(DuplicationClockMetrics source, DuplicationClockMetrics destination, ulong now) =>
        source.DriftPpm is double sourcePpm && destination.DriftPpm is double destinationPpm &&
        Math.Abs((double)now - source.Timestamp100ns) <= 12_500_000
            ? ((1 + destinationPpm * 1e-6) / (1 + sourcePpm * 1e-6) - 1) * 1e6 : null;

    private DuplicationMetrics ReadMetrics(bool releaseBuffer = false)
    {
        lock (bufferGate)
        {
            var metrics = ReadBufferMetrics();
            if (releaseBuffer)
                pipe = null;
            return metrics;
        }
    }

    private DuplicationMetrics ReadBufferMetrics() => pipe is { } buffer
        ? new(buffer.Count, buffer.Capacity, buffer.Overflows, buffer.Underflows, buffer.Dropped, buffer.Missing, 0) : default;
}
