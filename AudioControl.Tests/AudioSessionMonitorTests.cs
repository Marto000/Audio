using AudioControl.Audio;
using AudioControl.Core;
using static AudioControl.Tests.AudioSessionGroupingTests;

namespace AudioControl.Tests;

public sealed class AudioSessionMonitorTests
{
    [Fact]
    public async Task EnumeratesAndReflectsCreationVolumeMuteExpiryAndEndpointRemoval()
    {
        var endpointA = new AudioSessionEndpoint("a", "Speakers");
        var endpointB = new AudioSessionEndpoint("b", "Headphones");
        var source = new FakeSource();
        var monitor = Create(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        monitor.SetEndpoints([endpointA, endpointB]);
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        Assert.Empty((await Next(updates)).Inventory.Sessions);
        Assert.True(source.IsSubscribed);

        var first = Session("first");
        var second = Session("second", "b", state: AudioStreamState.Inactive);
        source.Publish(first, second);
        Assert.Equal(new[] { first, second }, (await Next(updates)).Inventory.Sessions);
        Assert.False(source.LastForced);

        var changed = first with { VolumePercent = 18, IsMuted = true };
        var closed = second with { State = AudioStreamState.Expired, ProcessExited = true };
        source.Publish(changed, closed);
        Assert.Equal(new[] { changed, closed }, (await Next(updates)).Inventory.Sessions);

        monitor.SetEndpoints([endpointA]);
        Assert.Equal(changed, Assert.Single((await Next(updates)).Inventory.Sessions));
        Assert.Equal(endpointA, Assert.Single(source.LastEndpoints));

        monitor.Refresh();
        await Next(updates);
        Assert.True(source.LastForced);
    }

    [Fact]
    public async Task MeterSamplesOnlyWhileEnabledAndDoesNotReenumerateSessions()
    {
        var source = new FakeSource { Sessions = [Session("first")] };
        var monitor = Create(source);
        monitor.SetEndpoints([new("a", "Speakers")]);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        var initial = await Next(updates);
        Assert.Empty(initial.Peaks);
        Assert.Equal(0, source.MeterReads);

        monitor.SetMeteringEnabled(true);
        var enabled = await Next(updates);
        Assert.Equal(33, Assert.Single(enabled.Peaks).Value);
        Assert.Same(initial.Inventory, enabled.Inventory);
        source.Peak = 71;
        var changed = await Next(updates);
        Assert.Equal(71, Assert.Single(changed.Peaks).Value);
        Assert.Equal(33, Assert.Single(enabled.Peaks).Value);
        Assert.Equal(1, source.Enumerations);

        monitor.SetMeteringEnabled(false);
        var paused = await Next(updates);
        Assert.Empty(paused.Peaks);
        var count = source.MeterReads;
        await Task.Delay(TimeSpan.FromMilliseconds(280), timeout.Token);
        Assert.Equal(count, source.MeterReads);
        Assert.Equal(1, source.Enumerations);
    }

    [Fact]
    public async Task EmptyInventoryParksMeterUntilNextSessionAndClearsLastPeak()
    {
        var source = new FakeSource();
        var monitor = Create(source);
        monitor.SetEndpoints([new("a", "Speakers")]);
        monitor.SetMeteringEnabled(true);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        Assert.Empty((await Next(updates)).Peaks);
        await Task.Delay(280, timeout.Token);
        Assert.Equal(0, source.MeterReads);
        source.Publish(Session("first"));
        Assert.Equal(33, Assert.Single((await Next(updates)).Peaks).Value);
        source.Publish();
        Assert.Empty((await Next(updates)).Peaks);
        var reads = source.MeterReads;
        await Task.Delay(280, timeout.Token);
        Assert.Equal(reads, source.MeterReads);
    }

    [Fact]
    public async Task PartialInventoryRecoversWithoutAnotherWindowsNotification()
    {
        var source = new FakeSource { HasErrors = true };
        var monitor = Create(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(12));
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        Assert.True((await Next(updates)).Inventory.HasErrors);
        source.HasErrors = false;
        Assert.False((await Next(updates)).Inventory.HasErrors);
        Assert.True(source.LastForced);
        Assert.Equal(2, source.Enumerations);
    }

    [Fact]
    public async Task DisposingWatchReleasesSubscriptionsAndSource()
    {
        var source = new FakeSource();
        var monitor = Create(source);
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using (var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator())
        {
            await Next(updates);
            Assert.True(source.IsSubscribed);
        }

        Assert.False(source.IsSubscribed);
        Assert.Equal(1, source.Disposals);
    }

    [Fact]
    public async Task PartialFailureLeavesHealthySessionsVisibleAndManualRefreshClearsError()
    {
        var source = new FakeSource();
        var monitor = Create(source);
        monitor.SetEndpoints([new("a", "Speakers")]);
        source.Sessions = [Session("one")];
        source.HasErrors = true;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        var first = await Next(updates);
        Assert.Single(first.Inventory.Sessions);
        Assert.True(first.Inventory.HasErrors);

        source.HasErrors = false;
        monitor.Refresh();
        Assert.False((await Next(updates)).Inventory.HasErrors);
    }

    private static AudioSessionMonitor Create(FakeSource source) =>
        new(changed => { source.Subscribe(changed); return source; },
            (_, error) => throw new InvalidOperationException("Unexpected fake failure.", error));

    private static async Task<AudioMixerSnapshot> Next(IAsyncEnumerator<AudioMixerSnapshot> updates)
    {
        Assert.True(await updates.MoveNextAsync());
        return updates.Current;
    }

    private sealed class FakeSource : IAudioSessionSource
    {
        private Action? changed;
        private int meterReads;
        public AudioSession[] Sessions { get; set; } = [];
        public IReadOnlyList<AudioSessionEndpoint> LastEndpoints { get; private set; } = [];
        public bool IsSubscribed => changed is not null;
        public bool LastForced { get; private set; }
        public bool HasErrors { get; set; }
        public int Enumerations { get; private set; }
        public int MeterReads => Volatile.Read(ref meterReads);
        public int Disposals { get; private set; }

        public void Subscribe(Action callback) => changed = callback;

        public void Publish(params AudioSession[] sessions)
        {
            Sessions = sessions;
            changed?.Invoke();
        }

        public AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> endpoints, bool forceEnumeration)
        {
            Enumerations++;
            LastEndpoints = endpoints;
            LastForced = forceEnumeration;
            return new(Sessions.Where(session => endpoints.Any(endpoint => endpoint.Id == session.Key.EndpointId)).ToArray(), HasErrors);
        }

        public volatile int Peak = 33;

        public void ReadPeaks(Dictionary<AudioSessionKey, int> peaks)
        {
            Interlocked.Increment(ref meterReads);
            peaks.Add(new("a", "first"), Peak);
        }

        public void Dispose()
        {
            changed = null;
            Disposals++;
        }
    }
}
