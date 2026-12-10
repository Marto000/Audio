using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi.Interfaces;
using static AudioControl.Audio.AudioSessionInterop;
using static AudioControl.Audio.CoreAudioInterop;
using IAudioSessionControl2 = AudioControl.Audio.AudioSessionInterop.IAudioSessionControl2;
using IAudioSessionEvents = AudioControl.Audio.AudioSessionInterop.IAudioSessionEvents;

namespace AudioControl.Audio;

internal sealed class SessionWatch : IDisposable
{
    private readonly IAudioSessionControl2 control;
    private readonly string? instanceId;
    private readonly Action<string, Exception> report;
    private readonly ISimpleAudioVolume? volume;
    private readonly IAudioMeterInformation? meter;
    private readonly SessionEvents callback;
    private readonly IAudioProcessObservation? process;
    private readonly string? sessionId;
    private readonly uint? processId;
    private readonly bool system;
    private readonly bool multiProcess;
    private bool meterFailed;
    private bool allowRegistration = true;
    private int dirty = 1;
    private int disconnected;

    public SessionWatch(IAudioSessionControl2 control, string? instanceId, IAudioProcessResolver resolver,
        Action changed, Action<string, Exception> report)
    {
        this.control = control;
        this.instanceId = instanceId;
        this.report = report;
        volume = control as ISimpleAudioVolume;
        meter = control as IAudioMeterInformation;
        callback = new SessionEvents(() =>
        {
            if (Interlocked.Exchange(ref dirty, 1) == 0)
                changed();
        }, () =>
        {
            Volatile.Write(ref disconnected, 1);
            changed();
        });
        sessionId = ReadString(control.GetSessionIdentifier);
        var hr = control.GetProcessId(out var pid);
        processId = hr >= 0 ? pid : null;
        multiProcess = hr > 0;
        system = control.IsSystemSoundsSession() == 0;
        if (!system && !multiProcess && processId is > 0 &&
            control.GetState(out var state) >= 0 && state != AudioSessionState.AudioSessionStateExpired)
        {
            try { process = resolver.Observe(processId.Value, changed); }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or InvalidOperationException)
            {
                report("audio.sessions.process", error);
            }
        }
    }

    public bool EventsRegistered { get; private set; }
    public AudioSession? Value { get; private set; }

    public void RequestRefresh()
    {
        Interlocked.Exchange(ref dirty, 1);
        allowRegistration = true;
        meterFailed = false;
    }

    public AudioSession Read(AudioSessionKey key, string endpointName)
    {
        var exited = process?.HasExited == true;
        var ended = Volatile.Read(ref disconnected) != 0;
        if (Interlocked.Exchange(ref dirty, 0) == 0 && Value is { } prior && !ended && !exited)
            return Value = prior.EndpointName == endpointName ? prior : prior with { EndpointName = endpointName };

        if (!EventsRegistered && allowRegistration && !ended && !exited)
        {
            allowRegistration = false;
            try
            {
                Check(control.RegisterAudioSessionNotification(callback));
                EventsRegistered = true;
            }
            catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
            {
                report("audio.sessions.events.subscribe", error);
            }
        }

        var state = AudioStreamState.Expired;
        if (!ended && !exited)
        {
            Check(control.GetState(out var value));
            state = value switch
            {
                AudioSessionState.AudioSessionStateInactive => AudioStreamState.Inactive,
                AudioSessionState.AudioSessionStateActive => AudioStreamState.Active,
                AudioSessionState.AudioSessionStateExpired => AudioStreamState.Expired,
                _ => AudioStreamState.Unknown
            };
        }

        int? percent = Value?.VolumePercent;
        bool? muted = Value?.IsMuted;
        if (volume is not null && state != AudioStreamState.Expired)
        {
            percent = volume.GetMasterVolume(out var scalar) >= 0 ? AudioDeviceMonitor.ToPercent(scalar) : null;
            muted = volume.GetMute(out var isMuted) >= 0 ? isMuted : null;
        }

        var name = state == AudioStreamState.Expired ? Value?.DisplayName : ReadString(control.GetDisplayName);
        if (!string.IsNullOrWhiteSpace(name) && (name.StartsWith('@') || name.Contains('\\') || name.Contains('/')))
            name = null;

        return Value = new(key, endpointName, sessionId, instanceId, processId, name, process?.Identity,
            system, multiProcess, exited, state, percent, muted);
    }

    public int? ReadPeak()
    {
        if (meter is null || meterFailed || Value is not { State: not AudioStreamState.Expired } || process?.HasExited == true)
            return null;

        try
        {
            Check(meter.GetPeakValue(out var peak));
            return AudioDeviceMonitor.ToPercent(peak);
        }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
        {
            meterFailed = true;
            report("audio.sessions.peak", error);
            return null;
        }
    }

    public void Dispose()
    {
        try
        {
            if (EventsRegistered)
                Check(control.UnregisterAudioSessionNotification(callback));
        }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
        {
            report("audio.sessions.events.unsubscribe", error);
        }
        finally
        {
            try { process?.Dispose(); }
            finally { Release(control); }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class SessionEvents(Action changed, Action disconnected) : IAudioSessionEvents
    {
        public int OnDisplayNameChanged(nint name, nint context) { changed(); return 0; }
        public int OnIconPathChanged(nint path, nint context) { changed(); return 0; }
        public int OnSimpleVolumeChanged(float volume, bool muted, nint context) { changed(); return 0; }
        public int OnChannelVolumeChanged(uint count, nint volumes, uint channel, nint context) { changed(); return 0; }
        public int OnGroupingParamChanged(nint group, nint context) { changed(); return 0; }
        public int OnStateChanged(AudioSessionState state)
        {
            if (state == AudioSessionState.AudioSessionStateExpired)
                disconnected();
            else
                changed();
            return 0;
        }
        public int OnSessionDisconnected(AudioSessionDisconnectReason reason) { disconnected(); return 0; }
    }
}
