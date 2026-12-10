using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal interface IDuplicationBackend
{
    IDuplicationStream Open(DuplicationRequest request, CancellationToken token);
}

internal interface IDuplicationStream : IDisposable
{
    DuplicationFormat SourceFormat { get; }
    DuplicationFormat DestinationFormat { get; }
    int CaptureCapacity { get; }
    int RenderCapacity { get; }
    void Start(CancellationToken token);
    void CheckEndpoints();
    int Capture(byte[] buffer, out bool silent, out bool discontinuity);
    int WritableFrames { get; }
    void Render(byte[] buffer, int frames);
}

internal sealed class DuplicationFailure(DuplicationError error, Exception? inner = null) : Exception(error.ToString(), inner)
{
    public DuplicationError Error { get; } = error;
}

public sealed class DuplicationEngine : IAudioDuplication
{
    private readonly object gate = new();
    private readonly IDuplicationBackend? backend;
    private DuplicationSnapshot snapshot = new(DuplicationState.Stopped);
    private CancellationTokenSource? active;
    private Task? worker;

    public DuplicationEngine(bool validationEnabled) : this(validationEnabled ? new WindowsDuplicationBackend() : null) { }
    internal DuplicationEngine(IDuplicationBackend? backend) => this.backend = backend;

    public bool IsEnabled => backend is not null;
    public DuplicationSnapshot Snapshot => Volatile.Read(ref snapshot);

