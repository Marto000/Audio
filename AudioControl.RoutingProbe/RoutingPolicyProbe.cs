using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal enum FactoryVariant { Modern, Downlevel }
internal enum ProbeCapability { Available, DetectionOnly, Unavailable, ActivationError }
internal enum RoutingRole { Console, Multimedia, Communications }
internal enum ApplicationKind { Win32, DesktopBrowser, Packaged, Aumid, Unattributed, SystemSounds }
internal enum TargetEligibility { Eligible, Unsupported, Ambiguous, Exited, Inaccessible }
internal enum CandidateReason
{
    None, SystemSounds, NoProcessId, MultiProcessSession, NoProcessObservation, ProcessNotVerified,
    ProcessExited, ProcessInaccessible, ProcessReused, NoApplicationIdentity, SharedHostWithoutAumid,
    NoStableApplicationIdentity, ConflictingIdentity, InconsistentSession
}
internal enum ProcessState { Alive, Exited, Inaccessible }
internal enum PolicyState
{
    Default, Assigned, AssignedUnavailable, Unknown, QueryError, Unsupported,
    Ambiguous, ProcessExited, ProcessReused, ProcessInaccessible
}
internal enum EffectiveRoute { NotCompared, NoActiveSession, Matches, Differs, Mixed }
internal enum QueryCoverage { None, Complete, Partial }

internal readonly record struct ProcessLifetime(ProcessState State, long Creation = 0, int? HResult = null);
internal readonly record struct ActivationAttempt(FactoryVariant Variant, int HResult);
internal readonly record struct NativePolicyRead(int HResult, string? DeviceInterfaceId);

internal sealed record RoutingCandidate(ApplicationKind Kind, TargetEligibility Eligibility, uint Pid,
    long Creation, IReadOnlyList<string> ActiveEndpoints, CandidateReason Reason = CandidateReason.None,
    ProcessDetails? Details = null, bool ReportedPidOnly = false, int? ProcessHResult = null,
    string? ExecutableHash = null, AudioSessionKey[]? SessionKeys = null, string? ExecutableDescription = null);
internal sealed record RoutingInventory(IReadOnlyList<RoutingCandidate> Candidates,
    IReadOnlyList<AudioDevice> Devices, bool Complete);
internal sealed record PolicyObservation(ApplicationKind Kind, RoutingRole? Role, PolicyState State,
    EffectiveRoute Effective = EffectiveRoute.NotCompared, int? HResult = null, string? ConfiguredOutput = null,
    RoutingEndpointState? EndpointState = null);
internal sealed record CandidateReport(RoutingCandidate Target, IReadOnlyList<string?> ActiveOutputs,
    IReadOnlyList<PolicyObservation> Observations);
internal sealed record ProbeReport(ProbeCapability Capability, int InitializationResult,
    IReadOnlyList<ActivationAttempt> Activations, IReadOnlyList<CandidateReport> Candidates, QueryCoverage Coverage)
{
    public IEnumerable<PolicyObservation> Observations => Candidates.SelectMany(candidate => candidate.Observations);
}

internal interface IRoutingPolicySession : IDisposable
{
    ProbeCapability Capability { get; }
    int InitializationResult { get; }
    IReadOnlyList<ActivationAttempt> Activations { get; }
    NativePolicyRead Read(uint pid, RoutingRole role);
}

internal sealed class RoutingPolicyProbe(Func<IRoutingPolicySession> open, Func<uint, ProcessLifetime> processLifetime)
{
    private static readonly RoutingRole[] Roles = [RoutingRole.Console, RoutingRole.Multimedia, RoutingRole.Communications];
    internal const string DeviceInterfacePrefix = @"\\?\SWD#MMDEVAPI#";
    internal const string RenderInterfaceSuffix = "#{e6327cad-dcec-4949-ae8a-991e976a79d2}";
    private const string RenderEndpointPrefix = "{0.0.0.00000000}.";

    public ProbeReport Run(Func<RoutingInventory>? getInventory)
    {
        using var session = open();
        if (session.Capability != ProbeCapability.Available || getInventory is null)
            return new(session.Capability, session.InitializationResult, session.Activations, [], QueryCoverage.None);

        var inventory = getInventory();
        var candidates = inventory.Candidates.Select(target => Query(target, session, inventory)).ToArray();
        var observations = candidates.SelectMany(candidate => candidate.Observations).ToArray();
        var confirmed = observations.Count(observation => observation.State is
            PolicyState.Default or PolicyState.Assigned or PolicyState.AssignedUnavailable);
        var coverage = confirmed == 0 ? QueryCoverage.None :
            confirmed == observations.Length && inventory.Complete ? QueryCoverage.Complete : QueryCoverage.Partial;
        return new(session.Capability, session.InitializationResult, session.Activations, candidates, coverage);
    }

