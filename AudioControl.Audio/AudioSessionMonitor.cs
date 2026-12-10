using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using AudioControl.Core;

namespace AudioControl.Audio;

public sealed class AudioSessionMonitor : IAudioSessionMonitor
{
    private static readonly TimeSpan MeterInterval = TimeSpan.FromMilliseconds(125);
    private static readonly IReadOnlyDictionary<AudioSessionKey, int> NoPeaks = new Dictionary<AudioSessionKey, int>();
    private readonly Func<Action, IAudioSessionSource> createSource;
    private readonly Action<string, Exception> report;
    private readonly bool initializeCom;
    private readonly Channel<byte> signals = Channel.CreateBounded<byte>(1);
    private IReadOnlyList<AudioSessionEndpoint> endpoints = [];
    private int observing;
    private int inventoryDirty = 1;
    private int forceEnumeration = 1;
    private int meterEnabled;
    private int meterDue;

    public AudioSessionMonitor(IAudioProcessResolver resolver, Action<string, Exception> report)
        : this(changed => new WindowsAudioSessionSource(resolver, changed, report), report, initializeCom: true) { }

    internal AudioSessionMonitor(Func<Action, IAudioSessionSource> createSource, Action<string, Exception> report,
        bool initializeCom = false)
    {
        this.createSource = createSource;
        this.report = report;
        this.initializeCom = initializeCom;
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

        worker.Start();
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
        var comInitialized = false;
        Exception? failure = null;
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
                    timer.Change(enabled ? MeterInterval : Timeout.InfiniteTimeSpan,
                        enabled ? MeterInterval : Timeout.InfiniteTimeSpan);
                    measuring = enabled;
                    Interlocked.Exchange(ref meterDue, enabled ? 1 : 0);
                    peaks = NoPeaks;
                    publish = true;
                }

                if (Interlocked.Exchange(ref inventoryDirty, 0) != 0)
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

                    if (inventory.HasErrors != next.HasErrors || !inventory.Sessions.SequenceEqual(next.Sessions))
                        inventory = next;

                    publish = true;
                }

                if (Interlocked.Exchange(ref meterDue, 0) != 0 && enabled && source is not null)
                {
                    var sample = source.ReadPeaks();
                    if (Volatile.Read(ref meterEnabled) != 0 && !SamePeaks(peaks, sample))
                    {
                        peaks = sample;
                        publish = true;
                    }
                }

                if (Volatile.Read(ref meterEnabled) == 0)
                    peaks = NoPeaks;

                if (publish)
                    output.TryWrite(new(inventory, peaks));
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { failure = error; }
        finally
        {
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

    private void InventoryChanged()
    {
        Interlocked.Exchange(ref inventoryDirty, 1);
        Signal();
    }

    private void Signal() => signals.Writer.TryWrite(0);

    private static bool SamePeaks(IReadOnlyDictionary<AudioSessionKey, int> first,
        IReadOnlyDictionary<AudioSessionKey, int> second) =>
        first.Count == second.Count && second.All(pair => first.TryGetValue(pair.Key, out var value) && value == pair.Value);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern int CoInitializeEx(nint reserved, uint flags);

    [DllImport("ole32.dll", ExactSpelling = true)]
    private static extern void CoUninitialize();
}

internal interface IAudioSessionSource : IDisposable
{
    AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> endpoints, bool forceEnumeration);
    IReadOnlyDictionary<AudioSessionKey, int> ReadPeaks();
}
