using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AudioControl.Core;
using AudioControl.RoutingProbe;

namespace AudioControl.Tests;

public sealed class RoutingPolicyProbeTests
{
    private const string First = "{0.0.0.00000000}.{01234567-89ab-cdef-0123-456789abcdef}";
    private const string Second = "{0.0.0.00000000}.{11234567-89ab-cdef-0123-456789abcdef}";
    private const string Wrapped = @"\\?\SWD#MMDEVAPI#" + First + "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const int NoInterface = unchecked((int)0x80004002);
    private const int Failure = unchecked((int)0x80004005);
    private static readonly RoutingCandidate Candidate = new(ApplicationKind.Win32, TargetEligibility.Eligible, 37, 17, [First]);

    [Fact]
    public void DetectionReportsVariantWithoutInventoryOrGetter()
    {
        var native = new SimulatedSession(ProbeCapability.DetectionOnly);
        var probe = new RoutingPolicyProbe(() => native, _ => throw new InvalidOperationException());
        var result = probe.Run(() => throw new InvalidOperationException());
        Assert.Equal(ProbeCapability.DetectionOnly, result.Capability);
        Assert.Equal(new[] { new ActivationAttempt(FactoryVariant.Modern, 0), new(FactoryVariant.Downlevel, NoInterface) },
            result.Activations);
        Assert.Equal(QueryCoverage.None, result.Coverage);
        Assert.Empty(native.Calls);
        Assert.Equal(1, native.Disposals);
    }

