using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using AudioControl.Core;

namespace AudioControl.Audio;

public sealed class AudioSessionMonitor : IAudioSessionMonitor, IAudioSessionControl, ISessionStartPolicy
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan MeterInterval = TimeSpan.FromMilliseconds(125);
    private static readonly IReadOnlyDictionary<AudioSessionKey, int> NoPeaks = new Dictionary<AudioSessionKey, int>();
    private readonly Func<Action, IAudioSessionSource> createSource;
    private readonly Action<string, Exception> report;
    private readonly bool initializeCom;
    private readonly Channel<byte> signals = Channel.CreateBounded<byte>(1);
    private IReadOnlyList<AudioSessionEndpoint> endpoints = [];
    private readonly object operationGate = new();
    private readonly Queue<WriteRequest> operations = new();
    private bool acceptingOperations;
    private long revision;
    private int observing;
    private int inventoryDirty = 1;
    private int forceEnumeration = 1;
    private int meterEnabled;
    private int meterDue;

    private readonly SessionStartPolicy starts = new();

    public AudioSessionMonitor(IAudioProcessResolver resolver, Action<string, Exception> report)
    {
        this.report = report;
        initializeCom = true;
        createSource = changed => new WindowsAudioSessionSource(resolver, changed, report, starts);
    }

    public void ConfigureNewSessions(bool enabled, VolumePolicy policy) => starts.Configure(enabled, policy);

    internal AudioSessionMonitor(Func<Action, IAudioSessionSource> createSource, Action<string, Exception> report,
        bool initializeCom = false)
    {
        this.createSource = createSource;
        this.report = report;
        this.initializeCom = initializeCom;
    }

    public Task<AudioSessionOperation> SetVolumeAsync(IReadOnlyList<AudioSessionTarget> targets, int percent) =>
        Enqueue(targets, percent);

    public Task<AudioSessionOperation> ToggleMuteAsync(IReadOnlyList<AudioSessionTarget> targets) =>
        Enqueue(targets, null);

    private Task<AudioSessionOperation> Enqueue(IReadOnlyList<AudioSessionTarget> targets, int? percent)
    {
        var request = new WriteRequest(targets.Distinct().ToArray(), percent);
        lock (operationGate)
        {
            if (!acceptingOperations)
                return Task.FromException<AudioSessionOperation>(new InvalidOperationException("The session monitor is unavailable."));
            operations.Enqueue(request);
        }
        Signal();
        return request.Completion.Task;
    }

    private WriteRequest? TakeOperation()
    {
        lock (operationGate)
        {
            if (!operations.TryDequeue(out var request))
                return null;
            if (operations.Count > 0)
                Signal();
            return request;
        }
    }

    public void SetEndpoints(IReadOnlyList<AudioSessionEndpoint> value)
    {
        if (Volatile.Read(ref endpoints).SequenceEqual(value))
            return;

        Volatile.Write(ref endpoints, value.ToArray());
        InventoryChanged();
    }

    public void Refresh()
    {
        Interlocked.Exchange(ref forceEnumeration, 1);
        InventoryChanged();
    }

    public void SetMeteringEnabled(bool enabled)
    {
        if (Interlocked.Exchange(ref meterEnabled, enabled ? 1 : 0) != (enabled ? 1 : 0))
            Signal();
    }

    public async IAsyncEnumerable<AudioMixerSnapshot> WatchAsync([EnumeratorCancellation] CancellationToken token)
    {
        if (Interlocked.CompareExchange(ref observing, 1, 0) != 0)
            throw new InvalidOperationException("The session monitor already has an observer.");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(token);
        var results = Channel.CreateBounded<AudioMixerSnapshot>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var worker = new Thread(() =>
        {
            try { Run(results.Writer, lifetime.Token); }
            finally { complete.TrySetResult(); }
        }) { IsBackground = true, Name = "AudioControl session monitor" };
        if (initializeCom)
            worker.SetApartmentState(ApartmentState.MTA);

        lock (operationGate)
        {
            try { worker.Start(); }
            catch
            {
                Volatile.Write(ref observing, 0);
                throw;
            }
            acceptingOperations = true;
        }
        try
        {
            await foreach (var snapshot in results.Reader.ReadAllAsync(token).ConfigureAwait(false))
                yield return snapshot;
        }
        finally
        {
            lifetime.Cancel();
            await complete.Task.ConfigureAwait(false);
            Volatile.Write(ref observing, 0);
        }
    }

    private void Run(ChannelWriter<AudioMixerSnapshot> output, CancellationToken token)
    {
        IAudioSessionSource? source = null;
        WriteRequest? current = null;
        var comInitialized = false;
        Exception? failure = null;
        using var retry = new Timer(_ => Refresh());
        using var timer = new Timer(_ =>
        {
            if (Volatile.Read(ref meterEnabled) == 0)
                return;

            Interlocked.Exchange(ref meterDue, 1);
            Signal();
        });
        try
        {
            if (initializeCom)
            {
                CoreAudioInterop.Check(CoInitializeEx(0, 0));
                comInitialized = true;
            }

            var inventory = new AudioSessionInventory([]);
            var peaks = NoPeaks;
            var sample = new Dictionary<AudioSessionKey, int>();
            var measuring = false;
            Refresh();
            while (!token.IsCancellationRequested)
            {
                signals.Reader.ReadAsync(token).AsTask().GetAwaiter().GetResult();
                token.ThrowIfCancellationRequested();
                var enabled = Volatile.Read(ref meterEnabled) != 0;
                var publish = false;
                if (enabled != measuring)
                {
                    timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    measuring = enabled;
                    Interlocked.Exchange(ref meterDue, enabled ? 1 : 0);
                    peaks = NoPeaks;
                    publish = true;
                }

                current = TakeOperation();
                IReadOnlyList<AudioSessionWriteResult>? writes = null;
                if (current is not null)
                {
                    writes = SessionVolumeOperation.Apply(current.Targets, current.Percent,
                        target => Volatile.Read(ref endpoints).Any(endpoint => endpoint.Id == target.Key.EndpointId)
                            ? source?.Resolve(target) : null, report);
                }

                if (Interlocked.Exchange(ref inventoryDirty, 0) != 0 || current is not null)
                {
                    var force = Interlocked.Exchange(ref forceEnumeration, 0) != 0;
                    AudioSessionInventory next;
                    try
                    {
                        source ??= createSource(InventoryChanged);
                        next = source.Read(Volatile.Read(ref endpoints), force);
                    }
                    catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
                    {
                        report("audio.sessions.read", error);
                        source?.Dispose();
                        source = null;
                        next = new([], HasErrors: true);
                    }

                    retry.Change(next.HasErrors ? RetryInterval : Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                    if (enabled && next.Sessions.Count == 0)
                    {
                        timer.Change(Timeout.InfiniteTimeSpan, Timeout.InfiniteTimeSpan);
                        peaks = NoPeaks;
                    }
                    else if (enabled && inventory.Sessions.Count == 0)
                        Interlocked.Exchange(ref meterDue, 1);

                    if (current is not null || inventory.Revision == 0 || inventory.HasErrors != next.HasErrors ||
                        !inventory.Sessions.SequenceEqual(next.Sessions))
                        inventory = next with { Revision = ++revision };

                    publish = true;
                }

                if (Interlocked.Exchange(ref meterDue, 0) != 0 && enabled && inventory.Sessions.Count != 0 &&
                    Volatile.Read(ref meterEnabled) != 0)
                {
                    sample.Clear();
                    source?.ReadPeaks(sample);
                    // Schedule from the end of the read, so a delayed write cannot cause a burst of meter updates.
                    timer.Change(MeterInterval, Timeout.InfiniteTimeSpan);
                    if (Volatile.Read(ref meterEnabled) != 0 && !SamePeaks(peaks, sample))
                    {
                        // Published dictionaries belong to readers and must never be refilled.
                        peaks = sample;
                        sample = new(sample.Count);
                        publish = true;
                    }
                }

                if (Volatile.Read(ref meterEnabled) == 0)
                    peaks = NoPeaks;

                if (publish)
                    output.TryWrite(new(inventory, peaks));

                if (current is not null)
                {
                    current.Completion.TrySetResult(new(writes!, inventory));
                    current = null;
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { failure = error; }
        finally
        {
            lock (operationGate)
            {
                acceptingOperations = false;
                var error = failure ?? new InvalidOperationException("The session monitor has stopped.");
                current?.Completion.TrySetException(error);
                while (operations.TryDequeue(out var pending))
                    pending.Completion.TrySetException(error);
            }
            try { source?.Dispose(); }
            catch (Exception error) { failure ??= error; }
            finally
            {
                if (comInitialized)
                    CoUninitialize();

                output.TryComplete(failure);
            }
        }
    }

    private sealed record WriteRequest(AudioSessionTarget[] Targets, int? Percent)
    {
        public TaskCompletionSource<AudioSessionOperation> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    private void InventoryChanged()
    {
        Interlocked.Exchange(ref inventoryDirty, 1);
        Signal();
    }

    private void Signal() => signals.Writer.TryWrite(0);

    private static bool SamePeaks(IReadOnlyDictionary<AudioSessionKey, int> first,
        Dictionary<AudioSessionKey, int> second)
    {
        if (first.Count != second.Count)
            return false;
        foreach (var (key, peak) in second)
            if (!first.TryGetValue(key, out var previous) || previous != peak)
                return false;
        return true;
    }

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
}

internal interface IAudioSessionSource : IDisposable
{
    AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> endpoints, bool forceEnumeration);
    void ReadPeaks(Dictionary<AudioSessionKey, int> peaks);
    ISessionVolume? Resolve(AudioSessionTarget target) => null;
}
