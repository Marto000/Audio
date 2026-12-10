using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed class DuplicationRenderLane
{
    private readonly object bufferGate = new();
    private readonly DuplicationVolume generalVolume;
    private readonly DuplicationVolume volume;
    private DuplicationPcmBuffer? pipe;
    private DuplicationDestinationSnapshot view;

    public DuplicationRenderLane(DuplicationDestination destination, DuplicationVolume generalVolume, CancellationToken sessionToken)
    {
        this.generalVolume = generalVolume;
        volume = destination.Volume;
        view = new(destination.EndpointId, DuplicationState.Preparing);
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
            if (!Token.IsCancellationRequested)
                pipe?.Add(packet, frames, silent, discontinuity);
        }
    }

    public void Run(IDuplicationBackend backend, DuplicationFormat sourceFormat, Action changed)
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
                pipe = new(sourceFormat, format, format.SampleRate / 5);
            Volatile.Write(ref view, View with { State = DuplicationState.Running, Format = format, Metrics = ReadMetrics() });
            changed();

            var gain = new DuplicationGainRamp(format.SampleRate, ReadGain());
            var primed = false;
            var prefillFrames = format.SampleRate / 50;
            var clock = Stopwatch.StartNew();
            long nextCheck = 0;
            while (!Token.IsCancellationRequested)
            {
                primed = Render(render, bytes, primed, prefillFrames, ref gain);
                if (clock.ElapsedMilliseconds >= nextCheck && !Token.IsCancellationRequested)
                {
                    render.CheckEndpoint();
                    Volatile.Write(ref view, View with { Metrics = ReadMetrics() });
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
                Metrics = metrics with { BufferedFrames = 0, PlaybackErrors = error == DuplicationError.PlaybackFailed ? 1 : 0 }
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

    private bool Render(IDuplicationRender render, byte[] buffer, bool primed, int prefillFrames, ref DuplicationGainRamp gain)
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
            if (primed || pipe!.Count >= prefillFrames)
                primed = pipe!.Take(bytes, ref gain);
            else
            {
                pipe.WriteSilence(bytes);
                gain.Advance(frames);
            }
        }
        if (!Token.IsCancellationRequested)
            render.Render(buffer, frames);
        return primed;
    }

    private DuplicationMetrics ReadMetrics(bool releaseBuffer = false)
    {
        lock (bufferGate)
        {
            var metrics = pipe is { } buffer ? new DuplicationMetrics(buffer.Count, buffer.Capacity, buffer.Overflows,
                buffer.Underflows, buffer.Dropped, buffer.Missing, 0) : default;
            if (releaseBuffer)
                pipe = null;
            return metrics;
        }
    }
}
