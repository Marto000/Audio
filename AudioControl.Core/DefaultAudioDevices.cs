namespace AudioControl.Core;

public enum DefaultRoleStatus { Applied, AlreadyDefault, Unavailable, Unsupported, AccessDenied, Failed, Unverified }
public enum DefaultDeviceSupport { Available, Unsupported, AccessDenied, Failed }

public sealed record DefaultRoleResult(AudioDeviceRoles Role, DefaultRoleStatus Status,
    string? EffectiveId = null, bool Verified = false)
{
    public bool Succeeded => Verified && Status is DefaultRoleStatus.Applied or DefaultRoleStatus.AlreadyDefault;
}

public sealed record DefaultDeviceChangeResult(IReadOnlyList<DefaultRoleResult> Roles, DefaultDeviceSupport Support);

public interface IDefaultAudioDeviceControl
{
    Task<DefaultDeviceSupport> ProbeAsync(CancellationToken token);
    Task<DefaultDeviceChangeResult> SetDefaultAsync(string id, AudioDirection direction, AudioDeviceRoles roles,
        CancellationToken token);
}
