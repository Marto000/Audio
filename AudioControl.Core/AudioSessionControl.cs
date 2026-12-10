namespace AudioControl.Core;

// Each observation has its own identity, even when Windows reuses a key.
public readonly record struct AudioSessionTarget(AudioSessionKey Key, Guid Observation);

public enum AudioSessionWriteStatus { Applied, Unchanged, Unavailable, Failed, Unconfirmed }

public sealed record AudioSessionWriteResult(AudioSessionTarget Target, AudioSessionWriteStatus Status,
    int? VolumePercent, bool? IsMuted)
{
    public bool Succeeded => Status is AudioSessionWriteStatus.Applied or AudioSessionWriteStatus.Unchanged;
}

public sealed record AudioSessionOperation(IReadOnlyList<AudioSessionWriteResult> Results, AudioSessionInventory Inventory);

/// <summary>Controls a single observed session or a fixed set of sessions across outputs.</summary>
public interface IAudioSessionControl
{
    Task<AudioSessionOperation> SetVolumeAsync(IReadOnlyList<AudioSessionTarget> targets, int percent);
    /// <summary>Mutes the readable targets if any is unmuted, or unmutes them if all are muted.</summary>
    Task<AudioSessionOperation> ToggleMuteAsync(IReadOnlyList<AudioSessionTarget> targets);
}
