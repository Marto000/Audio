using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;
using static AudioControl.Tests.AudioSessionGroupingTests;

namespace AudioControl.Tests;

public sealed class AudioSessionControlTests
{
    [Theory]
    [InlineData(-5, 0)]
    [InlineData(0, 0)]
    [InlineData(73, 73)]
    [InlineData(100, 100)]
    [InlineData(110, 100)]
    public void VolumeClampsAndPreservesMute(int requested, int expected)
    {
        var session = new SimulatedSession("one") { Muted = true };
        var results = Apply([session], requested);
        var result = Assert.Single(results);
        Assert.Equal(AudioSessionWriteStatus.Applied, result.Status);
        Assert.Equal(expected, result.VolumePercent);
        Assert.True(result.IsMuted);
        Assert.Empty(session.MuteWrites);
        Assert.Equal(expected / 100f, Assert.Single(session.VolumeWrites));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void CyclesToggleEffectiveMuteAndPreserveVolume(bool initiallyMuted)
    {
        var session = new SimulatedSession("one") { Muted = initiallyMuted };
        foreach (var expected in new[] { !initiallyMuted, initiallyMuted, !initiallyMuted, initiallyMuted })
        {
            var result = Assert.Single(Apply([session], null));
            Assert.Equal(expected, result.IsMuted);
            Assert.Equal(23, result.VolumePercent);
            Assert.True(result.Succeeded);
        }

        Assert.Equal(new[] { !initiallyMuted, initiallyMuted, !initiallyMuted, initiallyMuted }, session.MuteWrites);
        Assert.Empty(session.VolumeWrites);
    }

    [Fact]
    public void MixedGroupMutesThenUnmutesAcrossEndpointsAndResetsToOneHundred()
    {
        var first = new SimulatedSession("one");
        var second = new SimulatedSession("two", "b") { Scalar = 0.46f, Muted = true };
        var group = Assert.Single(AudioSessionGrouping.Build([first.Snapshot(), second.Snapshot()]));
        Assert.Equal((null, true), group.Volume);
        Assert.Equal((null, true), group.Mute);

        Assert.All(Apply([first, second], null), result => Assert.True(result.IsMuted));
        Assert.Empty(second.MuteWrites);
        Assert.All(Apply([first, second], null), result => Assert.False(result.IsMuted));
        Assert.Equal(0.23f, first.Scalar);
        Assert.Equal(0.46f, second.Scalar);

        Assert.All(Apply([first, second], 100), result => Assert.Equal(100, result.VolumePercent));
        Assert.All(Apply([first, second], 100), result => Assert.Equal(AudioSessionWriteStatus.Unchanged, result.Status));
        Assert.Single(first.VolumeWrites);
        Assert.Single(second.VolumeWrites);
    }

    [Fact]
    public void ExpiryAndComFailureReturnPartialResultsWithoutUndoingSuccessfulWrites()
    {
        var expired = new SimulatedSession("expired");
        var failed = new SimulatedSession("failed", "b") { BeforeWrite = () => throw new COMException() };
        var success = new SimulatedSession("ok") { BeforeWrite = () => expired.Available = false };

        var results = Apply([success, expired, failed], 42);
        Assert.Equal(AudioSessionWriteStatus.Applied, results[0].Status);
        Assert.Equal(42, success.Snapshot().VolumePercent);
        Assert.Equal(AudioSessionWriteStatus.Unavailable, results[1].Status);
        Assert.Null(results[1].VolumePercent);
        Assert.Empty(expired.VolumeWrites);
        Assert.Equal(AudioSessionWriteStatus.Failed, results[2].Status);
        Assert.Equal(23, results[2].VolumePercent);
    }

    [Fact]
    public void MuteReadFailureIsPartialAndDoesNotGuessForThatSession()
    {
        var failed = new SimulatedSession("failed") { MuteReadFails = true };
        var muted = new SimulatedSession("muted") { Muted = true };
        var results = Apply([failed, muted], null);
        Assert.Equal(AudioSessionWriteStatus.Failed, results[0].Status);
        Assert.Null(results[0].IsMuted);
        Assert.Empty(failed.MuteWrites);
        Assert.False(results[1].IsMuted);
    }

    [Fact]
    public void VerificationIncludesExternalChangesDuringOtherWritesInTheGroup()
    {
        var first = new SimulatedSession("one");
        var second = new SimulatedSession("two") { BeforeWrite = () => first.Scalar = 0.13f };
        var results = Apply([first, second], 66);
        Assert.Equal(AudioSessionWriteStatus.Unconfirmed, results[0].Status);
        Assert.Equal(13, results[0].VolumePercent);
        Assert.Single(first.VolumeWrites);
        Assert.Equal(AudioSessionWriteStatus.Applied, results[1].Status);
    }

    [Fact]
    public async Task MonitorSerializesOverlappingRequestsAndPublishesFinalStateWithoutEnumeration()
    {
        var first = new SimulatedSession("one");
        var second = new SimulatedSession("two", "b");
        using var fixture = new MonitorFixture(first, second);
        await using var updates = fixture.Watch();
        var original = await Next(updates);
        Assert.Empty(first.MuteWrites);
        Assert.Empty(first.VolumeWrites);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        using var release = new ManualResetEventSlim();
        first.BeforeWrite = () =>
        {
            fixture.Changed(); // An external notification while the worker is inside the setter.
            entered.TrySetResult();
            Assert.True(release.Wait(TimeSpan.FromSeconds(5)));
        };
        var grouped = fixture.Monitor.ToggleMuteAsync([first.Target, second.Target]);
        Task<AudioSessionOperation> individual;
        try
        {
            await entered.Task.WaitAsync(fixture.Token);
            individual = fixture.Monitor.ToggleMuteAsync([first.Target]);
            Assert.False(individual.IsCompleted);
        }
        finally { release.Set(); }

        var groupResult = await grouped.WaitAsync(fixture.Token);
        var individualResult = await individual.WaitAsync(fixture.Token);
        Assert.All(groupResult.Results, result => Assert.True(result.IsMuted));
        Assert.False(Assert.Single(individualResult.Results).IsMuted);
        Assert.Equal(new[] { true, false }, first.MuteWrites);
        Assert.Equal(new[] { true }, second.MuteWrites);
        Assert.Equal(0.23f, first.Scalar);
        Assert.True(groupResult.Inventory.Revision > original.Inventory.Revision);
        Assert.True(individualResult.Inventory.Revision > groupResult.Inventory.Revision);
        Assert.False(individualResult.Inventory.Sessions[0].IsMuted);
        Assert.Equal(1, fixture.Enumerations);
    }

    [Fact]
    public async Task RemovedEndpointsAndReusedPidOrInstanceKeyNeverReceiveOldRequests()
    {
        var first = new SimulatedSession("one");
        var second = new SimulatedSession("two", "b");
        using var fixture = new MonitorFixture(first, second);
        await using var updates = fixture.Watch();
        await Next(updates);
        var replacement = new SimulatedSession("one");
        Assert.Equal(first.Snapshot().ProcessId, replacement.Snapshot().ProcessId);
        Assert.Equal(first.Target.Key, replacement.Target.Key);

        fixture.Sessions = [replacement, second];
        fixture.Monitor.SetEndpoints([new("a", "Speakers")]);
        var write = await fixture.Monitor.SetVolumeAsync([first.Target, second.Target], 77).WaitAsync(fixture.Token);
        Assert.All(write.Results, result => Assert.Equal(AudioSessionWriteStatus.Unavailable, result.Status));
        Assert.Equal(replacement.Target, Assert.Single(write.Inventory.Sessions).ControlTarget);
        Assert.Empty(replacement.VolumeWrites);
        Assert.Empty(second.VolumeWrites);
    }

    [Fact]
    public async Task OperationExcludesLateArrivalAndDisposingWatchReleasesSource()
    {
        var first = new SimulatedSession("one");
        var late = new SimulatedSession("two", "b");
        using var fixture = new MonitorFixture(first);
        await using (var updates = fixture.Watch())
        {
            await Next(updates);
            first.BeforeWrite = () =>
            {
                fixture.Sessions = [first, late];
                fixture.Changed();
            };

            var write = await fixture.Monitor.SetVolumeAsync([first.Target], 16).WaitAsync(fixture.Token);
            Assert.Single(write.Results);
            Assert.Equal(2, write.Inventory.Sessions.Count);
            Assert.Empty(late.VolumeWrites);
        }
        Assert.Equal(1, fixture.Disposals);
        await Assert.ThrowsAsync<InvalidOperationException>(() => fixture.Monitor.SetVolumeAsync([first.Target], 20));
    }

    [Fact]
    public async Task ExternalNotificationUpdatesBothPropertiesWithoutWriting()
    {
        var first = new SimulatedSession("one");
        using var fixture = new MonitorFixture(first);
        await using var updates = fixture.Watch();
        await Next(updates);
        first.Scalar = 0.12f;
        first.Muted = true;
        fixture.Changed();

        var observed = Assert.Single((await Next(updates)).Inventory.Sessions);
        Assert.Equal(12, observed.VolumePercent);
        Assert.True(observed.IsMuted);
        Assert.Empty(first.MuteWrites);
        Assert.Empty(first.VolumeWrites);
    }

    private static IReadOnlyList<AudioSessionWriteResult> Apply(SimulatedSession[] sessions, int? percent) =>
        SessionVolumeOperation.Apply(sessions.Select(session => session.Target).ToArray(), percent,
            target => sessions.FirstOrDefault(session => session.Target == target), (_, _) => { });

    private static async Task<AudioMixerSnapshot> Next(IAsyncEnumerator<AudioMixerSnapshot> updates)
    {
        Assert.True(await updates.MoveNextAsync());
        return updates.Current;
    }

    private sealed class SimulatedSession(string id, string endpoint = "a") : ISessionVolume
    {
        public AudioSessionTarget Target { get; } = new(new(endpoint, id), Guid.NewGuid());
        public float Scalar { get; set; } = 0.23f;
        public bool Muted { get; set; }
        public bool Available { get; set; } = true;
        public bool MuteReadFails { get; init; }
        public Action? BeforeWrite { get; set; }
        public List<float> VolumeWrites { get; } = [];
        public List<bool> MuteWrites { get; } = [];

        public bool IsAvailable() => Available;
        public float ReadVolume() => Scalar;
        public bool ReadMute() => MuteReadFails ? throw new COMException() : Muted;
        public void SetVolume(float value)
        {
            BeforeWrite?.Invoke();
            VolumeWrites.Add(value);
            Scalar = value;
        }

        public void SetMute(bool value)
        {
            BeforeWrite?.Invoke();
            MuteWrites.Add(value);
            Muted = value;
        }

        public AudioSession Snapshot() => Session(id, endpoint, volume: (int)Math.Round(Scalar * 100), muted: Muted)
            with { ControlTarget = Target, State = Available ? AudioStreamState.Active : AudioStreamState.Expired };
    }

    private sealed class MonitorFixture : IDisposable
    {
        private readonly CancellationTokenSource timeout = new(TimeSpan.FromSeconds(10));
        private Action? changed;
        private SimulatedSession[] sessions;
        public SimulatedSession[] Sessions
        {
            get => Volatile.Read(ref sessions);
            set => Volatile.Write(ref sessions, value);
        }

        public AudioSessionMonitor Monitor { get; }
        public CancellationToken Token => timeout.Token;
        public int Enumerations { get; private set; }
        public int Disposals { get; private set; }

        public MonitorFixture(params SimulatedSession[] sessions)
        {
            this.sessions = sessions;
            Monitor = new(signal => { changed = signal; return new SimulatedSource(this); }, (_, _) => { });
            Monitor.SetEndpoints([new("a", "Speakers"), new("b", "Headphones")]);
        }

        public IAsyncEnumerator<AudioMixerSnapshot> Watch() => Monitor.WatchAsync(Token).GetAsyncEnumerator();
        public void Changed() => changed?.Invoke();
        public void Dispose() => timeout.Dispose();

        private sealed class SimulatedSource(MonitorFixture fixture) : IAudioSessionSource
        {
            public ISessionVolume? Resolve(AudioSessionTarget target) =>
                fixture.Sessions.FirstOrDefault(item => item.Target == target);

            public AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> endpoints, bool forceEnumeration)
            {
                if (forceEnumeration)
                    fixture.Enumerations++;
                return new(fixture.Sessions.Where(item => endpoints.Any(endpoint => endpoint.Id == item.Target.Key.EndpointId))
                    .Select(item => item.Snapshot()).ToArray());
            }

            public IReadOnlyDictionary<AudioSessionKey, int> ReadPeaks() => new Dictionary<AudioSessionKey, int>();
            public void Dispose() => fixture.Disposals++;
        }
    }
}
