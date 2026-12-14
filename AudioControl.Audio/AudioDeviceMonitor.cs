using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Threading.Channels;
using AudioControl.Core;

namespace AudioControl.Audio;

public sealed class AudioDeviceMonitor : IAudioDeviceMonitor
{
    private static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(5);
    private readonly Func<Action, IAudioDeviceSource> createSource;
    private readonly Action<string, Exception> report;
    private readonly Channel<bool> requests = Channel.CreateBounded<bool>(1);
    private int watching;

    public AudioDeviceMonitor(Action<string, Exception> report)
    {
        this.report = report;
        createSource = refresh => new CoreAudioDeviceSource(refresh, report, WriteContext);
    }

    internal Guid WriteContext { get; } = Guid.NewGuid();

    internal AudioDeviceMonitor(Func<Action, IAudioDeviceSource> createSource, Action<string, Exception> report)
    {
        this.createSource = createSource;
        this.report = report;
    }

    private Timer? levelRefresh;

    // Own callbacks are filtered by context. Reconcile once after a burst of local readbacks.
    internal void RefreshAfterLevelChange()
    {
        try { Volatile.Read(ref levelRefresh)?.Change(100, Timeout.Infinite); }
        catch (ObjectDisposedException) { } // The observer has stopped.
    }

    public void Refresh() => requests.Writer.TryWrite(true);

    public async IAsyncEnumerable<AudioDeviceSnapshot> WatchAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken)
    {
        if (Interlocked.Exchange(ref watching, 1) != 0)
            throw new InvalidOperationException("The audio monitor already has an observer.");

        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var results = Channel.CreateBounded<AudioDeviceSnapshot>(new BoundedChannelOptions(1)
        {
            FullMode = BoundedChannelFullMode.DropOldest
        });
        var worker = Task.Run(() => MonitorAsync(results.Writer, lifetime.Token));
        try
        {
            await foreach (var snapshot in results.Reader.ReadAllAsync(cancellationToken).ConfigureAwait(false))
                yield return snapshot;
        }
        finally
        {
            lifetime.Cancel();
            try { await worker.ConfigureAwait(false); }
            finally { Volatile.Write(ref watching, 0); }
        }
    }

    private async Task MonitorAsync(ChannelWriter<AudioDeviceSnapshot> results, CancellationToken token)
    {
        IAudioDeviceSource? source = null;
        Exception? unexpected = null;
        using var timer = new Timer(_ => Refresh());
        using var levels = new Timer(_ => Refresh());
        Volatile.Write(ref levelRefresh, levels);
        try
        {
            Refresh();
            await foreach (var _ in requests.Reader.ReadAllAsync(token).ConfigureAwait(false))
            {
                token.ThrowIfCancellationRequested();
                AudioDeviceSnapshot snapshot;
                try
                {
                    source ??= createSource(Refresh);
                    snapshot = source.Read();
                    if (snapshot.Issues.HasFlag(AudioReadIssues.Unavailable))
                    {
                        source.Dispose();
                        source = null;
                    }
                }
                catch (Exception error) when (IsReadFailure(error))
                {
                    report("audio.enumerate", error);
                    source?.Dispose();
                    source = null;
                    snapshot = new([], AudioReadIssues.Unavailable | AudioReadIssues.Polling);
                }

                timer.Change(snapshot.Issues.HasFlag(AudioReadIssues.Polling) ? RetryInterval : Timeout.InfiniteTimeSpan,
                    Timeout.InfiniteTimeSpan);
                results.TryWrite(snapshot);
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { }
        catch (Exception error) { unexpected = error; }
        finally
        {
            Volatile.Write(ref levelRefresh, null);
            try { source?.Dispose(); }
            finally { results.TryComplete(unexpected); }
        }
    }

    internal static bool IsReadFailure(Exception error) => error is COMException or UnauthorizedAccessException
        or InvalidCastException or NotSupportedException;

    internal static int? ToPercent(float scalar) => float.IsFinite(scalar)
        ? (int)Math.Round(Math.Clamp(scalar, 0f, 1f) * 100f, MidpointRounding.AwayFromZero)
        : null;
}

internal interface IAudioDeviceSource : IDisposable
{
    AudioDeviceSnapshot Read();
}
