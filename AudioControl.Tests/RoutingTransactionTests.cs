using System.Diagnostics;
using System.IO;
using AudioControl.App;
using AudioControl.Core;
using AudioControl.RoutingProbe;
using Xunit.Abstractions;
using static AudioControl.Tests.AudioEndpointViewModelTests;

namespace AudioControl.Tests;

public sealed class RoutingTransactionTests(ITestOutputHelper output)
{
    private const string Old = "{0.0.0.00000000}.{11234567-89ab-cdef-0123-456789abcdef}";
    private const string New = "{0.0.0.00000000}.{21234567-89ab-cdef-0123-456789abcdef}";
    private const string Key = "exe:C:\\APPS\\CHROME.EXE";
    private const int Failure = unchecked((int)0x80004005);
    private static readonly AudioSessionKey Anchor = new(Old, "instance:chrome");
    private static readonly RoutingIdentity Identity = new(37, 17, RoutingIdentity.ExecutableHashFor(Key)!, Anchor);
    private static readonly RoutingCandidate Chrome = new(ApplicationKind.DesktopBrowser, TargetEligibility.Eligible,
        Identity.ProcessId, Identity.Creation, [Old], Details: new("chrome.exe", null, null, Unpackaged: true, ImageHash: Identity.ExecutableHash),
        ExecutableHash: Identity.ExecutableHash, SessionKeys: [Anchor], ExecutableDescription: "Google Chrome");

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

    [Theory]
    [InlineData(false, false, false, (int)RoutingAccess.ReadOnly)]
    [InlineData(false, true, false, (int)RoutingAccess.Experimental)]
    [InlineData(false, false, true, (int)RoutingAccess.Experimental)]
    [InlineData(true, true, true, (int)RoutingAccess.Disabled)]
    public void NormalApprovalAndTrialAreBothOverriddenByTheLocalOffSwitch(bool off, bool requested, bool approved, int expected)
    {
        Assert.Equal((RoutingAccess)expected, RoutingEnrollment.Resolve(off, requested, approved));
    }