    [Theory]
    [InlineData((int)ProbeCapability.Unavailable)]
    [InlineData((int)ProbeCapability.ActivationError)]
    public void UnavailableOrFailedActivationDoesNotRequestInventory(int capabilityCode)
    {
        var capability = (ProbeCapability)capabilityCode;
        var native = new SimulatedSession(capability);
        var probe = new RoutingPolicyProbe(() => native, _ => throw new InvalidOperationException());
        var result = probe.Run(() => throw new InvalidOperationException());
        Assert.Equal(capability, result.Capability);
        Assert.Empty(result.Observations);
        Assert.Empty(native.Calls);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public void OnlyTheResearchBuildAndArchitectureCanCallThePrivateGetter()
    {
        Assert.True(WindowsRoutingPolicySession.IsQueryBuild(26300, 10248, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26300, 10248, Architecture.Arm64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26200, 10248, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(28000, 3779, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26300, null, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26300, 10075, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26300, 10249, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(26100, 10248, Architecture.X64));
        Assert.False(WindowsRoutingPolicySession.IsQueryBuild(22631, 10248, Architecture.X64));
    }

    [Fact]
    public void UsesOnlyTheReadContractAndConsultsRolesSeparately()
    {
        var native = new SimulatedSession();
        var report = Run(native, [Candidate], [Device(First, AudioDeviceState.Active, AudioDeviceRoles.Console)]);
        Assert.Equal(new[]
        {
            (Candidate.Pid, RoutingRole.Console), (Candidate.Pid, RoutingRole.Multimedia),
            (Candidate.Pid, RoutingRole.Communications)
        }, native.Calls);
        Assert.Equal(QueryCoverage.Complete, report.Coverage);
        Assert.All(report.Observations, item => Assert.Equal(PolicyState.Default, item.State));
        Assert.Equal(EffectiveRoute.Matches, report.Observations.First().Effective);
        Assert.Equal(EffectiveRoute.NotCompared, report.Observations.ElementAt(1).Effective);
        Assert.Equal(1, native.Disposals);
    }

    [Theory]
    [InlineData((int)TargetEligibility.Unsupported, (int)PolicyState.Unsupported)]
    [InlineData((int)TargetEligibility.Ambiguous, (int)PolicyState.Ambiguous)]
    [InlineData((int)TargetEligibility.Exited, (int)PolicyState.ProcessExited)]
    [InlineData((int)TargetEligibility.Inaccessible, (int)PolicyState.ProcessInaccessible)]
    public void ExcludesIneligibleDestinations(int eligibility, int expected)
    {
        var native = new SimulatedSession();
        var result = Run(native, [Candidate with { Eligibility = (TargetEligibility)eligibility }], []);
        Assert.Equal((PolicyState)expected, Assert.Single(result.Observations).State);
        Assert.Empty(native.Calls);
    }

    [Theory]
    [InlineData((int)ProcessState.Exited, 17, (int)PolicyState.ProcessExited)]
    [InlineData((int)ProcessState.Alive, 18, (int)PolicyState.ProcessReused)]
    [InlineData((int)ProcessState.Inaccessible, 0, (int)PolicyState.ProcessInaccessible)]
    public void RechecksIdentityBeforeCalling(int state, long creation, int expected)
    {
        var native = new SimulatedSession();
        var result = Run(native, [Candidate], [], _ => new((ProcessState)state, creation));
        Assert.Equal((PolicyState)expected, Assert.Single(result.Observations).State);
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void DiscardsResultIfProcessExitsOrPidChangesDuringQuery()
    {
        var native = new SimulatedSession { Result = _ => new(0, Wrapped) };
        var times = new Queue<ProcessLifetime>([new(ProcessState.Alive, 17), new(ProcessState.Alive, 18)]);
        var result = Run(native, [Candidate], [Device(First, AudioDeviceState.Active)], _ => times.Dequeue());
        Assert.Equal(PolicyState.ProcessReused, Assert.Single(result.Observations).State);
        Assert.Single(native.Calls);
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public void QueryErrorRemainsDistinctFromAnEmptySuccessfulResult()
    {
        var native = new SimulatedSession
        {
            Result = role => role == RoutingRole.Communications ? new(Failure, null) : new(0, null)
        };
        var report = Run(native, [Candidate], []);
        Assert.Equal(QueryCoverage.Partial, report.Coverage);
        var last = report.Observations.Last();
        Assert.Equal(PolicyState.QueryError, last.State);
        Assert.Equal(Failure, last.HResult);
        Assert.Equal(1, native.Disposals);
    }

    [Theory]
    [InlineData(AudioDeviceState.Disconnected, (int)PolicyState.AssignedUnavailable)]
    [InlineData(AudioDeviceState.Disabled, (int)PolicyState.AssignedUnavailable)]
    [InlineData(AudioDeviceState.NotPresent, (int)PolicyState.AssignedUnavailable)]
    [InlineData(AudioDeviceState.Unknown, (int)PolicyState.Unknown)]
    public void KeepsConfiguredEndpointEvenWhenUnavailable(AudioDeviceState state, int expected)
    {
        var native = new SimulatedSession { Result = _ => new(0, Wrapped) };
        var report = Run(native, [Candidate], [Device(First, state)]);
        Assert.All(report.Observations, item =>
        {
            Assert.Equal((PolicyState)expected, item.State);
            Assert.Equal(state.ToString(), item.EndpointState.ToString());
        });
    }

    [Fact]
    public void MissingKnownEndpointRequiresACompleteInventory()
    {
        var native = new SimulatedSession { Result = _ => new(0, Wrapped) };
        Assert.All(Run(native, [Candidate], []).Observations,
            row => Assert.Equal(PolicyState.AssignedUnavailable, row.State));
        Assert.All(Run(native, [Candidate], [], complete: false).Observations,
            row => Assert.Equal(PolicyState.Unknown, row.State));
    }

    [Theory]
    [InlineData(1, null)]
    [InlineData(0, "unrecognized-id")]
    public void UnknownReturnedPolicyIsNotTreatedAsDefault(int hresult, string? id)
    {
        var native = new SimulatedSession { Result = _ => new(hresult, id) };
        Assert.All(Run(native, [Candidate], []).Observations, row => Assert.Equal(PolicyState.Unknown, row.State));
    }

    [Fact]
    public void ExplicitPolicyIsComparedSeparatelyWithObservedSessions()
    {
        var native = new SimulatedSession { Result = _ => new(0, Wrapped) };
        var report = Run(native,
            [Candidate with { ActiveEndpoints = [Second] }, Candidate with { ActiveEndpoints = [First, Second] },
                Candidate with { ActiveEndpoints = [] }],
            [Device(First, AudioDeviceState.Active), Device(Second, AudioDeviceState.Active)]);

        Assert.All(report.Observations, row => Assert.Equal(PolicyState.Assigned, row.State));
        Assert.Equal(new[] { EffectiveRoute.Differs, EffectiveRoute.Mixed, EffectiveRoute.NoActiveSession },
            report.Observations.Select(row => row.Effective).Distinct());
    }

    [Fact]
    public void DisposesAfterInventoryFailure()
    {
        var native = new SimulatedSession();
        var probe = new RoutingPolicyProbe(() => native, _ => new(ProcessState.Alive, 17));
        Assert.Throws<InvalidOperationException>(() => probe.Run(() => throw new InvalidOperationException()));
        Assert.Equal(1, native.Disposals);
    }

    [Fact]
    public void OfficialFallbackUsesOnlyTheDocumentedUriThroughShell()
    {
        var observed = new List<ProcessStartInfo>();
        RoutingSettings.Open(observed.Add);
        var launch = Assert.Single(observed);
        Assert.Equal("ms-settings:apps-volume", launch.FileName);
        Assert.True(launch.UseShellExecute);
        Assert.Empty(launch.Arguments);
    }

    [Fact]
    public void VerboseAndAggregateHaveDifferentDisclosure()
    {
        var native = new SimulatedSession { Result = role => role == RoutingRole.Communications ? new(Failure, null) : new(0, Wrapped) };
        var target = Candidate with { Details = new("player.exe", "Package_Full", "Package!App") };
        var device = Device(First, AudioDeviceState.Active) with { Name = "Headphones" };
        var report = Run(native, [target], [device]);
        using var aggregate = new StringWriter();
        using var verbose = new StringWriter();
        ProbeOutput.Write(aggregate, report, false);
        ProbeOutput.Write(verbose, report, true);

        Assert.Contains("Role=Communications Policy=QueryError", aggregate.ToString());
        Assert.DoesNotContain("PID=", aggregate.ToString());
        Assert.DoesNotContain("Package_Full", aggregate.ToString());
        Assert.DoesNotContain("Headphones", aggregate.ToString());
        Assert.Contains("PID=37", verbose.ToString());
        Assert.Contains("Process=\"player.exe\"", verbose.ToString());
        Assert.Contains("Package=\"Package_Full\"", verbose.ToString());
        Assert.Contains("AUMID=\"Package!App\"", verbose.ToString());
        Assert.Contains("ActiveOutputs=[\"Headphones\"]", verbose.ToString());
        Assert.Contains("Policy=Assigned ConfiguredOutput=\"Headphones\" Effective=Matches HRESULT=0x00000000", verbose.ToString());
        Assert.Contains("HRESULT=0x80004005", verbose.ToString());
    }

    [Fact]
    public void MultiProcessSessionExposesOnlyReportedPidAndNeverQueriesPolicy()
    {
        var audio = SessionFor(null) with { IsMultiProcess = true };
        var current = new ProcessSnapshot(new(ProcessState.Alive, 17), new("host.exe", null, null));
        var target = ProbeInventory.Describe([audio], null, current, true);
        var native = new SimulatedSession();
        var report = Run(native, [target], []);
        using var output = new StringWriter();
        ProbeOutput.Write(output, report, true);
        Assert.Equal(CandidateReason.MultiProcessSession, target.Reason);
        Assert.Equal(ApplicationKind.Unattributed, target.Kind);
        Assert.Contains("Metadata=ReportedPidOnly Reason=MultiProcessSession Decision=Ambiguous", output.ToString());
        Assert.Contains("Role=Multimedia Policy=NotQueried", output.ToString());
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void PackageMetadataDoesNotOverrideAmbiguousSessionAttribution()
    {
        var snapshot = new ProcessSnapshot(new(ProcessState.Alive, 17), new("host.exe", "SamplePackage", "Sample!App"));
        var target = ProbeInventory.Describe([SessionFor("")], new IdentityEvidence(snapshot.Lifetime, ""), snapshot, true);
        Assert.Equal(CandidateReason.SharedHostWithoutAumid, target.Reason);
        Assert.Equal(TargetEligibility.Ambiguous, target.Eligibility);
        Assert.Equal("SamplePackage", target.Details?.Package);
        Assert.DoesNotContain(Run(new SimulatedSession(), [target], []).Observations, row => row.Role.HasValue);
    }

    [Fact]
    public void PidReuseBetweenInventoryAndMetadataCaptureHidesNewProcess()
    {
        var snapshot = new ProcessSnapshot(new(ProcessState.Alive, 18), new("other.exe", "OtherPackage", "Other!App"));
        var target = ProbeInventory.Describe([SessionFor("app:Player!App")],
            new IdentityEvidence(new(ProcessState.Alive, 17), "app:Player!App"), snapshot, true);
        Assert.Equal(CandidateReason.ProcessReused, target.Reason);
        Assert.Null(target.Details);
        var native = new SimulatedSession();
        Run(native, [target], []);
        Assert.Empty(native.Calls);
    }

    [Fact]
    public void PidReuseDuringLaterRoleDiscardsPreviousConfirmedRoleAndMetadata()
    {
        var native = new SimulatedSession { Result = _ => new(0, Wrapped) };
        var times = new Queue<ProcessLifetime>([new(ProcessState.Alive, 17), new(ProcessState.Alive, 17),
            new(ProcessState.Alive, 17), new(ProcessState.Alive, 18)]);
        var report = Run(native, [Candidate with { Details = new("player.exe", null, null) }],
            [Device(First, AudioDeviceState.Active)], _ => times.Dequeue());
        var candidate = Assert.Single(report.Candidates);
        Assert.Null(candidate.Target.Details);
        Assert.Empty(candidate.ActiveOutputs);
        var row = Assert.Single(candidate.Observations);
        Assert.Equal(RoutingRole.Multimedia, row.Role);
        Assert.Equal(PolicyState.ProcessReused, row.State);
        Assert.Equal(0, row.HResult);
        Assert.Equal(2, native.Calls.Count);
        Assert.Equal(QueryCoverage.None, report.Coverage);
    }

    private static AudioSession SessionFor(string? key) =>
        AudioSessionGroupingTests.Session("session") with
        {
            ProcessId = Candidate.Pid,
            Application = key is null ? null : new AudioApplicationIdentity(key, null, default)
        };

    private static ProbeReport Run(SimulatedSession native, RoutingCandidate[] targets, AudioDevice[] devices,
        Func<uint, ProcessLifetime>? lifetime = null, bool complete = true)
    {
        var probe = new RoutingPolicyProbe(() => native, lifetime ?? (_ => new(ProcessState.Alive, 17)));
        return probe.Run(() => new(targets, devices, complete));
    }

    private static AudioDevice Device(string id, AudioDeviceState state, AudioDeviceRoles roles = AudioDeviceRoles.None) =>
        new(id, null, AudioDirection.Output, state, roles, null, null);

    private sealed class SimulatedSession(ProbeCapability capability = ProbeCapability.Available) : IRoutingPolicySession
    {
        public ProbeCapability Capability => capability;
        public int InitializationResult => capability == ProbeCapability.ActivationError ? Failure : 0;
        public IReadOnlyList<ActivationAttempt> Activations { get; } =
            [new(FactoryVariant.Modern, capability == ProbeCapability.Unavailable ? NoInterface : 0),
                new(FactoryVariant.Downlevel, NoInterface)];
        public List<(uint Pid, RoutingRole Role)> Calls { get; } = [];
        public int Disposals { get; private set; }
        public Func<RoutingRole, NativePolicyRead> Result { get; init; } = _ => new(0, null);

        public NativePolicyRead Read(uint pid, RoutingRole role)
        {
            Calls.Add((pid, role));
            return Result(role);
        }
        public void Dispose() => Disposals++;
    }
}
