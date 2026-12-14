using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi;
using static AudioControl.Audio.CoreAudioInterop;

namespace AudioControl.Audio;

public sealed class AudioEndpointController : IAudioEndpointControl
{
    private readonly Func<string, IAudioEndpointSession> open;
    private readonly Action refresh;
    private readonly Action refreshLevel;
    private readonly Guid eventContext;
    private readonly Action<string, Exception> report;
    private readonly object writeGate = new();

    public AudioEndpointController(AudioDeviceMonitor monitor, Action<string, Exception> report)
        : this(NativeEndpointSession.Open, monitor.Refresh, monitor.WriteContext, report) => refreshLevel = monitor.RefreshAfterLevelChange;

    internal AudioEndpointController(Func<string, IAudioEndpointSession> open, Action refresh,
        Guid eventContext, Action<string, Exception> report)
    {
        this.open = open;
        this.refresh = refresh;
        refreshLevel = refresh;
        this.eventContext = eventContext;
        this.report = report;
    }

    public Task<AudioWriteResult<int>> SetVolumeAsync(string id, int percent, CancellationToken cancellationToken)
    {
        if (percent is < 0 or > 100)
            return Task.FromResult(new AudioWriteResult<int>(AudioWriteStatus.InvalidValue));

        return ApplyAsync<int>(id, _ => percent, "audio.volume.write", session => session.ReadVolume(),
            (session, value, context) => session.WriteVolume(value, context), cancellationToken, refreshLevel);
    }

    public Task<AudioWriteResult<bool>> SetMuteAsync(string id, bool muted, CancellationToken cancellationToken) =>
        ApplyAsync<bool>(id, _ => muted, "audio.mute.write", session => session.ReadMute(),
            (session, value, context) => session.WriteMute(value, context), cancellationToken);

    public Task<AudioWriteResult<bool>> ToggleMuteAsync(string id, CancellationToken cancellationToken) =>
        ApplyAsync<bool>(id, current => !current, "audio.mute.write", session => session.ReadMute(),
            (session, value, context) => session.WriteMute(value, context), cancellationToken);

    private Task<AudioWriteResult<T>> ApplyAsync<T>(string id, Func<T, T> selectValue, string operation,
        Func<IAudioEndpointSession, T?> read, Action<IAudioEndpointSession, T, Guid> write,
        CancellationToken token, Action? reconcile = null) where T : struct
    {
        if (string.IsNullOrWhiteSpace(id))
            return Task.FromResult(new AudioWriteResult<T>(AudioWriteStatus.Unavailable));

        return Task.Run(() =>
        {
            lock (writeGate)
            {
                token.ThrowIfCancellationRequested();
                try
                {
                    using var session = open(id);
                    if (session.IsActive())
                    {
                        var current = read(session);
                        if (!current.HasValue)
                            return new AudioWriteResult<T>(AudioWriteStatus.Unsupported);
                        var requested = selectValue(current.Value);
                        if (EqualityComparer<T>.Default.Equals(current.Value, requested))
                            return new AudioWriteResult<T>(AudioWriteStatus.Unchanged, current);

                        if (session.IsActive())
                        {
                            token.ThrowIfCancellationRequested();
                            write(session, requested, eventContext);
                            try
                            {
                                return new AudioWriteResult<T>(AudioWriteStatus.Applied, read(session));
                            }
                            catch (Exception error) when (IsEndpointFailure(error))
                            {
                                report(operation + ".readback", error);
                                return new AudioWriteResult<T>(AudioWriteStatus.Applied);
                            }
                            finally { (reconcile ?? refresh)(); }
                        }
                    }

                    refresh();
                    return new AudioWriteResult<T>(AudioWriteStatus.Unavailable);
                }
                catch (Exception error) when (IsEndpointFailure(error))
                {
                    report(operation, error);
                    refresh();
                    return new AudioWriteResult<T>(StatusFrom(error));
                }
            }
        }, token);
    }

    private static bool IsEndpointFailure(Exception error) =>
        AudioDeviceMonitor.IsReadFailure(error) || error is ArgumentException or NotImplementedException;

    private static AudioWriteStatus StatusFrom(Exception error)
    {
        if (error is UnauthorizedAccessException)
            return AudioWriteStatus.AccessDenied;
        if (error is NotSupportedException or NotImplementedException or InvalidCastException)
            return AudioWriteStatus.Unsupported;

        return error.HResult switch
        {
            unchecked((int)0x80070005) => AudioWriteStatus.AccessDenied,
            unchecked((int)0x80070490) or unchecked((int)0x8007048F) or unchecked((int)0x88890004)
                => AudioWriteStatus.Unavailable,
            unchecked((int)0x80004002) or unchecked((int)0x80004001) or unchecked((int)0x80070032)
                => AudioWriteStatus.Unsupported,
            _ => AudioWriteStatus.Failed
        };
    }

    private sealed class NativeEndpointSession(IMMDevice device) : IAudioEndpointSession
    {
        private IAudioEndpointVolume? volume;

        internal static IAudioEndpointSession Open(string id)
        {
            var enumerator = CreateEnumerator();
            try
            {
                Check(enumerator.GetDevice(id, out var device));
                return new NativeEndpointSession(device);
            }
            finally { Release(enumerator); }
        }

        private IAudioEndpointVolume Volume => volume ??= ActivateVolume(device);

        public bool IsActive()
        {
            Check(device.GetState(out var state));
            return state == DeviceState.Active;
        }

        public int? ReadVolume()
        {
            Check(Volume.GetMasterVolumeLevelScalar(out var scalar));
            return AudioDeviceMonitor.ToPercent(scalar);
        }

        public bool? ReadMute()
        {
            Check(Volume.GetMute(out var muted));
            return muted;
        }

        public void WriteVolume(int percent, Guid context) => Check(Volume.SetMasterVolumeLevelScalar(percent / 100f, in context));
        public void WriteMute(bool muted, Guid context) => Check(Volume.SetMute(muted, in context));

        public void Dispose()
        {
            try
            {
                if (volume is not null)
                    Release(volume);
            }
            finally { Release(device); }
        }
    }
}

internal interface IAudioEndpointSession : IDisposable
{
    bool IsActive();
    int? ReadVolume();
    bool? ReadMute();
    void WriteVolume(int percent, Guid context);
    void WriteMute(bool muted, Guid context);
}