    public Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default)
    {
        lock (gate)
        {
            if (active is not null)
                return Task.FromResult(new DuplicationResult(false, DuplicationError.Busy));

            var error = !IsEnabled ? DuplicationError.Disabled :
                string.IsNullOrWhiteSpace(request.SourceId) || string.IsNullOrWhiteSpace(request.DestinationId) ?
                    DuplicationError.InvalidEndpoints :
                StringComparer.OrdinalIgnoreCase.Equals(request.SourceId, request.DestinationId) ?
                    DuplicationError.SameEndpoint : token.IsCancellationRequested ? DuplicationError.Cancelled : DuplicationError.None;
            if (error != DuplicationError.None)
            {
                Publish(new(DuplicationState.Error, error));
                return Task.FromResult(new DuplicationResult(false, error));
            }

            var ready = new TaskCompletionSource<DuplicationResult>(TaskCreationOptions.RunContinuationsAsynchronously);
            var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token);
            active = cancellation;
            Publish(new(DuplicationState.Preparing));
            worker = Task.Run(() => Run(request, cancellation, ready));
            return ready.Task;
        }
    }

    public Task StopAsync()
    {
        lock (gate)
        {
            if (active is null)
                return Task.CompletedTask;
            Publish(Snapshot with { State = DuplicationState.Stopping });
            active.Cancel();
            return worker!;
        }
    }

    private void Run(DuplicationRequest request, CancellationTokenSource cancellation,
        TaskCompletionSource<DuplicationResult> ready)
    {
        var token = cancellation.Token;
        DuplicationPcmBuffer? pipe = null;
        DuplicationFormat? source = null;
        DuplicationFormat? destination = null;
        var clock = new Stopwatch();
        var error = DuplicationError.None;
        try
        {
            token.ThrowIfCancellationRequested();
            using var stream = backend!.Open(request, token);
            source = stream.SourceFormat;
            destination = stream.DestinationFormat;
            if (!source.Value.Supported || !destination.Value.Supported ||
                stream.CaptureCapacity is <= 0 || stream.CaptureCapacity > source.Value.SampleRate ||
                stream.RenderCapacity is <= 0 || stream.RenderCapacity > destination.Value.SampleRate)
                throw new DuplicationFailure(DuplicationError.UnsupportedFormat);

            pipe = new(source.Value, destination.Value, destination.Value.SampleRate / 5);
            var capture = new byte[stream.CaptureCapacity * source.Value.FrameBytes];
            var render = new byte[stream.RenderCapacity * destination.Value.FrameBytes];
            token.ThrowIfCancellationRequested();
            stream.Start(token);
            lock (gate)
            {
                token.ThrowIfCancellationRequested();
                Publish(new(DuplicationState.Running, Metrics: Metrics(pipe, clock, error), SourceFormat: source,
                    DestinationFormat: destination));
                ready.TrySetResult(new(true));
            }

            clock.Start();
            long nextCheck = 0;
            var primed = false;
            var prefillFrames = destination.Value.SampleRate / 50;
            while (!token.IsCancellationRequested)
            {
                for (var packet = 0; packet < 16 && !token.IsCancellationRequested; packet++)
                {
                    var frames = Capture(stream, capture, out var silent, out var discontinuity);
                    if (frames == 0)
                        break;
                    if (frames < 0 || frames > stream.CaptureCapacity)
                        throw new DuplicationFailure(DuplicationError.CaptureFailed);
                    pipe.Add(capture, frames, silent, discontinuity);
                }

                if (!token.IsCancellationRequested)
                    primed = Render(stream, pipe, render, destination.Value.FrameBytes, primed, prefillFrames);

                if (clock.ElapsedMilliseconds >= nextCheck)
                {
                    stream.CheckEndpoints();
                    lock (gate)
                    {
                        if (!token.IsCancellationRequested)
                            Publish(Snapshot with { Metrics = Metrics(pipe, clock, error) });
                    }
                    nextCheck = clock.ElapsedMilliseconds + 250;
                }

                token.WaitHandle.WaitOne(5);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (DuplicationFailure failure) { error = failure.Error; }
        catch (Exception) { error = DuplicationError.InitializationFailed; }
        finally
        {
            clock.Stop();
            lock (gate)
            {
                Publish(new(error == DuplicationError.None ? DuplicationState.Stopped : DuplicationState.Error,
                    error, Metrics(pipe, clock, error), source, destination));
                active = null;
                cancellation.Dispose();
                ready.TrySetResult(new(false, error == DuplicationError.None ? DuplicationError.Cancelled : error));
            }
        }
    }

    private static int Capture(IDuplicationStream stream, byte[] capture, out bool silent, out bool discontinuity)
    {
        try { return stream.Capture(capture, out silent, out discontinuity); }
        catch (DuplicationFailure) { throw; }
        catch (Exception failure) { throw new DuplicationFailure(DuplicationError.CaptureFailed, failure); }
    }

    private static bool Render(IDuplicationStream stream, DuplicationPcmBuffer pipe, byte[] buffer, int frameBytes,
        bool primed, int prefillFrames)
    {
        try
        {
            var frames = stream.WritableFrames;
            if (frames < 0 || frames > stream.RenderCapacity)
                throw new DuplicationFailure(DuplicationError.PlaybackFailed);
            if (frames == 0)
                return primed;

            var pcm = buffer.AsSpan(0, frames * frameBytes);
            if (primed || pipe.Count >= prefillFrames)
                primed = pipe.Take(pcm);
            else
                pipe.WriteSilence(pcm);
            stream.Render(buffer, frames);
            return primed;
        }
        catch (DuplicationFailure) { throw; }
        catch (Exception failure) { throw new DuplicationFailure(DuplicationError.PlaybackFailed, failure); }
    }

    private void Publish(DuplicationSnapshot value) => Volatile.Write(ref snapshot, value);

    private static DuplicationMetrics Metrics(DuplicationPcmBuffer? pipe, Stopwatch clock, DuplicationError error) =>
        new(pipe?.Count ?? 0, pipe?.Capacity ?? 0, pipe?.Overflows ?? 0, pipe?.Underflows ?? 0,
            pipe?.Dropped ?? 0, pipe?.Missing ?? 0, clock.Elapsed,
            error == DuplicationError.CaptureFailed ? 1 : 0, error == DuplicationError.PlaybackFailed ? 1 : 0);
}
