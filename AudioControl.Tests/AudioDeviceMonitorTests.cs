using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class AudioDeviceMonitorTests
{
    private static readonly AudioDevice Speakers = new("render-1", "Speakers", AudioDirection.Output,
        AudioDeviceState.Active, AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia, 75, false);
    private static readonly AudioDevice Microphone = new("capture-1", "Microphone", AudioDirection.Input,
        AudioDeviceState.Active, AudioDeviceRoles.Communications, 50, true);

    [Fact]
    public async Task EnumeratesBothDirectionsAndPreservesIndividualDefaultRoles()
    {
        var source = new FakeSource { Snapshot = new([Speakers, Microphone]) };
        var monitor = CreateMonitor(source);
        using var timeout = Timeout();
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();

        var devices = (await NextAsync(updates)).Devices;

        var output = Assert.Single(devices, d => d.Direction == AudioDirection.Output);
        var input = Assert.Single(devices, d => d.Direction == AudioDirection.Input);
        Assert.Equal("render-1", output.Id);
        Assert.Equal("Microphone", input.Name);
        Assert.Equal(AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia, output.DefaultRoles);
        Assert.Equal(AudioDeviceRoles.Communications, input.DefaultRoles);
        Assert.True(input.IsMuted);
    }

    [Fact]
    public async Task EmitsUpdatesForConnectionDisconnectionAndRemoval()
    {
        var source = new FakeSource();
        var monitor = CreateMonitor(source);
        using var timeout = Timeout();
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        Assert.Empty((await NextAsync(updates)).Devices);

        source.SetAndNotify(new([Speakers]));
        Assert.Equal(AudioDeviceState.Active, Assert.Single((await NextAsync(updates)).Devices).State);

        source.SetAndNotify(new([Speakers with { State = AudioDeviceState.Disconnected, VolumePercent = null, IsMuted = null }]));
        var unplugged = Assert.Single((await NextAsync(updates)).Devices);
        Assert.Equal(AudioDeviceState.Disconnected, unplugged.State);
        Assert.Null(unplugged.VolumePercent);
        Assert.Null(unplugged.IsMuted);

        source.SetAndNotify(new([]));
        var empty = await NextAsync(updates);
        Assert.Empty(empty.Devices);
        Assert.Equal(AudioReadIssues.None, empty.Issues);
    }

    [Fact]
    public async Task UpdatesDefaultVolumeAndMuteAfterAnExternalNotification()
    {
        var source = new FakeSource { Snapshot = new([Speakers, Microphone]) };
        var monitor = CreateMonitor(source);
        using var timeout = Timeout();
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        await NextAsync(updates);

        source.SetAndNotify(new([Speakers with { DefaultRoles = AudioDeviceRoles.Communications, VolumePercent = 25, IsMuted = true }, Microphone]));
        var output = Assert.Single((await NextAsync(updates)).Devices, d => d.Direction == AudioDirection.Output);

        Assert.Equal(AudioDeviceRoles.Communications, output.DefaultRoles);
        Assert.Equal(25, output.VolumePercent);
        Assert.True(output.IsMuted);
    }

    [Fact]
    public async Task RefreshReadsAgainWithoutADeviceEvent()
    {
        var source = new FakeSource();
        var monitor = CreateMonitor(source);
        using var timeout = Timeout();
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        await NextAsync(updates);

        source.Snapshot = new([Microphone]);
        monitor.Refresh();

        Assert.Equal(Microphone, Assert.Single((await NextAsync(updates)).Devices));
    }

    [Fact]
    public async Task AccessFailureIsReportedAndRefreshCanRecover()
    {
        var broken = new FakeSource { Failure = new UnauthorizedAccessException() };
        var recovered = new FakeSource { Snapshot = new([Speakers]) };
        var errors = new List<string>();
        var attempts = 0;
        var monitor = new AudioDeviceMonitor(refresh =>
        {
            var source = attempts++ == 0 ? broken : recovered;
            source.Subscribe(refresh);
            return source;
        }, (operation, _) => errors.Add(operation));

        using var timeout = Timeout();
        await using var updates = monitor.WatchAsync(timeout.Token).GetAsyncEnumerator();
        var failed = await NextAsync(updates);
        Assert.Equal(AudioReadIssues.Unavailable | AudioReadIssues.Polling, failed.Issues);
        Assert.Empty(failed.Devices);
        Assert.Equal("audio.enumerate", Assert.Single(errors));
        Assert.False(broken.IsSubscribed);
        Assert.Equal(1, broken.DisposeCount);

        monitor.Refresh();
        var success = await NextAsync(updates);
        Assert.Equal(AudioReadIssues.None, success.Issues);
        Assert.Equal(Speakers, Assert.Single(success.Devices));
    }

    [Fact]
    public async Task KeepsAvailableDevicesWhenSomeDataCannotBeRead()
    {
        var source = new FakeSource { Snapshot = new([Microphone with { VolumePercent = null }], AudioReadIssues.PartialData) };
        using var timeout = Timeout();
        await using var updates = CreateMonitor(source).WatchAsync(timeout.Token).GetAsyncEnumerator();

        var snapshot = await NextAsync(updates);
        Assert.Equal(AudioReadIssues.PartialData, snapshot.Issues);
        Assert.Null(Assert.Single(snapshot.Devices).VolumePercent);
    }

    [Fact]
    public async Task DisposingObservationUnsubscribesAndReleasesSourceOnce()
    {
        var source = new FakeSource();
        using var timeout = Timeout();
        await using (var updates = CreateMonitor(source).WatchAsync(timeout.Token).GetAsyncEnumerator())
        {
            await NextAsync(updates);
            Assert.True(source.IsSubscribed);
        }

        Assert.False(source.IsSubscribed);
        Assert.Equal(1, source.DisposeCount);
    }

    [Fact]
    public async Task CancellationWhileWaitingUnsubscribesAndReleasesSource()
    {
        var source = new FakeSource();
        using var timeout = Timeout();
        await using var updates = CreateMonitor(source).WatchAsync(timeout.Token).GetAsyncEnumerator();
        await NextAsync(updates);

        var pending = updates.MoveNextAsync().AsTask();
        await timeout.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => pending);
        Assert.False(source.IsSubscribed);
        Assert.Equal(1, source.DisposeCount);
    }

    [Theory]
    [InlineData(-0.2f, 0)]
    [InlineData(0f, 0)]
    [InlineData(0.125f, 13)]
    [InlineData(0.59f, 59)]
    [InlineData(1f, 100)]
    [InlineData(1.2f, 100)]
    [InlineData(float.NaN, null)]
    [InlineData(float.PositiveInfinity, null)]
    public void ConvertsScalarToPercent(float scalar, int? expected)
    {
        Assert.Equal(expected, AudioDeviceMonitor.ToPercent(scalar));
    }

    private static CancellationTokenSource Timeout() => new(TimeSpan.FromSeconds(10));

    private static async Task<AudioDeviceSnapshot> NextAsync(IAsyncEnumerator<AudioDeviceSnapshot> updates)
    {
        Assert.True(await updates.MoveNextAsync());
        return updates.Current;
    }

    private static AudioDeviceMonitor CreateMonitor(FakeSource source) =>
        new(refresh =>
        {
            source.Subscribe(refresh);
            return source;
        }, (_, error) => throw new InvalidOperationException("Unexpected simulated audio failure.", error));

    private sealed class FakeSource : IAudioDeviceSource
    {
        private Action? notify;

        public AudioDeviceSnapshot Snapshot { get; set; } = new([]);
        public Exception? Failure { get; init; }
        public bool IsSubscribed => notify is not null;
        public int DisposeCount { get; private set; }

        public void Subscribe(Action refresh) => notify = refresh;
        public AudioDeviceSnapshot Read() => Failure is null ? Snapshot : throw Failure;

        public void SetAndNotify(AudioDeviceSnapshot snapshot)
        {
            Snapshot = snapshot;
            notify?.Invoke();
        }

        public void Dispose()
        {
            notify = null;
            DisposeCount++;
        }
    }
}
