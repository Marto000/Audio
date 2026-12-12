namespace AudioControl.Core;

public sealed record AudioProfile(Guid Id, string Name, ProfileEndpoint[] Endpoints, string? Shortcut = null,
    int Version = 1)
{
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull)]
    public MicrophoneProcessingSettings? Microphone { get; init; }
}

public sealed record ProfileEndpoint(string Id, AudioDirection Direction, int? VolumePercent, bool? IsMuted,
    AudioDeviceRoles Roles);

public readonly record struct ProfileResult(int Applied, int Unavailable, int Failed);

public sealed class AudioProfileService(IAudioEndpointControl endpoints, IDefaultAudioDeviceControl defaults,
    Action<string, Exception> report, Func<VolumePolicy>? volumePolicy = null)
{
    private const AudioDeviceRoles AllRoles =
        AudioDeviceRoles.Console | AudioDeviceRoles.Multimedia | AudioDeviceRoles.Communications;

    public static bool IsCompatible(AudioProfile profile)
    {
        if (profile.Version != 1 || profile.Id == Guid.Empty || string.IsNullOrWhiteSpace(profile.Name) ||
            profile.Name.Length > 64 ||
            profile.Endpoints is not { Length: > 0 })
            return false;

        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var roles = new AudioDeviceRoles[2];
        foreach (var endpoint in profile.Endpoints)
        {
            if (endpoint is null || string.IsNullOrWhiteSpace(endpoint.Id) || !ids.Add(endpoint.Id) ||
                !Enum.IsDefined(endpoint.Direction) || endpoint.VolumePercent is < 0 or > 100 ||
                (endpoint.Roles & ~AllRoles) != 0 ||
                (endpoint.VolumePercent is null && endpoint.IsMuted is null && endpoint.Roles == AudioDeviceRoles.None))
                return false;

            var direction = (int)endpoint.Direction;
            if ((roles[direction] & endpoint.Roles) != 0)
                return false;
            roles[direction] |= endpoint.Roles;
        }

        return true;
    }

    public async Task<ProfileResult> ApplyAsync(AudioProfile profile, AudioDeviceSnapshot snapshot, CancellationToken token)
    {
        if (!IsCompatible(profile))
            throw new ArgumentException("Incompatible audio profile.", nameof(profile));

        var applied = 0;
        var unavailable = 0;
        var failed = 0;
        var available = snapshot.Devices.Where(device => device.State == AudioDeviceState.Active)
            .ToLookup(device => device.Id, StringComparer.OrdinalIgnoreCase);
        foreach (var endpoint in profile.Endpoints)
        {
            token.ThrowIfCancellationRequested();
            // Never unmute or reroute if a required level cannot be established.
            if (!available[endpoint.Id].Any(device => device.Direction == endpoint.Direction) ||
                (endpoint.VolumePercent.HasValue && volumePolicy?.Invoke().Locked == true))
            {
                unavailable++;
                continue;
            }

            var succeeded = true;
            if (endpoint.IsMuted == true)
                succeeded &= await WriteAsync(async () => IsSuccess(
                    (await endpoints.SetMuteAsync(endpoint.Id, true, token)), true), token);
            // A requested mute must be confirmed before changing the level or routing.
            if (succeeded && endpoint.VolumePercent is int requested)
            {
                var policy = volumePolicy?.Invoke() ?? VolumePolicy.Unrestricted();
                var volume = policy.Limit(requested);
                succeeded = !policy.Locked && await WriteAsync(async () => IsSuccess(
                    (await endpoints.SetVolumeAsync(endpoint.Id, volume, token)), volume), token);
            }
            if (endpoint.IsMuted == false && succeeded)
                succeeded &= await WriteAsync(async () => IsSuccess(
                    (await endpoints.SetMuteAsync(endpoint.Id, false, token)), false), token);

            if (succeeded && endpoint.Roles != AudioDeviceRoles.None)
            {
                succeeded &= await WriteAsync(async () =>
                {
                    var result = await defaults.SetDefaultAsync(endpoint.Id, endpoint.Direction, endpoint.Roles, token);
                    var verified = result.Roles.Where(role => role.Succeeded &&
                        StringComparer.OrdinalIgnoreCase.Equals(role.EffectiveId, endpoint.Id))
                        .Aggregate(AudioDeviceRoles.None, (roles, role) => roles | role.Role);
                    return (verified & endpoint.Roles) == endpoint.Roles;
                }, token);
            }

            if (succeeded)
                applied++;
            else
                failed++;
        }

        return new(applied, unavailable, failed);
    }

    private async Task<bool> WriteAsync(Func<Task<bool>> write, CancellationToken token)
    {
        try { return await write(); }
        catch (Exception error) when (!token.IsCancellationRequested)
        {
            report("profile.apply", error);
            return false;
        }
    }

    private static bool IsSuccess<T>(AudioWriteResult<T> result, T expected) where T : struct =>
        result.Status is AudioWriteStatus.Applied or AudioWriteStatus.Unchanged &&
        result.Value is T value && EqualityComparer<T>.Default.Equals(value, expected);
}
