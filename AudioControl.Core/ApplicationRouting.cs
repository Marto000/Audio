using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Serialization;

namespace AudioControl.Core;

public enum ApplicationOutputRole { Console, Multimedia }
public enum RoutingRequestKind { Inspect, Apply }
public enum RoutingReason { None, UnsupportedWindows, InterfaceUnavailable, ProcessNotEligible }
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
            session.State is AudioStreamState.Expired or AudioStreamState.Unknown ||
            string.IsNullOrEmpty(session.InstanceId) ||
            session.Application?.Key is not { } key || ExecutableHashFor(key) is not { } hash)
            return null;

        return new(session.ProcessId.Value, session.ProcessCreation.Value, hash, session.Key);
    }

    public static string? ExecutableHashFor(string key) =>
        key.StartsWith("exe:", StringComparison.Ordinal) ?
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key))) : null;
}

// A null endpoint represents Default only inside a verified policy pair.
public sealed record RoutingPolicyPair(string? Console, string? Multimedia);
public sealed record RoutingRequest(RoutingRequestKind Kind, RoutingIdentity Target,
    string? EndpointId = null, RoutingPolicyPair? Expected = null);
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
