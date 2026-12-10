using System.Diagnostics;
using System.IO;
using AudioControl.App;
using AudioControl.Core;
using AudioControl.RoutingProbe;
using static AudioControl.Tests.AudioEndpointViewModelTests;

namespace AudioControl.Tests;

public sealed class RoutingTransactionTests
{
    private const string Old = "{0.0.0.00000000}.{11234567-89ab-cdef-0123-456789abcdef}";
    private const string New = "{0.0.0.00000000}.{21234567-89ab-cdef-0123-456789abcdef}";
    private const string Key = "exe:C:\\APPS\\CHROME.EXE";
    private const int Failure = unchecked((int)0x80004005);
    private static readonly AudioSessionKey Anchor = new(Old, "instance:chrome");
    private static readonly RoutingIdentity Identity = new(37, 17, RoutingIdentity.ExecutableHashFor(Key)!, Anchor);
    private static readonly RoutingCandidate Chrome = new(ApplicationKind.DesktopBrowser, TargetEligibility.Eligible,
        Identity.ProcessId, Identity.Creation, [Old], Details: new("chrome.exe", null, null, Unpackaged: true),
        ExecutableHash: Identity.ExecutableHash, SessionKeys: [Anchor]);

    [Fact]
    public void WritesOnlyConsoleAndMultimediaAndDistinguishesConfirmedPolicyFromExistingStream()
    {
        using var native = new SimulatedPolicy();
        var result = Service(native).Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.Confirmed, result.Status);
        Assert.Equal(new[]
        {
            (ApplicationOutputRole.Console, (string?)New), (ApplicationOutputRole.Multimedia, New)
        }, native.Writes);
        Assert.Equal(Old, native.Policy[RoutingRole.Communications]);
        Assert.DoesNotContain(RoutingRole.Communications, native.Reads);
        Assert.Equal(new RoutingPolicyPair(New, New), result.VerifiedPolicy);
        Assert.Equal(Old, Assert.Single(result.EffectiveEndpoints!));
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public void RestoresDefaultPerRoleAndSkipsRedundantWrites()
    {
        using var native = new SimulatedPolicy();
        var service = Service(native);
        var restored = service.Run(Change(null, Old), trial: true);
        Assert.Equal(RoutingStatus.Confirmed, restored.Status);
        Assert.Equal(new RoutingPolicyPair(null, null), restored.VerifiedPolicy);
        Assert.All(native.Writes, request => Assert.Null(request.Id));
        Assert.Equal(2, native.Writes.Count);
        Assert.Equal(Old, native.Policy[RoutingRole.Communications]);

        var alreadyDefault = service.Run(Change(null, null), trial: true);
        Assert.Equal(RoutingStatus.Confirmed, alreadyDefault.Status);
        Assert.Equal(2, native.Writes.Count);
    }

    [Fact]
    public void HResultFailureReturnsPartialWithoutRollback()
    {
        using var native = new SimulatedPolicy { Reject = ApplicationOutputRole.Multimedia };
        var result = Service(native).Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.Partial, result.Status);
        Assert.Equal(new RoutingPolicyPair(New, Old), result.VerifiedPolicy);
        Assert.Equal(Failure, result.Roles![1].HResult);
        Assert.True(result.Roles[0].Confirmed);
        Assert.False(result.Roles[1].Confirmed);
        Assert.Equal(2, native.Writes.Count);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ReadsCurrentPolicyAndStopsOnExternalChanges(bool beforeRequest)
    {
        using var native = new SimulatedPolicy();
        if (beforeRequest)
            native.Policy[RoutingRole.Console] = null;
        else
            native.OnWrite = _ => native.Policy[RoutingRole.Multimedia] = null;

        var result = Service(native).Run(Change(New, Old), trial: true);
        Assert.Equal(beforeRequest ? RoutingStatus.ExternalChange : RoutingStatus.Partial, result.Status);
        Assert.Equal(beforeRequest ? 0 : 1, native.Writes.Count);
        if (!beforeRequest)
            Assert.Null(result.VerifiedPolicy?.Multimedia);
    }