    private CandidateReport Query(RoutingCandidate target, IRoutingPolicySession session, RoutingInventory inventory)
    {
        var observations = new List<PolicyObservation>();
        var outputs = target.ActiveEndpoints.Select(id => inventory.Devices.FirstOrDefault(device =>
            device.Direction == AudioDirection.Output && EqualId(device.Id, id))?.Name).ToArray();
        if (target.Eligibility != TargetEligibility.Eligible)
        {
            var skipped = target.Eligibility switch
            {
                TargetEligibility.Ambiguous => PolicyState.Ambiguous,
                TargetEligibility.Exited => PolicyState.ProcessExited,
                TargetEligibility.Inaccessible => PolicyState.ProcessInaccessible,
                _ => PolicyState.Unsupported
            };
            return new(target, outputs, [new(target.Kind, null, skipped)]);
        }

        foreach (var role in Roles)
        {
            var current = processLifetime(target.Pid);
            if (InvalidLifetime(target, current) is { } beforeRead)
                return Invalidate(target, role, beforeRead, current, null);

            var result = session.Read(target.Pid, role);
            current = processLifetime(target.Pid);
            if (InvalidLifetime(target, current) is { } afterRead)
                return Invalidate(target, role, afterRead, current, result.HResult);

            observations.Add(Interpret(target, role, result, inventory));
        }
        return new(target, outputs, observations);
    }

    private static CandidateReport Invalidate(RoutingCandidate target, RoutingRole role, PolicyState state,
        ProcessLifetime current, int? getterResult)
    {
        var reason = state switch
        {
            PolicyState.ProcessExited => CandidateReason.ProcessExited,
            PolicyState.ProcessReused => CandidateReason.ProcessReused,
            _ => CandidateReason.ProcessInaccessible
        };
        // Discard the whole candidate's policy if continuity could not be established across the reads.
        var invalidated = target with { Details = null, Reason = reason, ProcessHResult = current.HResult };
        return new(invalidated, [], [new(target.Kind, role, state, HResult: getterResult)]);
    }

    private static PolicyState? InvalidLifetime(RoutingCandidate target, ProcessLifetime current) =>
        current.State switch
        {
            ProcessState.Exited => PolicyState.ProcessExited,
            ProcessState.Inaccessible => PolicyState.ProcessInaccessible,
            _ when current.Creation != target.Creation => PolicyState.ProcessReused,
            _ => null
        };

    private static PolicyObservation Interpret(RoutingCandidate target, RoutingRole role, NativePolicyRead result,
        RoutingInventory inventory)
    {
        if (result.HResult < 0)
            return new(target.Kind, role, PolicyState.QueryError, HResult: result.HResult);
        if (result.HResult != 0)
            return new(target.Kind, role, PolicyState.Unknown, HResult: result.HResult);

        var outputs = inventory.Devices.Where(device => device.Direction == AudioDirection.Output);
        if (string.IsNullOrEmpty(result.DeviceInterfaceId))
        {
            var defaultRole = role switch
            {
                RoutingRole.Console => AudioDeviceRoles.Console,
                RoutingRole.Multimedia => AudioDeviceRoles.Multimedia,
                _ => AudioDeviceRoles.Communications
            };
            var defaults = outputs.Where(device => device.State == AudioDeviceState.Active &&
                device.DefaultRoles.HasFlag(defaultRole)).ToArray();
            var device = inventory.Complete && defaults.Length == 1 ? defaults[0] : null;
            return new(target.Kind, role, PolicyState.Default, inventory.Complete ? Compare(target, device?.Id) : EffectiveRoute.NotCompared,
                result.HResult, device?.Name, RoutingEndpointState.Default);
        }

        var id = UnwrapEndpoint(result.DeviceInterfaceId);

        if (!IsRecognizedRenderEndpoint(id))
            return new(target.Kind, role, PolicyState.Unknown, HResult: result.HResult);

        var endpoint = RoutingEndpoint.Resolve(id, inventory.Devices, inventory.Complete);
        var state = endpoint.State switch
        {
            RoutingEndpointState.Available => PolicyState.Assigned,
            RoutingEndpointState.Unknown => PolicyState.Unknown,
            _ => PolicyState.AssignedUnavailable
        };
        return new(target.Kind, role, state,
            inventory.Complete && state != PolicyState.Unknown ? Compare(target, id) : EffectiveRoute.NotCompared,
            result.HResult, endpoint.Name, endpoint.State);
    }

    internal static string UnwrapEndpoint(string value) =>
        value.StartsWith(DeviceInterfacePrefix, StringComparison.OrdinalIgnoreCase) &&
        value.EndsWith(RenderInterfaceSuffix, StringComparison.OrdinalIgnoreCase)
            ? value[DeviceInterfacePrefix.Length..^RenderInterfaceSuffix.Length] : value;

    internal static bool IsRecognizedRenderEndpoint(string id) =>
        id.Length == RenderEndpointPrefix.Length + 38 &&
        id.StartsWith(RenderEndpointPrefix, StringComparison.OrdinalIgnoreCase) &&
        Guid.TryParseExact(id.AsSpan(RenderEndpointPrefix.Length), "B", out _);

    private static EffectiveRoute Compare(RoutingCandidate target, string? endpoint)
    {
        if (target.ActiveEndpoints.Count == 0)
            return EffectiveRoute.NoActiveSession;
        if (endpoint is null)
            return EffectiveRoute.NotCompared;

        var matches = target.ActiveEndpoints.Count(value => EqualId(value, endpoint));
        return matches == 0 ? EffectiveRoute.Differs :
            matches == target.ActiveEndpoints.Count ? EffectiveRoute.Matches : EffectiveRoute.Mixed;
    }

    private static bool EqualId(string left, string right) => StringComparer.Ordinal.Equals(left, right);
}