    [Fact]
    public void ApprovedOrdinaryModeStillRequiresAnExplicitRequestAndHonorsTheOffSwitch()
    {
        Assert.Equal(RoutingAccess.Experimental, RoutingEnrollment.Resolve(false, false, RoutingEnrollment.NormalWritesApproved));
        Assert.Equal(RoutingAccess.Disabled, RoutingEnrollment.Resolve(true, true, RoutingEnrollment.NormalWritesApproved));
        using var native = new SimulatedPolicy();
        var result = Service(native).Run(new(RoutingRequestKind.Inspect, Identity), trial: RoutingEnrollment.NormalWritesApproved);
        Assert.True(result.CanWrite);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public void VerifiedIdentityOfAnotherWin32ProductPermitsInspectionOnly()
    {
        using var native = new SimulatedPolicy();
        var identity = Identity with { ExecutableHash = RoutingIdentity.ExecutableHashFor(@"exe:C:\APPS\STEAM.EXE")! };
        var steam = Chrome with
        {
            Kind = ApplicationKind.Win32,
            ExecutableHash = identity.ExecutableHash,
            Details = new("steam.exe", null, null, Unpackaged: true, ImageHash: identity.ExecutableHash),
            ExecutableDescription = "Steam"
        };
        var service = Service(native, [steam]);
        var read = service.Run(new(RoutingRequestKind.Inspect, identity), trial: true);
        Assert.Equal(RoutingStatus.Ready, read.Status);
        Assert.Equal(RoutingReason.ApplicationNotValidated, read.Reason);
        Assert.False(read.CanWrite);
        Assert.Equal(RoutingStatus.Incompatible, service.Run(Change(New, Old) with { Target = identity }, trial: true).Status);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public void AChromeFilenameWithoutTheObservedProductDoesNotEnableWrites()
    {
        using var native = new SimulatedPolicy();
        var candidate = Chrome with { ExecutableDescription = "Unverified product" };
        Assert.False(Service(native, [candidate]).Run(new(RoutingRequestKind.Inspect, Identity), trial: true).CanWrite);
        Assert.Equal(RoutingStatus.Incompatible, Service(native, [candidate]).Run(Change(New, Old), trial: true).Status);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public void ReopenedApplicationReadsWindowsPreferenceWithNewPidWithoutReapplyingIt()
    {
        using var original = new SimulatedPolicy();
        Assert.Equal(RoutingStatus.Confirmed, Service(original).Run(Change(New, Old), trial: true).Status);

        // Only the simulated Windows store survives the new process and new routing operation.
        using var reopened = new SimulatedPolicy { Policy = original.Policy };
        var next = Identity with { ProcessId = 71, Creation = 42, Session = new(New, "instance:reopened") };
        var candidate = Chrome with { Pid = 71, Creation = 42, SessionKeys = [next.Session] };
        var service = Service(reopened, [candidate], _ => new(ProcessState.Alive, 42));
        Assert.Equal(RoutingStatus.IdentityChanged, service.Run(new(RoutingRequestKind.Inspect, Identity), trial: false).Status);
        var observed = service.Run(new(RoutingRequestKind.Inspect, next), trial: false);
        Assert.Equal(new RoutingPolicyPair(New, New), observed.VerifiedPolicy);

        reopened.Policy[RoutingRole.Console] = null;
        Assert.Equal(new RoutingPolicyPair(null, New),
            service.Run(new(RoutingRequestKind.Inspect, next), trial: false).VerifiedPolicy);
        Assert.Empty(reopened.Writes);
    }

    [Fact]
    public void UnpluggedAssignmentRemainsObservableAndCanBeRestoredExplicitly()
    {
        using var native = new SimulatedPolicy();
        var disconnected = Device(Old) with { State = AudioDeviceState.Disconnected };
        var candidate = Chrome with { ActiveEndpoints = [New] };
        var service = new RoutingTransaction(() => native, () => new([candidate], [disconnected, Device(New)], true),
            _ => new(ProcessState.Alive, 17), _ => false);
        var read = service.Run(new(RoutingRequestKind.Inspect, Identity), trial: true);
        Assert.Equal(new RoutingPolicyPair(Old, Old), read.VerifiedPolicy);
        Assert.Equal(New, Assert.Single(read.EffectiveEndpoints!));
        Assert.Empty(native.Writes);

        var restored = service.Run(Change(null, Old), trial: true);
        Assert.Equal(RoutingStatus.Confirmed, restored.Status);
        Assert.Equal(new RoutingPolicyPair(null, null), restored.VerifiedPolicy);
        Assert.All(native.Writes, item => Assert.Null(item.Id));
        Assert.Equal(Old, native.Policy[RoutingRole.Communications]);
    }

    [Fact]
    public Task TopologyUpdatesEndpointStateWithoutDiscardingTheVerifiedPreference() => OnDispatcher(async _ =>
    {
        var control = new SimulatedViewRouting(true);
        var tasks = new List<Task>();
        using var lifetime = new CancellationTokenSource();
        var row = new MixerRoutingRow(control, key => key switch
        {
            "RoutingPolicy" => "{0}: {1}",
            "RoutingEffective" => "{0}",
            _ => key
        }, () => lifetime.Token, tasks.Add, () => { });
        var session = Session(Identity.ProcessId);
        row.Update([session], [Device(Old), Device(New)], inventoryRevision: 10);
        row.Inspect.Execute(null);
        await tasks[^1];

        row.Update([session with { Key = session.Key with { EndpointId = New } }],
            [Device(Old) with { State = AudioDeviceState.Disconnected }, Device(New)], inventoryRevision: 11);
        Assert.Contains("RoutingEndpointDisconnected", row.Configured);
        Assert.Equal(New, row.Effective);
        Assert.DoesNotContain(row.Options, choice => choice.Id == Old);
        Assert.Single(control.Requests);
        row.Update([session], [Device(Old) with { State = AudioDeviceState.Disabled }, Device(New)], inventoryRevision: 12);
        Assert.Contains("RoutingEndpointDisabled", row.Configured);
        row.Update([session], [Device(New)], inventoryRevision: 13);
        Assert.Contains("RoutingEndpointNotFound", row.Configured);
        row.Update([session], [Device(New)], complete: false, inventoryRevision: 13);
        Assert.Contains("RoutingEndpointUnknown", row.Configured);
        row.Update([session], [Device(Old), Device(New)], inventoryRevision: 14);
        Assert.DoesNotContain("RoutingEndpoint", row.Configured);
        Assert.Contains(row.Options, choice => choice.Id == Old);
        Assert.Single(control.Requests);
    });

    [Fact]
    public void RepeatedSimulatedChangesAndRestoresReleaseEveryAdapter()
    {
        using var native = new SimulatedPolicy();
        var service = Service(native);
        void Exercise(int count)
        {
            for (var index = 0; index < count; index++)
            {
                var old = native.Policy[RoutingRole.Console];
                var next = old is null ? New : null;
                Assert.Equal(RoutingStatus.Confirmed, service.Run(Change(next, old), trial: true).Status);
                native.Reads.Clear();
                native.Writes.Clear();
            }
        }

        Exercise(100);
        using var process = Process.GetCurrentProcess();
        process.Refresh();
        var before = (process.WorkingSet64, process.PrivateMemorySize64, process.TotalProcessorTime, process.HandleCount);
        Exercise(2000);
        process.Refresh();
        var after = (process.WorkingSet64, process.PrivateMemorySize64, process.TotalProcessorTime, process.HandleCount);
        output.WriteLine($"Simulated host, 2000 operations: resident {before.WorkingSet64 / 1048576d:F2} -> " +
            $"{after.WorkingSet64 / 1048576d:F2} MiB; private {before.PrivateMemorySize64 / 1048576d:F2} -> " +
            $"{after.PrivateMemorySize64 / 1048576d:F2} MiB; " +
            $"CPU {(after.TotalProcessorTime - before.TotalProcessorTime).TotalMilliseconds:F1} ms; " +
            $"handles {before.HandleCount} -> {after.HandleCount}.");
        Assert.Equal(2100, native.Disposals);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RechecksBothRolesAfterValidationAndBeforeEveryWrite(bool first)
    {
        using var native = new SimulatedPolicy();
        var checks = 0;
        var result = Service(native, active: _ =>
        {
            if (++checks == (first ? 1 : 2))
                native.Policy[first ? RoutingRole.Multimedia : RoutingRole.Console] = null;
            return true;
        }).Run(Change(New, Old), true);

        Assert.Equal(RoutingStatus.ExternalChange, result.Status);
        Assert.Equal(first ? 0 : 1, native.Writes.Count);
        Assert.False(result.CanWrite);
        Assert.Equal(Old, native.Policy[RoutingRole.Communications]);
    }

    [Fact]
    public void FirstFailureStopsBeforeChangingTheOtherRole()
    {
        using var native = new SimulatedPolicy { Reject = ApplicationOutputRole.Console };
        var result = Service(native).Run(Change(null, Old), true);
        Assert.Equal(RoutingStatus.Failed, result.Status);
        Assert.Single(native.Writes);
        Assert.False(result.CanWrite);
        Assert.Equal(Failure, result.Roles![0].HResult);
        Assert.Equal(new RoutingPolicyPair(Old, Old), result.VerifiedPolicy);
    }

    [Theory]
    [InlineData(2, false)]
    [InlineData(3, false)]
    [InlineData(2, true)]
    [InlineData(3, true)]
    public void LostAnchorOrAdditionalOwnerStopsEvenDefaultRestoration(int changeAt, bool anotherPid)
    {
        using var native = new SimulatedPolicy();
        var captures = 0;
        RoutingInventory Capture()
        {
            RoutingCandidate[] changed = anotherPid ? [Chrome, Chrome with { Pid = 87 }] : [Chrome with { SessionKeys = [] }];
            return new(++captures >= changeAt ? changed : [Chrome], [Device(Old)], true);
        }
        var result = new RoutingTransaction(() => native, Capture, _ => new(ProcessState.Alive, 17),
            _ => throw new InvalidOperationException()).Run(Change(null, Old), true);
        Assert.False(result.CanWrite);
        Assert.Null(result.VerifiedPolicy);
        Assert.Equal(changeAt - 2, native.Writes.Count);
        Assert.NotEqual(RoutingStatus.Confirmed, result.Status);
    }

    [Fact]
    public void InterruptedValidationCancelsBeforeSetter()
    {
        using var native = new SimulatedPolicy();
        using var stop = new CancellationTokenSource();
        var service = Service(native, active: _ => { stop.Cancel(); return true; });
        Assert.Throws<OperationCanceledException>(() => service.Run(Change(New, Old), true, stop.Token));
        Assert.Empty(native.Writes);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public void AmbiguousMetadataCannotAuthorizeChrome()
    {
        using var native = new SimulatedPolicy();
        RoutingCandidate[][] rejected =
        [
            [Chrome with { ReportedPidOnly = true }],
            [Chrome with { Details = Chrome.Details! with { ImageHash = RoutingIdentity.ExecutableHashFor(@"exe:D:\CHROME.EXE") } }],
            [Chrome with { Details = Chrome.Details! with { Package = "Package" } }],
            [Chrome with { Details = Chrome.Details! with { Aumid = "A!B" } }],
            [Chrome with { SessionKeys = [Anchor, Anchor] }],
            [Chrome, Chrome with { Creation = 41, ExecutableHash = null, SessionKeys = [] }],
            [Chrome, Chrome with { Pid = 47, ExecutableHash = null, SessionKeys = [], ReportedPidOnly = true }]
        ];
        foreach (var candidates in rejected)
        {
            var service = Service(native, candidates);
            Assert.False(service.Run(new(RoutingRequestKind.Inspect, Identity), true).CanWrite);
            Assert.NotEqual(RoutingStatus.Confirmed, service.Run(Change(New, Old), true).Status);
        }
        Assert.Empty(native.Writes);
    }

    [Theory]
    [InlineData(AudioDeviceState.NotPresent, RoutingEndpointState.NotPresent)]
    [InlineData(AudioDeviceState.Disabled, RoutingEndpointState.Disabled)]
    [InlineData(AudioDeviceState.Disconnected, RoutingEndpointState.Disconnected)]
    [InlineData(AudioDeviceState.Unknown, RoutingEndpointState.Unknown)]
    public void InactiveOutputIsRecognizedButNeverWritten(AudioDeviceState state, RoutingEndpointState expected)
    {
        using var native = new SimulatedPolicy();
        AudioDevice[] devices = [Device(Old), Device(New) with { State = state }];
        Assert.Equal(expected, RoutingEndpoint.Resolve(New, devices, true).State);
        var service = new RoutingTransaction(() => native, () => new([Chrome], devices, true),
            _ => new(ProcessState.Alive, 17), _ => true);
        Assert.Equal(RoutingStatus.DeviceUnavailable, service.Run(Change(New, Old), true).Status);
        Assert.Empty(native.Writes);
    }

    [Fact]
    public async Task IpcCannotInterpretAnOmittedOrDuplicateDestinationAsRestore()
    {
        using var message = new StringWriter();
        await RoutingWire.WriteAsync(message, Change(null, Old), default);
        var json = message.ToString();
        Assert.Equal(Change(null, Old), await RoutingWire.ReadAsync<RoutingRequest>(new StringReader(json), default));
        foreach (var invalid in new[] { json.Replace("\"EndpointId\":null,", ""),
            json.Replace("\"EndpointId\":null", "\"EndpointId\":null,\"EndpointId\":null"),
            json.Replace($"\"Console\":\"{Old}\",", "") })
            await Assert.ThrowsAsync<System.Text.Json.JsonException>(() =>
                RoutingWire.ReadAsync<RoutingRequest>(new StringReader(invalid), default));
    }

    [Fact]
    public void SessionEvidenceAgreesWithCurrentProcessAndAppModel()
    {
        var lifetime = new ProcessLifetime(ProcessState.Alive, 17);
        var session = Session(37);
        RoutingCandidate Describe(AudioSession item, ProcessDetails details) =>
            ProbeInventory.Describe([item], new(lifetime, item.Application!.Key), new(lifetime, details), false);

        var win32 = Describe(session, Chrome.Details!);
        Assert.Equal(TargetEligibility.Eligible, win32.Eligibility);
        Assert.Equal(ApplicationKind.DesktopBrowser, win32.Kind);
        Assert.Null(win32.Details);
        Assert.Equal(CandidateReason.ConflictingIdentity, Describe(session, Chrome.Details! with { ImageHash = "other" }).Reason);
        var app = session with { Application = new("app:Player!Music", "Player", default) };
        var package = new ProcessDetails("player.exe", "Player_package", "Player!Music");
        var packaged = Describe(app, package);
        Assert.Equal(ApplicationKind.Packaged, packaged.Kind);
        Assert.Equal(TargetEligibility.Eligible, packaged.Eligibility);
        Assert.Null(packaged.ExecutableHash);
        Assert.Null(MixerRoutingRow.SelectTarget([app]).Target);
        Assert.Equal(CandidateReason.ConflictingIdentity, Describe(app, package with { Aumid = "Player!Video" }).Reason);
        foreach (var invalid in new[] { session with { ProcessCreation = 32 }, session with { InstanceId = "other" },
            session with { IsMultiProcess = true }, session with { State = AudioStreamState.Unknown } })
        {
            Assert.Equal(TargetEligibility.Ambiguous, Describe(invalid, Chrome.Details!).Eligibility);
            Assert.Null(MixerRoutingRow.SelectTarget([session, invalid]).Target);
        }
    }

    [Fact]
    public Task StableOrderingPreservesSelectionButReplacingAnInstanceRequiresInspection() => OnDispatcher(async _ =>
    {
        var service = new SimulatedViewRouting(true);
        var tasks = new List<Task>();
        var row = new MixerRoutingRow(service, key => key, () => default, tasks.Add, () => { });
        var session = Session(37);
        var second = session with { Key = new(New, "instance:next"), InstanceId = "next" };
        AudioDevice[] outputs = [Device(Old), Device(New)];
        row.Update([session, second], outputs, inventoryRevision: 3);
        row.Inspect.Execute(null);
        await tasks[^1];
        Assert.False(row.CanApply);
        row.SelectedOutput = New;
        row.Update([second, session], outputs, inventoryRevision: 4);
        Assert.True(row.CanApply);
        row.Update([second], outputs, inventoryRevision: 5);
        row.Update([session], outputs, inventoryRevision: 4);
        row.SelectedOutput = "";
        row.Apply.Execute(null);
        Assert.Equal("RoutingStale", row.Status);
        Assert.False(row.CanSelect);
        Assert.Single(service.Requests);
    });

    [Fact]
    public Task IncompleteAndConflictingInventoriesNeverOfferAnUnsafeWrite() => OnDispatcher(async _ =>
    {
        var service = new SimulatedViewRouting(true);
        var tasks = new List<Task>();
        var row = new MixerRoutingRow(service, key => key, () => default, tasks.Add, () => { });
        var session = Session(37);
        AudioDevice[] devices = [Device(Old), Device(New), Device(New), Device("input") with { Direction = AudioDirection.Input }];
        row.Update([session], devices);
        row.Inspect.Execute(null);
        await tasks[^1];
        Assert.Equal(["", Old], row.Options.Select(option => option.Id));
        Assert.Equal(RoutingEndpointState.Unknown, RoutingEndpoint.Resolve(New, devices, true).State);
        row.SelectedOutput = "";
        Assert.True(row.CanApply);
        row.Update([session], devices, inventoryComplete: false);
        Assert.False(row.CanApply);
        Assert.Equal("RoutingObservationUnknown", row.Effective);
        row.Update([session], devices, complete: false);
        Assert.False(row.CanSelect);
        Assert.Single(service.Requests);
    });

    [Fact]
    public Task NewerMonitorObservationWinsOverAnInFlightInspectionAndRoleDefaultsStayDistinct() => OnDispatcher(async _ =>
    {
        var service = new SimulatedViewRouting(true) { Pending = new(TaskCreationOptions.RunContinuationsAsynchronously) };
        var tasks = new List<Task>();
        var row = new MixerRoutingRow(service, key => key switch
        {
            "RoutingPolicy" => "{0} {1}", "RoutingEffective" => "{0}", "RoutingDefaultDevice" => "Default ({0})",
            "RoutingRoleCode" => "{0} 0x{1:X8}", _ => key
        }, () => default, tasks.Add, () => { });
        var session = Session(37);
        AudioDevice[] outputs = [Device(Old) with { DefaultRoles = AudioDeviceRoles.Console },
            Device(New) with { DefaultRoles = AudioDeviceRoles.Multimedia }];
        row.Update([session], outputs, inventoryRevision: 1);
        row.Inspect.Execute(null);
        row.Update([session with { State = AudioStreamState.Inactive }], outputs, inventoryRevision: 2);
        service.Pending.SetResult(new(RoutingStatus.Ready,
            [new(ApplicationOutputRole.Console, null, true, HResult: 0), new(ApplicationOutputRole.Multimedia, null, true)],
            [Old], true));
        await tasks[^1];
        Assert.Contains($"Default ({Old})", row.Configured);
        Assert.Contains($"Default ({New})", row.Configured);
        Assert.Equal("RoutingNoStream", row.Effective);
        Assert.Equal("RoutingSplit", row.PlaybackHint);
        Assert.Contains("0x00000000", row.Diagnostics);
        Assert.DoesNotContain(Identity.ExecutableHash, row.Diagnostics);
        Assert.False(row.CanApply);
    });

    [Fact]
    public Task ProfilesAndDuplicationAllowInspectionButExcludeConcurrentWrites() => OnDispatcher(async _ =>
    {
        var activity = new RoutingActivity();
        var service = new SimulatedViewRouting(true);
        var tasks = new List<Task>();
        var row = new MixerRoutingRow(service, key => key, () => default, tasks.Add, () => { }, activity);
        row.Update([Session(37)], [Device(Old), Device(New)]);
        activity.Update(true, false);
        row.Inspect.Execute(null);
        await tasks[^1];
        row.SelectedOutput = "";
        Assert.Equal("RoutingDuplicationActive", row.Status);
        row.Apply.Execute(null);
        activity.Update(false, true);
        Assert.Equal("RoutingProfileBusy", row.Status);
        row.Apply.Execute(null);
        Assert.Single(service.Requests);
        activity.Update(false, false);
        service.Pending = new(TaskCreationOptions.RunContinuationsAsynchronously);
        row.Apply.Execute(null);
        Assert.True(activity.Writing);
        Assert.Null(service.Requests[1].EndpointId);
        service.Pending.SetResult(new(RoutingStatus.Timeout));
        await tasks[^1];
        Assert.False(activity.Writing);
        Assert.False(row.CanSelect);
        Assert.True(row.CanInspect);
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
        public TaskCompletionSource<RoutingResult>? Pending { get; set; }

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
        public Dictionary<RoutingRole, string?> Policy { get; init; } = Enum.GetValues<RoutingRole>()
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
