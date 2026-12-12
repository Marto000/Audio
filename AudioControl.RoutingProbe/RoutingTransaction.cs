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

    public RoutingResult Run(RoutingRequest request, bool trial, CancellationToken token = default)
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
        if (CheckCandidate(inventory, target, applying, out var candidate, out var verifiedProduct) is { } rejection)
            return rejection;

        var before = ReadBoth(access, target);
        if (before is null)
            return new(RoutingStatus.IdentityChanged);
        string[]? effective = inventory.Complete ? candidate!.ActiveEndpoints.ToArray() : null;
        if (before.Any(role => !role.Known))
            return new(RoutingStatus.PolicyUnknown, before, effective);
        if (!applying)
            return new(RoutingStatus.Ready, before, effective, verifiedProduct && trial && access.CanWrite && inventory.Complete,
                !inventory.Complete ? RoutingReason.InventoryIncomplete :
                verifiedProduct ? RoutingReason.None : RoutingReason.ApplicationNotValidated);

        var expected = request.Expected!;
        if (expected != new RoutingPolicyPair(before[0].EndpointId, before[1].EndpointId))
            return new(RoutingStatus.ExternalChange, before, effective);
        if (request.EndpointId is { } endpoint && !IsActiveAtCapture(inventory, endpoint))
            return new(RoutingStatus.DeviceUnavailable, before, effective);

        var attempted = new Dictionary<ApplicationOutputRole, int>();
        var status = RoutingStatus.Confirmed;
        foreach (var original in before)
        {
            if (original.EndpointId == request.EndpointId)
                continue;

            token.ThrowIfCancellationRequested();
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);

            // Rebuild attribution even between setters. A second owner may have appeared.
            var fresh = capture();
            if (CheckCandidate(fresh, target, true, out _, out _) is { } changed)
                return attempted.Count == 0 ? changed : new(RoutingStatus.IdentityChanged);
            if (request.EndpointId is { } destination &&
                (!IsActiveAtCapture(fresh, destination) || !isActiveOutput(destination)))
            {
                status = RoutingStatus.DeviceUnavailable;
                break;
            }

            // Compare both roles after the slow inventory work, including any earlier setter.
            var current = ReadBoth(access, target);
            if (current is null)
                return new(RoutingStatus.IdentityChanged);
            if (current.Any(role => !role.Known) ||
                expected != new RoutingPolicyPair(current[0].EndpointId, current[1].EndpointId))
            {
                status = current.All(role => role.Known) ? RoutingStatus.ExternalChange : RoutingStatus.PolicyUnknown;
                break;
            }

            token.ThrowIfCancellationRequested();
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);
            var hr = access.Write(target.ProcessId, original.Role, request.EndpointId);
            attempted.Add(original.Role, hr);
            if (hr != 0)
            {
                status = RoutingStatus.Failed;
                break;
            }
            expected = original.Role == ApplicationOutputRole.Console
                ? expected with { Console = request.EndpointId } : expected with { Multimedia = request.EndpointId };
        }

        if (attempted.Count > 0)
        {
            var observed = capture();
            if (!IsSameProcess(target))
                return new(RoutingStatus.IdentityChanged);
            // A moved flow may have lost its original instance. Never grant another write on that basis.
            effective = CheckCandidate(observed, target, true, out var refreshed, out _) is null
                ? refreshed!.ActiveEndpoints.ToArray() : null;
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
            if (confirmationCount == 1)
                status = RoutingStatus.Partial;
            else if (status == RoutingStatus.Confirmed && confirmationCount != Roles.Length)
                status = after.All(role => role.Known) ? RoutingStatus.ExternalChange : RoutingStatus.PolicyUnknown;
        }
        else if (status == RoutingStatus.Confirmed && confirmationCount != Roles.Length)
            status = RoutingStatus.ExternalChange;

        return new(status, after, effective, status == RoutingStatus.Confirmed && effective is not null);
    }

    private static RoutingResult? CheckCandidate(RoutingInventory inventory, RoutingIdentity target, bool applying,
        out RoutingCandidate? candidate, out bool verifiedProduct)
    {
        verifiedProduct = false;
        candidate = inventory.Candidates.FirstOrDefault(item => item.Pid == target.ProcessId);
        if (candidate is null || candidate.Creation != target.Creation || candidate.ExecutableHash != target.ExecutableHash ||
            candidate.SessionKeys?.Count(key => key == target.Session) != 1)
            return new(RoutingStatus.IdentityChanged);
        if (applying && !inventory.Complete)
            return new(RoutingStatus.PolicyUnknown, Reason: RoutingReason.InventoryIncomplete);

        if (candidate.Eligibility != TargetEligibility.Eligible || candidate.Reason != CandidateReason.None ||
            candidate.ReportedPidOnly || candidate.Kind is not (ApplicationKind.Win32 or ApplicationKind.DesktopBrowser) ||
            candidate.Details is not { Unpackaged: true, Package: null, Aumid: null } ||
            candidate.Details.ImageHash != target.ExecutableHash ||
            inventory.Candidates.Count(item => item.Pid == target.ProcessId || item.ExecutableHash == target.ExecutableHash ||
                item.SessionKeys?.Contains(target.Session) == true) != 1)
            return new(RoutingStatus.Incompatible, Reason: RoutingReason.ProcessNotEligible);

        verifiedProduct = candidate.Kind == ApplicationKind.DesktopBrowser &&
            string.Equals(candidate.Details.Name, "chrome.exe", StringComparison.OrdinalIgnoreCase) &&
            string.Equals(candidate.ExecutableDescription, "Google Chrome", StringComparison.OrdinalIgnoreCase) &&
            !inventory.Candidates.Any(other => other.Pid != target.ProcessId &&
                string.Equals(other.Details?.Name, "chrome.exe", StringComparison.OrdinalIgnoreCase));
        return applying && !verifiedProduct
            ? new(RoutingStatus.Incompatible, Reason: RoutingReason.ApplicationNotValidated) : null;
    }

    internal static bool Valid(RoutingRequest request) =>
        request.Target is { ProcessId: > 0, Creation: > 0, ExecutableHash: { Length: 64 } hash,
            Session: { EndpointId: { Length: > 0 and <= 512 }, InstanceKey: { Length: > 9 and <= 4096 } key } } &&
        hash.All(Uri.IsHexDigit) && ValidEndpoint(request.Target.Session.EndpointId) && key.StartsWith("instance:", StringComparison.Ordinal) &&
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
        RoutingEndpoint.Resolve(id, inventory.Devices, inventory.Complete).State == RoutingEndpointState.Available;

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
