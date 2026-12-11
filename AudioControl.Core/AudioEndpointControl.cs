namespace AudioControl.Core;

public enum AudioWriteStatus { Applied, Unchanged, InvalidValue, Unavailable, Unsupported, AccessDenied, Failed }

public readonly record struct AudioWriteResult<T>(AudioWriteStatus Status, T? Value = null) where T : struct;

public interface IAudioEndpointControl
{
    Task<AudioWriteResult<int>> SetVolumeAsync(string id, int percent, CancellationToken cancellationToken);
    Task<AudioWriteResult<bool>> SetMuteAsync(string id, bool muted, CancellationToken cancellationToken) =>
        Task.FromResult(new AudioWriteResult<bool>(AudioWriteStatus.Unsupported));
    Task<AudioWriteResult<bool>> ToggleMuteAsync(string id, CancellationToken cancellationToken);
}
