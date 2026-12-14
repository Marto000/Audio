using System.Runtime.InteropServices;
using AudioControl.Core;
using NAudio.CoreAudioApi.Interfaces;
using static AudioControl.Audio.AudioSessionInterop;
using static AudioControl.Audio.CoreAudioInterop;
using IAudioSessionControl2 = AudioControl.Audio.AudioSessionInterop.IAudioSessionControl2;
using IAudioSessionEvents = AudioControl.Audio.AudioSessionInterop.IAudioSessionEvents;

namespace AudioControl.Audio;

internal sealed class SessionWatch : IDisposable, ISessionVolume
{
    private readonly IAudioSessionControl2 control;
    private readonly Guid observation = Guid.NewGuid();
    private readonly Guid writeContext = Guid.NewGuid();
    private readonly Func<bool> endpointActive;
    private readonly Action markDirty;
    private readonly Action<IAudioSessionControl2> releaseControl;
    private readonly string? instanceId;
    private readonly Action<string, Exception> report;
    private readonly ISimpleAudioVolume? volume;
    private readonly IAudioMeterInformation? meter;
    private readonly SessionEvents callback;
    private readonly IAudioProcessObservation? process;
    private readonly string? sessionId;
    private readonly uint? processId;
    private readonly bool system;
    private readonly bool applicationSession;
    private readonly bool multiProcess;
    private bool meterFailed;
    private bool allowRegistration = true;
    private int dirty = 1;
    private int disconnected;

    public SessionWatch(IAudioSessionControl2 control, string? instanceId, IAudioProcessResolver resolver,
        Func<bool> endpointActive, Action changed, Action<string, Exception> report,
        Action<IAudioSessionControl2>? releaseControl = null)
    {
        this.control = control;
        this.instanceId = instanceId;
        this.report = report;
        this.endpointActive = endpointActive;
        this.releaseControl = releaseControl ?? Release;
        volume = control as ISimpleAudioVolume;
        meter = control as IAudioMeterInformation;
        markDirty = () =>
        {
            if (Interlocked.Exchange(ref dirty, 1) == 0)
                changed();
        };
        callback = new SessionEvents(markDirty, writeContext, () =>
        {
            Volatile.Write(ref disconnected, 1);
            changed();
        });
        sessionId = ReadString(control.GetSessionIdentifier);
        var hr = control.GetProcessId(out var pid);
        processId = hr >= 0 ? pid : null;
        multiProcess = hr > 0;
        var kind = control.IsSystemSoundsSession();
        system = kind == 0;
        applicationSession = kind == 1; // S_FALSE. Never auto-adjust a failed classification.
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

    // Only OnSessionCreated supplies this ticket. Enumeration, retries and reconnects never do.
    internal SessionStartPolicy.Setting? InitialSetting;
    internal bool ApplyStartLevel(SessionStartPolicy starts, AudioSession session)
    {
        if (!applicationSession || InitialSetting is null)
            return false;
        return starts.ApplyOnce(ref InitialSetting, session, this, report);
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
            system, multiProcess, exited, state, percent, muted)
        {
            ProcessCreation = process?.CreationTime,
            ControlTarget = volume is not null && state is AudioStreamState.Active or AudioStreamState.Inactive
                ? new(key, observation) : null
        };
    }

    public void Reconcile() => markDirty();

    public bool IsAvailable()
    {
        if (volume is null || Volatile.Read(ref disconnected) != 0 || process?.HasExited == true)
            return false;

        Check(control.GetState(out var state));
        return state is AudioSessionState.AudioSessionStateActive or AudioSessionState.AudioSessionStateInactive;
    }

    public float ReadVolume()
    {
        Check(volume!.GetMasterVolume(out var scalar));
        if (!float.IsFinite(scalar))
            throw new COMException("Invalid audio session volume.");
        return scalar;
    }

    public bool ReadMute()
    {
        Check(volume!.GetMute(out var muted));
        return muted;
    }

    public void SetVolume(float value)
    {
        try
        {
            EnsureWritable();
            Check(volume!.SetMasterVolume(value, in writeContext));
        }
        finally { markDirty(); }
    }

    public void SetMute(bool value)
    {
        try
        {
            EnsureWritable();
            Check(volume!.SetMute(value, in writeContext));
        }
        finally { markDirty(); }
    }

    private void EnsureWritable()
    {
        if (!endpointActive() || !IsAvailable())
            throw new COMException("Audio session is no longer available.");
    }

    // Do not collapse a quiet positive meter sample into digital silence.
    internal static int? PeakPercent(float value)
    {
        var percent = AudioDeviceMonitor.ToPercent(value);
        return percent is 0 && value > 0 ? 1 : percent;
    }

    public int? ReadPeak()
    {
        if (meter is null || meterFailed || Value is not { State: not AudioStreamState.Expired } || process?.HasExited == true)
            return null;

        try
        {
            Check(meter.GetPeakValue(out var peak));
            return PeakPercent(peak);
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
            finally { releaseControl(control); }
        }
    }

    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class SessionEvents(Action changed, Guid writeContext, Action disconnected) : IAudioSessionEvents
    {
        public int OnDisplayNameChanged(nint name, nint context) { changed(); return 0; }
        public int OnIconPathChanged(nint path, nint context) { changed(); return 0; }
        public int OnSimpleVolumeChanged(float volume, bool muted, nint context)
        {
            if (!IsOwnVolumeNotification(context, writeContext))
                changed();
            return 0;
        }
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
