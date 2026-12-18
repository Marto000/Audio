using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed class VirtualMicrophoneSession(IVirtualMicrophoneTransport transport, CancellationTokenSource stop)
    : IProcessedAudioSink
{
    private readonly TaskCompletionSource<VirtualMicrophoneBuffer> ready =
        new(TaskCreationOptions.RunContinuationsAsynchronously);
    // Two coalesced Windows timers can otherwise contend on nearly every synthetic burst.
    // The output clock still determines writable space. A missed pulse falls back to silence.
    private readonly AutoResetEvent? batchReady = transport.WakeOnCaptureBatch ? new(false) : null;
    private VirtualMicrophoneBuffer? queue;
    private VirtualMicrophoneMetrics metrics;
    private VirtualDriverMetrics? driverMetrics;
    private readonly object stateGate = new();
    private VirtualMicrophoneState state = VirtualMicrophoneState.Preparing;
    private int error;
    private long progress = Stopwatch.GetTimestamp();
    private long commitEpoch;
    private ulong commitDeadline;

    public VirtualMicrophoneError Error => (VirtualMicrophoneError)Volatile.Read(ref error);
    public long Progress => Volatile.Read(ref progress);
    public IDisposable Reserve() => transport.Reserve();

    public VirtualMicrophoneSnapshot Snapshot
    {
        get { lock (stateGate) return new(state, Error, metrics, transport.Proprietary, driverMetrics); }
    }

    public Task Start(MicrophoneFormat format)
    {
        var source = new DuplicationFormat(format.SampleRate, format.Channels, 32, 32, PcmEncoding.Float);
        if (!source.Supported || (format.ChannelMask != 0 && format.ChannelMask != (format.Channels == 1 ? 4u : 3u)))
            throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnsupportedFormat);
        return Task.Factory.StartNew(() => Render(source), CancellationToken.None,
            TaskCreationOptions.LongRunning, TaskScheduler.Default);
    }

    public void WaitUntilReady() => queue = ready.Task.WaitAsync(stop.Token).GetAwaiter().GetResult();

    public void Invalidate() => queue?.Invalidate();

    public void Write(ReadOnlySpan<float> samples, MicrophonePacket packet)
    {
        if (!stop.IsCancellationRequested)
            queue?.Add(samples, packet, DuplicationTime.Now);
    }

    public void CaptureBatchComplete() => batchReady?.Set();

    public void Clear()
    {
        batchReady?.Dispose();
        queue?.Clear();
    }

    private void Render(DuplicationFormat source)
    {
        var token = stop.Token;
        IVirtualMicrophoneOutput? output = null;
        byte[]? pcm = null;
        try
        {
            token.ThrowIfCancellationRequested();
            output = transport.Open(token);
            var format = output.Format;
            if (!format.Supported || output.Capacity <= 0 ||
                output.Capacity > format.SampleRate * VirtualMicrophoneBuffer.MaximumMs / 1000)
                throw new VirtualMicrophoneFailure(VirtualMicrophoneError.UnsupportedFormat);

            var buffer = new VirtualMicrophoneBuffer(source, format, lowLatency: transport.Proprietary);
            var blockFrames = Math.Min(output.Capacity, format.SampleRate / 100);
            pcm = new byte[blockFrames * format.FrameBytes];
            var canCommit = () => !token.IsCancellationRequested && buffer.Epoch == commitEpoch &&
                DuplicationTime.Now < commitDeadline;
            token.ThrowIfCancellationRequested();
            output.CheckEndpoint();
            token.ThrowIfCancellationRequested();
            output.Start();
            token.ThrowIfCancellationRequested();
            var lastCheck = Stopwatch.GetTimestamp();
            Volatile.Write(ref progress, lastCheck);
            Publish(false, default, output.DriverMetrics);
            ready.TrySetResult(buffer);

            WaitHandle[]? wake = batchReady is null ? null : [token.WaitHandle, batchReady];
            while (!token.IsCancellationRequested)
            {
                if (Stopwatch.GetElapsedTime(lastCheck) >= TimeSpan.FromMilliseconds(250))
                {
                    lastCheck = Stopwatch.GetTimestamp();
                    output.CheckEndpoint();
                }

                var available = output.GetWritableFrames();
                if (available < 0 || available > output.Capacity)
                    throw new VirtualMicrophoneFailure(VirtualMicrophoneError.Output);
                // A timer wake can arrive late. Fill the space already reported by the endpoint
                // in bounded writes without waiting an extra timer tick for each 10 ms block.
                while (available > 0 && !token.IsCancellationRequested)
                {
                    var clock = output.ReadClock();
                    var frames = Math.Min(available, blockFrames);
                    var now = DuplicationTime.Now;
                    var block = buffer.Take(pcm.AsSpan(0, frames * format.FrameBytes), clock, output.Capacity - available, now);
                    commitEpoch = block.Epoch;
                    var age = (ulong)Math.Clamp(Math.Ceiling(block.Metrics.OldestMs * 10000), 0, Math.Min((double)now, VirtualDriverProtocol.MaximumAge));
                    var admission = now - age;
                    commitDeadline = admission + VirtualDriverProtocol.MaximumAge;
                    if (!token.IsCancellationRequested)
                        output.WriteTimed(pcm, frames, block.Silent, admission, commitDeadline, canCommit);
                    Array.Clear(pcm);
                    Volatile.Write(ref progress, Stopwatch.GetTimestamp());
                    Publish(block.Primed, block.Metrics, output.DriverMetrics);
                    available -= frames;
                }
                if (wake is null)
                    token.WaitHandle.WaitOne(5);
                else
                    WaitHandle.WaitAny(wake, transport.Proprietary ? 10 : 25);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (VirtualMicrophoneFailure failure) { Fail(failure.Error); }
        catch (Exception) { Fail(VirtualMicrophoneError.Output); }
        finally
        {
            if (pcm is not null)
                Array.Clear(pcm);
            try { output?.Dispose(); }
            catch (Exception) { Fail(VirtualMicrophoneError.Release); }
            ready.TrySetCanceled(token);
        }
    }

    private void Fail(VirtualMicrophoneError failure)
    {
        Interlocked.CompareExchange(ref error, (int)failure, (int)VirtualMicrophoneError.None);
        stop.Cancel();
    }

    private void Publish(bool primed, VirtualMicrophoneMetrics counters, VirtualDriverMetrics? native)
    {
        lock (stateGate)
        {
            metrics = counters;
            driverMetrics = native;
            state = primed ? VirtualMicrophoneState.Sending : VirtualMicrophoneState.Priming;
        }
    }
}
