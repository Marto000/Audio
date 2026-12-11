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

    public DuplicationRenderLane(DuplicationDestination destination, DuplicationVolume generalVolume,
        DuplicationLatencySettings settings, bool automaticCompensation, CancellationToken sessionToken)
    {
        this.generalVolume = generalVolume;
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
            return Token.IsCancellationRequested && current.State is DuplicationState.Running or DuplicationState.Preparing
                ? current with { State = DuplicationState.Stopping }
                : current;
        }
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
        var error = DuplicationError.None;
        try
        {
            Token.ThrowIfCancellationRequested();
            using var render = backend.OpenRender(View.EndpointId);
            DuplicationEngine.ValidateStream(render);
            var format = render.Format;
            var bytes = new byte[render.Capacity * format.FrameBytes];
            Token.ThrowIfCancellationRequested();
            render.Start();
            Token.ThrowIfCancellationRequested();
            lock (bufferGate)
                pipe = new(sourceFormat, format,
                    format.SampleRate * (DuplicationLatencySettings.BufferMs + delayMs) / 1000, delayMs);
            Volatile.Write(ref view, View with { State = DuplicationState.Running, Format = format, Metrics = ReadMetrics() });
            changed();

            var gain = new DuplicationGainRamp(format.SampleRate, ReadGain());
            var primed = false;
            var prefillFrames = format.SampleRate * (settings.TargetMs + delayMs) / 1000;
            var renderClock = new DuplicationClockEstimator(format.SampleRate);
            var clock = Stopwatch.StartNew();
            long nextCheck = 0;
            while (!Token.IsCancellationRequested)
            {
                primed = Render(render, bytes, primed, prefillFrames, ref gain, renderClock);
                if (clock.ElapsedMilliseconds >= nextCheck && !Token.IsCancellationRequested)
                {
                    render.CheckEndpoint();
                    var now = DuplicationTime.Now;
                    renderClock.Observe(render.ReadClock(), now);
                    var clockMetrics = renderClock.Read(now);
                    var source = readSourceClock();
                    var relativeDrift = RelativeDrift(source, clockMetrics, now);
                    UpdateSynchronization(render, clockMetrics, relativeDrift, primed);
                    nextCheck = clock.ElapsedMilliseconds + 250;
                }
                Token.WaitHandle.WaitOne(5);
            }
        }
        catch (OperationCanceledException) when (Token.IsCancellationRequested) { }
        catch (DuplicationFailure failure) { error = failure.Error; }
        catch (Exception) { error = DuplicationError.PlaybackFailed; }
        finally
        {
            var metrics = ReadMetrics(releaseBuffer: true);
            Volatile.Write(ref view, View with
            {
                State = error == DuplicationError.None ? DuplicationState.Stopped : DuplicationState.Error,
                Error = error,
                Metrics = metrics with { BufferedFrames = 0, PlaybackErrors = error == DuplicationError.PlaybackFailed ? 1 : 0 },
                Synchronization = View.Synchronization with { Primed = false }
            });
            changed();
            Completed.TrySetResult();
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

    private bool Render(IDuplicationRender render, byte[] buffer, bool primed, int prefillFrames, ref DuplicationGainRamp gain,
        DuplicationClockEstimator renderClock)
    {
        var frames = render.WritableFrames;
        if (frames < 0 || frames > render.Capacity)
            throw new DuplicationFailure(DuplicationError.PlaybackFailed);
        if (frames == 0 || Token.IsCancellationRequested)
            return primed;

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
            if (primed || pipe!.Count >= prefillFrames)
                primed = pipe!.Take(bytes, ref gain);
            else
            {
                pipe.WriteSilence(bytes);
                gain.Advance(frames);
            }
            renderProcessingMs = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        }
        if (!Token.IsCancellationRequested)
            render.Render(buffer, frames);
        return primed;
    }

    private void UpdateSynchronization(IDuplicationRender render, DuplicationClockMetrics clock, double? drift, bool primed)
    {
        var now = DuplicationTime.Now;
        var elapsed = lastControlTime == 0 ? 0 : (now - lastControlTime) / (double)DuplicationTime.UnitsPerSecond;
        lastControlTime = now;
        var available = render.WritableFrames;
        double? paddingMs = available >= 0 && available <= render.Capacity
            ? (render.Capacity - available) * 1000d / render.Format.SampleRate : null;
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
                    bufferedMs, paddingMs, render.StreamMaximumMs, captureProcessingMs + renderProcessingMs,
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
