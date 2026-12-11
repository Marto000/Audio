using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class ProcessLoopbackContractTests
{
    internal static AudioSession Session(uint pid = 1234, string key = @"exe:C:\TOOLS\PLAYER.EXE",
        string endpoint = "primary") => new(new(endpoint, $"instance-{pid}"), endpoint, "session", $"instance-{pid}",
        pid, "Player", new(key, "Player", default), false, false, false, AudioStreamState.Active, 50, false)
        { ProcessCreation = 42 };

    [Fact]
    public void IdentityRequiresTheSameCreationExecutableAndSession()
    {
        var catalog = new ProcessLoopbackCatalog(12);
        var session = Session();
        catalog.Publish(new([session]));
        var identity = Assert.IsType<ProcessLoopbackIdentity>(catalog.Classify(session).Identity);
        Assert.True(catalog.Matches(identity));
        catalog.Publish(new([session with { ProcessCreation = 43 }]));
        Assert.False(catalog.Matches(identity));
        catalog.Publish(new([Session(key: @"exe:C:\OTHER\PLAYER.EXE")]));
        Assert.False(catalog.Matches(identity));
        catalog.Publish(new([session with { InstanceId = "new-instance" }]));
        Assert.False(catalog.Matches(identity));
        catalog.Publish(new([session with { State = AudioStreamState.Inactive }]));
        Assert.True(catalog.Matches(identity));
        catalog.Publish(new([session, session with { Key = new("other", "other"), IsMultiProcess = true }]));
        Assert.False(catalog.Matches(identity));
    }

    [Fact]
    public void AmbiguousUnattributedPackagedAndOwnProcessesAreExcluded()
    {
        var catalog = new ProcessLoopbackCatalog(12);
        Assert.Equal(ProcessLoopbackEligibility.OwnProcess, catalog.Classify(Session(12)).Eligibility);
        Assert.Equal(ProcessLoopbackEligibility.OwnProcess,
            catalog.Classify(Session(key: @"exe:C:\TOOLS\AUDIOCONTROL.ROUTINGPROBE.EXE")).Eligibility);
        Assert.Equal(ProcessLoopbackEligibility.Packaged, catalog.Classify(Session(key: "app:application!app")).Eligibility);
        Assert.Equal(ProcessLoopbackEligibility.Unattributed, catalog.Classify(Session() with { ProcessCreation = null }).Eligibility);
        Assert.Equal(ProcessLoopbackEligibility.Ambiguous, catalog.Classify(Session() with { IsMultiProcess = true }).Eligibility);
        Assert.Equal(ProcessLoopbackEligibility.Unavailable, catalog.Classify(Session() with { ProcessExited = true }).Eligibility);
    }

    [Fact]
    public void TreeIncludesChildrenAndGrandchildrenAndConservativelyRejectsOwnAncestors()
    {
        var parents = new Dictionary<uint, uint> { [1] = 0, [10] = 1, [20] = 10, [30] = 20, [90] = 1, [91] = 90 };
        var tree = Assert.IsAssignableFrom<IReadOnlySet<uint>>(ProcessLoopbackCatalog.ResolveTree(10, 91, parents));
        Assert.True(tree.SetEquals([10, 20, 30]));
        Assert.Null(ProcessLoopbackCatalog.ResolveTree(1, 91, parents));
        Assert.Null(ProcessLoopbackCatalog.ResolveTree(91, 91, parents));
        Assert.Null(ProcessLoopbackCatalog.ResolveTree(10, 100, parents));
        var catalog = new ProcessLoopbackCatalog(91);
        catalog.Publish(new([Session(30, endpoint: "destination")]));
        Assert.True(catalog.HasKnownRoute(tree, new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "Destination" }));
        Assert.False(catalog.HasKnownRoute(tree, new HashSet<string> { "other" }));
        parents[10] = 30;
        Assert.Null(ProcessLoopbackCatalog.ResolveTree(10, 91, parents));
    }

    [Fact]
    public void MissingOrReusedLauncherCannotProveThatAnOlderRootIsSafe()
    {
        var parents = new Dictionary<uint, uint> { [1] = 0, [10] = 1, [90] = 91 };
        var creation = new Dictionary<uint, long> { [1] = 1, [10] = 10, [90] = 80 };
        long? Read(uint pid) => creation.TryGetValue(pid, out var time) ? time : null;
        Assert.False(ProcessLoopbackCatalog.IsOutsideOwnAncestry(10, 10, 90, parents, Read));
        Assert.True(ProcessLoopbackCatalog.IsOutsideOwnAncestry(10, 100, 90, parents, Read));
        parents[91] = 1;
        creation[91] = 95;
        Assert.False(ProcessLoopbackCatalog.IsOutsideOwnAncestry(10, 10, 90, parents, Read));
        creation[91] = 5;
        Assert.True(ProcessLoopbackCatalog.IsOutsideOwnAncestry(10, 10, 90, parents, Read));
        parents[90] = 10;
        Assert.False(ProcessLoopbackCatalog.IsOutsideOwnAncestry(10, 10, 90, parents, Read));
    }

    [Fact]
    public void NativeStructuresMatchX64AndCallbackExposesItsPublicComInterfaces()
    {
        Assert.Equal(12, Marshal.SizeOf<ProcessAudioActivation.ActivationParameters>());
        Assert.Equal(4, Marshal.OffsetOf<ProcessAudioActivation.ActivationParameters>("ProcessId").ToInt32());
        Assert.Equal(8, Marshal.OffsetOf<ProcessAudioActivation.ActivationParameters>("IncludeMode").ToInt32());
        Assert.Equal(24, Marshal.SizeOf<ProcessAudioActivation.ActivationBlob>());
        Assert.Equal(8, Marshal.OffsetOf<ProcessAudioActivation.ActivationBlob>("Size").ToInt32());
        Assert.Equal(16, Marshal.OffsetOf<ProcessAudioActivation.ActivationBlob>("Data").ToInt32());
        Assert.Equal(18, Marshal.SizeOf<WindowsProcessLoopbackAdapter.WaveFormatEx>());

        var callback = new ProcessAudioActivation.Completion();
        var pointer = Marshal.GetComInterfaceForObject(callback, typeof(IProcessAudioActivationCompletion));
        try
        {
            var agile = typeof(IProcessAudioActivationAgileObject).GUID;
            Assert.Equal(0, Marshal.QueryInterface(pointer, in agile, out var agility));
            Marshal.Release(agility);
        }
        finally { Marshal.Release(pointer); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task AnAbandonedDelayedActivationDiscardsTheLateResult(bool cancelled)
    {
        var pending = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        var discarded = new TaskCompletionSource<object>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var cancellation = new CancellationTokenSource();
        var wait = Task.Run(() => ProcessActivationWait.Take(pending.Task,
            TimeSpan.FromMilliseconds(cancelled ? 5000 : 20), cancellation.Token, value => discarded.TrySetResult(value)));
        if (cancelled)
        {
            cancellation.Cancel();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => wait);
        }
        else
        {
            var error = await Assert.ThrowsAsync<DuplicationFailure>(() => wait);
            Assert.Equal(DuplicationError.ProcessActivationTimeout, error.Error);
        }
        var result = new object();
        pending.SetResult(result);
        Assert.Same(result, await discarded.Task.WaitAsync(TimeSpan.FromSeconds(5)));
    }
}
