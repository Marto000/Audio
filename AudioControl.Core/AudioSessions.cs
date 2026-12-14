namespace AudioControl.Core;

public enum AudioStreamState { Inactive, Active, Expired, Unknown }
public enum AudioSessionFilter { All, Active, Inactive, Expired }

public sealed record AudioSessionEndpoint(string Id, string Name);
public sealed record AudioApplicationIdentity(string Key, string? Name, ReadOnlyMemory<byte> Icon);

public interface IAudioProcessObservation : IDisposable
{
    AudioApplicationIdentity Identity { get; }
    bool HasExited { get; }
    long? CreationTime => null;
}

public interface IAudioProcessResolver
{
    IAudioProcessObservation? Observe(uint processId, Action exited);
}

public readonly record struct AudioSessionKey(string EndpointId, string InstanceKey);

public sealed record AudioSession(
    AudioSessionKey Key,
    string EndpointName,
    string? SessionId,
    string? InstanceId,
    uint? ProcessId,
    string? DisplayName,
    AudioApplicationIdentity? Application,
    bool IsSystemSound,
    bool IsMultiProcess,
    bool ProcessExited,
    AudioStreamState State,
    int? VolumePercent,
    bool? IsMuted)
{
    public AudioSessionTarget? ControlTarget { get; init; }
    public long? ProcessCreation { get; init; }
}

public sealed record AudioSessionInventory(IReadOnlyList<AudioSession> Sessions, bool HasErrors = false)
{
    public long Revision { get; init; }
}
public sealed record AudioMixerSnapshot(AudioSessionInventory Inventory, IReadOnlyDictionary<AudioSessionKey, int> Peaks);

public interface ISessionStartPolicy
{
    void ConfigureNewSessions(bool enabled, VolumePolicy policy);
}

public interface IAudioSessionMonitor
{
    IAsyncEnumerable<AudioMixerSnapshot> WatchAsync(CancellationToken token);
    void SetEndpoints(IReadOnlyList<AudioSessionEndpoint> endpoints);
    void SetMeteringEnabled(bool enabled);
    void Refresh();
}