    [Fact]
    public void RefusesDisconnectedDestinationAfterInitialInventory()
    {
        using var native = new SimulatedPolicy();
        var result = Service(native, active: _ => false).Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.DeviceUnavailable, result.Status);
        Assert.Empty(native.Writes);
        Assert.Equal(new RoutingPolicyPair(Old, Old), result.VerifiedPolicy);
    }

    [Fact]
    public void DetectsProcessTerminationBetweenRoles()
    {
        using var native = new SimulatedPolicy();
        var alive = true;
        native.OnWrite = _ => alive = false;
        var result = Service(native, lifetime: _ => alive ? new(ProcessState.Alive, 17) : new(ProcessState.Exited))
            .Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.IdentityChanged, result.Status);
        Assert.Null(result.VerifiedPolicy);
        Assert.Single(native.Writes);
    }

    [Fact]
    public void RefusesReusedPidBeforeWriting()
    {
        using var native = new SimulatedPolicy();
        var result = Service(native, lifetime: _ => new(ProcessState.Alive, 18))
            .Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.IdentityChanged, result.Status);
        Assert.Empty(native.Reads);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public void RefusesAmbiguitySecondProcessPackagedIdentityAndMissingSession()
    {
        using var native = new SimulatedPolicy();
        RoutingCandidate[][] rejected =
        [
            [Chrome with { Eligibility = TargetEligibility.Ambiguous }],
            [Chrome, Chrome with { Pid = 39 }],
            [Chrome with { Kind = ApplicationKind.Packaged, Details = new("chrome.exe", "Package", "Package!App") }],
            [Chrome with { Details = new("chrome.exe", null, null) }],
            [Chrome with { SessionKeys = [] }]
        ];
        foreach (var candidates in rejected)
        {
            var result = Service(native, candidates).Run(Change(New, Old), trial: true);
            Assert.Contains(result.Status, new[] { RoutingStatus.Incompatible, RoutingStatus.IdentityChanged });
        }
        Assert.Empty(native.Reads);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public void DisabledTrialAndUnavailableInterfaceDoNotReachNativeWriter()
    {
        using var native = new SimulatedPolicy();
        Assert.Equal(RoutingStatus.Disabled, Service(native).Run(Change(New, Old), trial: false).Status);
        Assert.Empty(native.Writes);
        Assert.Equal(0, native.Disposals);
        var read = Service(native).Run(new(RoutingRequestKind.Inspect, Identity), trial: false);
        Assert.False(read.CanWrite);
        Assert.Equal(RoutingStatus.Ready, read.Status);

        using var unavailable = new SimulatedPolicy { Capability = ProbeCapability.DetectionOnly };
        Assert.Equal(RoutingStatus.Incompatible, Service(unavailable).Run(Change(New, Old), trial: true).Status);
        Assert.Empty(unavailable.Writes);
    }

    [Fact]
    public void RefusesIncompleteInventoryUnrecognizedEndpointAndUnknownPolicy()
    {
        using var native = new SimulatedPolicy();
        var incomplete = Service(native, complete: false).Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.PolicyUnknown, incomplete.Status);
        var malformed = Service(native).Run(Change("C:\\bogus", Old), trial: true);
        Assert.Equal(RoutingStatus.Failed, malformed.Status);

        native.Policy[RoutingRole.Console] = "unknown";
        var unknown = Service(native).Run(Change(New, Old), trial: true);
        Assert.Equal(RoutingStatus.PolicyUnknown, unknown.Status);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public async Task ClientFailsClosedAndStopsWaitingAtDeadline()
    {
        var calls = 0;
        var client = new RoutingProcessClient(false, (_, _) =>
        {
            calls++;
            return Task.FromResult(new RoutingResult(RoutingStatus.Confirmed));
        });
        Assert.Equal(RoutingStatus.Disabled, (await client.ExecuteAsync(Change(New, Old), default)).Status);
        Assert.Equal(0, calls);

        var stopped = false;
        var slow = new RoutingProcessClient(true, async (_, token) =>
        {
            try { await Task.Delay(Timeout.InfiniteTimeSpan, token); }
            finally { stopped = true; }
            return new(RoutingStatus.Failed);
        }, TimeSpan.FromMilliseconds(250));
        var result = await slow.ExecuteAsync(Change(New, Old), default);
        Assert.Equal(RoutingStatus.Timeout, result.Status);
        Assert.True(stopped);
    }

    [Fact]
    public async Task BundledHelperHandlesReadOnlyRequestThroughJobAndPipes()
    {
        // Our process is alive but cannot have this creation stamp. The helper must never reach an audio session.
        var client = new RoutingProcessClient(false);
        var result = await client.ExecuteAsync(new(RoutingRequestKind.Inspect,
            Identity with { ProcessId = (uint)Environment.ProcessId }), default);
        Assert.Contains(result.Status, new[] { RoutingStatus.IdentityChanged, RoutingStatus.Incompatible });
    }

    [Fact]
    public async Task ClosingTheJobTerminatesAnIdleHelperWithOpenInput()
    {
        using var job = RoutingHelperJob.Create();
        var info = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, "AudioControl.RoutingProbe.exe"))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true
        };
        info.ArgumentList.Add("--routing-ipc");
        using var child = Process.Start(info) ?? throw new InvalidOperationException();
        try
        {
            RoutingHelperJob.Attach(job, child.SafeHandle);
            Assert.False(child.HasExited);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            job.Dispose();
            await child.WaitForExitAsync(timeout.Token);
            Assert.True(child.HasExited);
        }
        finally
        {
            if (!child.HasExited)
                child.Kill(entireProcessTree: true);
        }
    }

    [Fact]
    public async Task WireIsBoundedAndRoundTripsOnlyTheContract()
    {
        using var output = new StringWriter();
        await RoutingWire.WriteAsync(output, Change(New, Old), default);
        Assert.Equal(Change(New, Old), await RoutingWire.ReadAsync<RoutingRequest>(new StringReader(output.ToString()), default));
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            RoutingWire.ReadAsync<RoutingRequest>(new StringReader(new string(' ', 17000)), default));
    }

    [Fact]
    public void OfficialFallbackOnlyLaunchesTheVolumeMixerUri()
    {
        ProcessStartInfo? info = null;
        WindowsSoundSettings.OpenVolumeMixer(value => info = value);
        Assert.NotNull(info);
        Assert.Equal("ms-settings:apps-volume", info.FileName);
        Assert.True(info.UseShellExecute);
        Assert.Empty(info.ArgumentList);
    }

    [Fact]
    public Task RoutingViewRequiresExplicitApplyAndPreservesConfirmationAcrossSnapshotUpdates() => OnDispatcher(async _ =>
    {
        var control = new SimulatedViewRouting(true);
        var writeTasks = new List<Task>();
        using var lifetime = new CancellationTokenSource();
        var row = new MixerRoutingRow(control, key => key, () => lifetime.Token, writeTasks.Add, () => { });
        var session = Session(Identity.ProcessId);
        row.Update([session], [Device(Old), Device(New)]);
        Assert.Empty(control.Requests);
        Assert.False(row.Apply.CanExecute(null));
        row.Inspect.Execute(null);
        await writeTasks[^1];
        row.SelectedOutput = New;
        Assert.Single(control.Requests);
        row.Apply.Execute(null);
        await writeTasks[^1];
        Assert.Equal(RoutingRequestKind.Apply, control.Requests[1].Kind);
        Assert.Equal(new RoutingPolicyPair(Old, Old), control.Requests[1].Expected);
        Assert.Equal("RoutingConfirmed", row.Status);
        Assert.Equal("RoutingRestartPlayback", row.PlaybackHint);
        row.Update([session], [Device(Old), Device(New)]);
        Assert.Equal("RoutingConfirmed", row.Status);

        row.Update([session, Session(48)], [Device(Old), Device(New)]);
        Assert.False(row.Apply.CanExecute(null));
        Assert.Equal("RoutingAmbiguous", row.Status);
    });

    [Fact]
    public Task RoutingViewDiscardsPendingResponseFromOldProcess() => OnDispatcher(async _ =>
    {
        var control = new SimulatedViewRouting(true) { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var completion = new List<Task>();
        using var lifetime = new CancellationTokenSource();
        var row = new MixerRoutingRow(control, key => key, () => lifetime.Token, completion.Add, () => { });
        row.Update([Session(37)], [Device(Old)]);
        row.Inspect.Execute(null);
        row.Update([Session(41)], [Device(Old)]);
        control.Pending.SetResult(new(RoutingStatus.Confirmed, CanWrite: true));
        await completion[^1];
        Assert.Equal("", row.Status);
        Assert.False(row.CanSelect);
    });

    private static AudioSession Session(uint pid) => AudioSessionGroupingTests.Session("test", endpoint: Old) with
    {
        Key = Anchor,
        InstanceId = "chrome",
        ProcessId = pid,
        ProcessCreation = Identity.Creation,
        Application = new(Key, "Chrome", default)
    };

    private static RoutingRequest Change(string? destination, string? expected) =>
        new(RoutingRequestKind.Apply, Identity, destination, new(expected, expected));

    private static AudioDevice Device(string id) =>
        new(id, id, AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, null, null);

    private static RoutingTransaction Service(SimulatedPolicy native, RoutingCandidate[]? candidates = null,
        Func<uint, ProcessLifetime>? lifetime = null, Func<string, bool>? active = null, bool complete = true) =>
        new(() => native, () => new(candidates ?? [Chrome], [Device(Old), Device(New)], complete),
            lifetime ?? (_ => new(ProcessState.Alive, 17)), active ?? (_ => true));

    private sealed class SimulatedViewRouting(bool trial) : IApplicationRouting
    {
        public bool TrialEnabled => trial;
        public List<RoutingRequest> Requests { get; } = [];
        public TaskCompletionSource<RoutingResult>? Pending { get; init; }

        public Task<RoutingResult> ExecuteAsync(RoutingRequest request, CancellationToken token)
        {
            Requests.Add(request);
            if (Pending is not null)
                return Pending.Task;
            var inspecting = request.Kind == RoutingRequestKind.Inspect;
            var id = inspecting ? Old : request.EndpointId;
            return Task.FromResult(new RoutingResult(inspecting ? RoutingStatus.Ready : RoutingStatus.Confirmed,
                [new(ApplicationOutputRole.Console, id, true, true), new(ApplicationOutputRole.Multimedia, id, true, true)],
                [Old], trial));
        }
    }

    private sealed class SimulatedPolicy : IRoutingWriter
    {
        public bool CanWrite => true;
        public ProbeCapability Capability { get; init; } = ProbeCapability.Available;
        public int InitializationResult => 0;
        public IReadOnlyList<ActivationAttempt> Activations => [];
        public List<RoutingRole> Reads { get; } = [];
        public List<(ApplicationOutputRole Role, string? Id)> Writes { get; } = [];
        public Dictionary<RoutingRole, string?> Policy { get; } = Enum.GetValues<RoutingRole>()
            .ToDictionary(role => role, _ => (string?)Old);
        public ApplicationOutputRole? Reject { get; init; }
        public Action<ApplicationOutputRole>? OnWrite { get; set; }
        public int Disposals { get; private set; }

        public NativePolicyRead Read(uint pid, RoutingRole role)
        {
            Reads.Add(role);
            return new(0, Policy[role]);
        }

        public int Write(uint pid, ApplicationOutputRole role, string? id)
        {
            Writes.Add((role, id));
            if (Reject == role)
                return Failure;
            Policy[(RoutingRole)role] = id;
            OnWrite?.Invoke(role);
            return 0;
        }

        public void Dispose() => Disposals++;
    }
}
