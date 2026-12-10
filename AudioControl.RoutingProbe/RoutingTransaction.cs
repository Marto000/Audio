using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal interface IRoutingWriter : IRoutingPolicySession
{
    bool CanWrite { get; }
    int Write(uint pid, ApplicationOutputRole role, string? endpointId);
}

internal sealed class RoutingTransaction(Func<IRoutingWriter> open, Func<RoutingInventory> capture,
    Func<uint, ProcessLifetime> processLifetime, Func<string, bool> isActiveOutput)
{
    private static readonly ApplicationOutputRole[] Roles = [ApplicationOutputRole.Console, ApplicationOutputRole.Multimedia];

    public RoutingResult Run(RoutingRequest request, bool trial)
    {
        if (!Valid(request))
            return new(RoutingStatus.Failed);
        var applying = request.Kind == RoutingRequestKind.Apply;
        if (applying && !trial)
            return new(RoutingStatus.Disabled);

        using var access = open();
        if (access.Capability != ProbeCapability.Available)
            return new(RoutingStatus.Incompatible, Reason: RoutingReason.InterfaceUnavailable);
        if (applying && !access.CanWrite)
            return new(RoutingStatus.Disabled);

        var target = request.Target;
        if (!IsSameProcess(target))
            return new(RoutingStatus.IdentityChanged);

        var inventory = capture();
        var candidate = FindCandidate(inventory, target);
        if (candidate is null || candidate.SessionKeys?.Contains(target.Session) != true)
            return new(RoutingStatus.IdentityChanged);
        if (applying && !inventory.Complete)
            return new(RoutingStatus.PolicyUnknown);
        if (candidate.Eligibility != TargetEligibility.Eligible || candidate.Details is not { Unpackaged: true } ||
            inventory.Candidates.Any(other => other.Pid != target.ProcessId && other.ExecutableHash == target.ExecutableHash))
            return new(RoutingStatus.Incompatible, Reason: RoutingReason.ProcessNotEligible);

        // These metadata identify the physically tested product after the live process and session checks above.
        var verifiedProduct = candidate.Kind == ApplicationKind.DesktopBrowser &&
            string.Equals(candidate.Details.Name, "chrome.exe", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.ExecutableDescription, "Google Chrome", StringComparison.OrdinalIgnoreCase);
        if (applying && !verifiedProduct)
            return new(RoutingStatus.Incompatible, Reason: RoutingReason.ApplicationNotValidated);

        var before = ReadBoth(access, target);
        if (before is null)
            return new(RoutingStatus.IdentityChanged);
        string[]? effective = inventory.Complete ? candidate.ActiveEndpoints.ToArray() : null;
        if (before.Any(role => !role.Known))
            return new(RoutingStatus.PolicyUnknown, before, effective);
        if (!applying)
            return new(RoutingStatus.Ready, before, effective, verifiedProduct && trial && access.CanWrite && inventory.Complete,
                verifiedProduct ? RoutingReason.None : RoutingReason.ApplicationNotValidated);

        if (request.Expected != new RoutingPolicyPair(before[0].EndpointId, before[1].EndpointId))
            return new(RoutingStatus.ExternalChange, before, effective, true);
        if (request.EndpointId is { } endpoint && !IsActiveAtCapture(inventory, endpoint))
            return new(RoutingStatus.DeviceUnavailable, before, effective, true);

        var attempted = new Dictionary<ApplicationOutputRole, int>();
        var status = RoutingStatus.Confirmed;
        foreach (var original in before)
        {
            if (original.EndpointId == request.EndpointId)
                continue;

            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);
            var current = ReadRole(access, target, original.Role);
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);
            if (current.Known && current.EndpointId == request.EndpointId)
                continue;
            if (!current.Known || current.EndpointId != original.EndpointId)
            {
                status = current.Known ? RoutingStatus.ExternalChange : RoutingStatus.PolicyUnknown;
                break;
            }
            if (request.EndpointId is { } destination && !isActiveOutput(destination))
            {
                status = RoutingStatus.DeviceUnavailable;
                break;
            }
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);

            attempted.Add(original.Role, access.Write(target.ProcessId, original.Role, request.EndpointId));
        }

        var after = ReadBoth(access, target);
        if (after is null)
            return new(RoutingStatus.IdentityChanged);
        for (var index = 0; index < after.Length; index++)
        {
            var observed = after[index];
            var wrote = attempted.TryGetValue(observed.Role, out var hr);
            after[index] = observed with
            {
                Confirmed = observed.Known && observed.EndpointId == request.EndpointId && (!wrote || hr == 0),
                HResult = wrote && hr != 0 ? hr : observed.HResult
            };
        }

        var confirmationCount = after.Count(role => role.Confirmed);
        if (attempted.Count > 0)
        {
            // The old instance can vanish when its flow moves. The same verified process can still be observed.
            var observed = capture();
            var refreshed = FindCandidate(observed, target);
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);
            effective = observed.Complete && (refreshed is null || refreshed.Eligibility == TargetEligibility.Eligible)
                ? refreshed?.ActiveEndpoints.ToArray() ?? [] : null;
            status = confirmationCount == Roles.Length ? RoutingStatus.Confirmed :
                confirmationCount > 0 ? RoutingStatus.Partial : RoutingStatus.Failed;
        }
        else if (status == RoutingStatus.Confirmed && confirmationCount != Roles.Length)
            status = RoutingStatus.ExternalChange;

        return new(status, after, effective, after.All(role => role.Known));
    }

    internal static bool Valid(RoutingRequest request) =>
        request.Target is { ProcessId: > 0, Creation: > 0, ExecutableHash: { Length: 64 } hash,
            Session: { EndpointId: { Length: > 0 and <= 512 }, InstanceKey: { Length: > 9 and <= 4096 } key } } &&
        hash.All(Uri.IsHexDigit) && key.StartsWith("instance:", StringComparison.Ordinal) &&
        request.Kind switch
        {
            RoutingRequestKind.Inspect => request.Expected is null && request.EndpointId is null,
            RoutingRequestKind.Apply => request.Expected is { } expected &&
                ValidEndpoint(request.EndpointId) && ValidEndpoint(expected.Console) && ValidEndpoint(expected.Multimedia),
            _ => false
        };

    private static bool ValidEndpoint(string? id) =>
        id is null || id.Length <= 128 && RoutingPolicyProbe.IsRecognizedRenderEndpoint(id);

    private static bool IsActiveAtCapture(RoutingInventory inventory, string id) =>
        inventory.Devices.Any(device => device.Id == id && device.Direction == AudioDirection.Output &&
            device.State == AudioDeviceState.Active);

    private static RoutingCandidate? FindCandidate(RoutingInventory inventory, RoutingIdentity target) =>
        inventory.Candidates.FirstOrDefault(item => item.Pid == target.ProcessId &&
            item.Creation == target.Creation && item.ExecutableHash == target.ExecutableHash);

    private bool IsSameProcess(RoutingIdentity target) =>
        processLifetime(target.ProcessId) is { State: ProcessState.Alive } current && current.Creation == target.Creation;

    private RoutingRoleResult[]? ReadBoth(IRoutingPolicySession access, RoutingIdentity target)
    {
        var result = new RoutingRoleResult[Roles.Length];
        for (var index = 0; index < Roles.Length; index++)
        {
            if (!IsSameProcess(target))
                return null;
            result[index] = ReadRole(access, target, Roles[index]);
            if (!IsSameProcess(target))
                return null;
        }
        return result;
    }

    private static RoutingRoleResult ReadRole(IRoutingPolicySession access, RoutingIdentity target, ApplicationOutputRole role)
    {
        var value = access.Read(target.ProcessId, (RoutingRole)role);
        var endpoint = string.IsNullOrEmpty(value.DeviceInterfaceId) ? null : RoutingPolicyProbe.UnwrapEndpoint(value.DeviceInterfaceId);
        var known = value.HResult == 0 && ValidEndpoint(endpoint);
        return new(role, known ? endpoint : null, known, HResult: value.HResult);
    }
}
