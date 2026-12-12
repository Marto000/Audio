using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace AudioControl.Core;

public enum ApplicationOutputRole { Console, Multimedia }
public enum RoutingEndpointState { Default, Available, Disconnected, Disabled, NotFound, Unknown, NotPresent }

public readonly record struct RoutingEndpoint(RoutingEndpointState State, string? Name)
{
    public static RoutingEndpoint Resolve(string? id, IReadOnlyList<AudioDevice> outputs, bool complete)
    {
        if (id is null)
            return new(RoutingEndpointState.Default, null);

        AudioDevice? device = null;
        foreach (var item in outputs)
        {
            if (item.Direction != AudioDirection.Output || item.Id != id)
                continue;
            if (device is not null)
                return new(RoutingEndpointState.Unknown, null);
            device = item;
        }
        return new(device?.State switch
        {
            AudioDeviceState.Active => RoutingEndpointState.Available,
            AudioDeviceState.Disconnected => RoutingEndpointState.Disconnected,
            AudioDeviceState.Disabled => RoutingEndpointState.Disabled,
            AudioDeviceState.NotPresent => RoutingEndpointState.NotPresent,
            null when complete => RoutingEndpointState.NotFound,
            _ => RoutingEndpointState.Unknown
        }, device?.Name);
    }
}
public enum RoutingRequestKind { Inspect, Apply }
public enum RoutingReason { None, UnsupportedWindows, InterfaceUnavailable, ProcessNotEligible, ApplicationNotValidated, InventoryIncomplete }
public enum RoutingAccess { Disabled, ReadOnly, Experimental }

public static class RoutingEnrollment
{
    // The helper still enforces the physically validated Windows build, IID and product.
    public static bool NormalWritesApproved => true;
    public const string DisableVariable = "AUDIOCONTROL_DISABLE_ROUTING";

    public static RoutingAccess Resolve(bool disabled, bool requestedTrial, bool approved) =>
        disabled ? RoutingAccess.Disabled : requestedTrial || approved ? RoutingAccess.Experimental : RoutingAccess.ReadOnly;
}
public enum RoutingStatus
{
    Ready, Incompatible, IdentityChanged, DeviceUnavailable, Disabled, PolicyUnknown,
    ExternalChange, Confirmed, Partial, Failed, Timeout
}

public sealed record RoutingIdentity(uint ProcessId, long Creation, string ExecutableHash, AudioSessionKey Session)
{
    public static RoutingIdentity? FromSession(AudioSession session)
    {
        if (session.ProcessId is not > 0 || session.ProcessCreation is not > 0 ||
            session.ProcessExited || session.IsSystemSound || session.IsMultiProcess ||
            session.State is not (AudioStreamState.Active or AudioStreamState.Inactive) ||
            string.IsNullOrWhiteSpace(session.InstanceId) || string.IsNullOrWhiteSpace(session.Key.EndpointId) ||
            session.Key.InstanceKey != "instance:" + session.InstanceId ||
            session.Application?.Key is not { } key || ExecutableHashFor(key) is not { } hash)
            return null;

        return new(session.ProcessId.Value, session.ProcessCreation.Value, hash, session.Key);
    }

    public static string? ExecutableHashFor(string key) =>
        key.StartsWith("exe:", StringComparison.Ordinal) && !string.IsNullOrWhiteSpace(key[4..]) ?
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) : null;
}

// A null endpoint represents Default only inside a verified policy pair.
public sealed record RoutingPolicyPair(string? Console, string? Multimedia);
public sealed record RoutingRequest(RoutingRequestKind Kind, RoutingIdentity Target,
    [property: JsonRequired] string? EndpointId = null, RoutingPolicyPair? Expected = null);
public sealed record RoutingRoleResult(ApplicationOutputRole Role, string? EndpointId, bool Known,
    bool Confirmed = false, int? HResult = null);
public sealed record RoutingResult(RoutingStatus Status, RoutingRoleResult[]? Roles = null,
    string[]? EffectiveEndpoints = null, bool CanWrite = false, RoutingReason Reason = RoutingReason.None)
{
    [JsonIgnore]
    public RoutingPolicyPair? VerifiedPolicy => Roles is
        [{ Role: ApplicationOutputRole.Console, Known: true } first,
         { Role: ApplicationOutputRole.Multimedia, Known: true } second] ? new(first.EndpointId, second.EndpointId) : null;
}

public interface IApplicationRouting
{
    bool TrialEnabled { get; }
    Task<RoutingResult> ExecuteAsync(RoutingRequest request, CancellationToken token);
}
