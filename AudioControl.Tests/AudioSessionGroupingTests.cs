using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class AudioSessionGroupingTests
{
    internal static AudioSession Session(string id, string endpoint = "a", uint pid = 42, string? key = "app:sample",
        string? name = "Player", AudioStreamState state = AudioStreamState.Active, int? volume = 70, bool? muted = false) =>
        new(new(endpoint, id), endpoint, "session:" + id, id, pid, null,
            key is null ? null : new AudioApplicationIdentity(key, name, default), false, false, false,
            state, volume, muted);

    [Fact]
    public void SameApplicationGroupsAcrossProcessesAndEndpointsKeepingIndividualSessions()
    {
        var first = Session("inst-a", "speakers", 12);
        var second = Session("inst-b", "headphones", 99);
        var group = Assert.Single(AudioSessionGrouping.Build([first, second]));
        Assert.Equal(new[] { first, second }, group.Sessions);
        Assert.Equal((70, false), group.Volume);
        Assert.Equal((false, false), group.Mute);
    }

    [Fact]
    public void SameNameAndReusedPidDoNotMergeDifferentExecutableIdentities()
    {
        var first = Session("old", pid: 7, key: "exe:A", name: "Player");
        var second = Session("new", pid: 7, key: "exe:B", name: "Player");
        Assert.Equal(2, AudioSessionGrouping.Build([first, second]).Count);
    }

    [Fact]
    public void ProcessLifetimeFallbackSeparatesPidReuseEvenWithoutExecutableIdentity()
    {
        var first = Session("old", pid: 7, key: "process:7:1", name: null);
        var second = Session("new", pid: 7, key: "process:7:2", name: null);
        Assert.Equal(2, AudioSessionGrouping.Build([first, second]).Count);
    }

    [Fact]
    public void InaccessibleProcessesAndSharedHostsAreIsolatedByEndpointAndInstance()
    {
        var denied = Session("common", key: null) with { DisplayName = "Player" };
        var other = denied with { Key = new("other", "common") };
        var shared = Session("shared") with { IsMultiProcess = true };
        Assert.Equal(4, AudioSessionGrouping.Build([denied, other, shared, Session("not-shared")]).Count);
    }

    [Fact]
    public void SystemSoundsHaveTheirOwnGroupAcrossEndpoints()
    {
        var first = Session("system", "speakers", 0, null) with { IsSystemSound = true };
        var second = Session("system", "headphones", 0, null) with { IsSystemSound = true };
        var groups = AudioSessionGrouping.Build([first, second, Session("other", key: null)]);
        Assert.Equal(2, groups.Count);
        Assert.Equal(2, Assert.Single(groups, g => g.Key.IsSystemSound).Sessions.Count);
    }

    [Fact]
    public void MixedVolumeMuteAndStateNeverExposeAFalseCommonValue()
    {
        var group = Assert.Single(AudioSessionGrouping.Build([Session("first"), Session("second",
            state: AudioStreamState.Inactive, volume: 35, muted: true)]));
        Assert.Equal((null, true), group.Volume);
        Assert.Equal((null, true), group.Mute);
        Assert.Equal((null, true), group.State);
    }

    [Fact]
    public void MissingValuesAreNotTreatedAsMutedOrZero()
    {
        var group = Assert.Single(AudioSessionGrouping.Build([Session("first"), Session("unavailable", volume: null, muted: null)]));
        Assert.Equal((null, false), group.Volume);
        Assert.Equal((null, false), group.Mute);
    }

    [Theory]
    [InlineData(AudioStreamState.Active, false, AudioSessionFilter.Active, true)]
    [InlineData(AudioStreamState.Active, true, AudioSessionFilter.Active, false)]
    [InlineData(AudioStreamState.Active, true, AudioSessionFilter.Expired, true)]
    [InlineData(AudioStreamState.Inactive, false, AudioSessionFilter.Inactive, true)]
    [InlineData(AudioStreamState.Expired, false, AudioSessionFilter.Inactive, false)]
    [InlineData(AudioStreamState.Expired, false, AudioSessionFilter.Expired, true)]
    public void StateAndEndpointFiltersAreIndependentOfSignal(AudioStreamState state, bool processExited,
        AudioSessionFilter filter, bool matches)
    {
        var session = Session("one", state: state) with { ProcessExited = processExited };
        Assert.Equal(matches, AudioSessionGrouping.Matches(session, "a", filter));
        Assert.False(AudioSessionGrouping.Matches(session, "other", filter));
    }

    [Fact]
    public void MeterDistinguishesUnavailableFromZeroAndReportsTheLoudestSession()
    {
        var first = Session("first");
        var second = Session("second", state: AudioStreamState.Inactive);
        var group = Assert.Single(AudioSessionGrouping.Build([first, second]));
        var values = new Dictionary<AudioSessionKey, int>();
        Assert.Null(group.Peak(values));
        values[first.Key] = 0;
        Assert.Equal(0, group.Peak(values));
        values[second.Key] = 15;
        Assert.Equal(15, group.Peak(values));
    }
}
