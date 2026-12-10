namespace AudioControl.Core;

public enum AudioDirection { Output, Input }
public enum AudioDeviceState { Active, Disabled, Disconnected, NotPresent, Unknown }

[Flags]
public enum AudioDeviceRoles { None = 0, Console = 1, Multimedia = 2, Communications = 4 }

[Flags]
public enum AudioReadIssues { None = 0, Unavailable = 1, PartialData = 2, Polling = 4 }

public sealed record AudioDevice(
    string Id,
    string? Name,
    AudioDirection Direction,
    AudioDeviceState State,
    AudioDeviceRoles DefaultRoles,
    int? VolumePercent,
    bool? IsMuted);

public sealed record AudioDeviceSnapshot(IReadOnlyList<AudioDevice> Devices, AudioReadIssues Issues = AudioReadIssues.None);

public interface IAudioDeviceMonitor
{
    // One observer at a time. Disposing the enumeration releases the subscriptions.
    IAsyncEnumerable<AudioDeviceSnapshot> WatchAsync(CancellationToken cancellationToken);
    void Refresh();
}
