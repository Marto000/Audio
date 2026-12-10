using AudioControl.Core;

namespace AudioControl.Audio;

internal interface ISessionVolume
{
    bool IsAvailable();
    float ReadVolume();
    bool ReadMute();
    void SetVolume(float value);
    void SetMute(bool value);
}

// Called only by the monitor's MTA worker, including for overlapping requests.
internal static class SessionVolumeOperation
{
    public static IReadOnlyList<AudioSessionWriteResult> Apply(IReadOnlyList<AudioSessionTarget> targets, int? percent,
        Func<AudioSessionTarget, ISessionVolume?> resolve, Action<string, Exception> report)
    {
        float? volume = percent is int value ? Math.Clamp(value, 0, 100) / 100f : null;
        var entries = targets.Select(target => Prepare(target, volume is null, resolve, report)).ToArray();
        var mute = entries.Any(entry => entry.Mute == false);
        foreach (var entry in entries)
            Write(entry, volume, mute, report);

        return entries.Select(entry => Verify(entry, volume, mute, report)).ToArray();
    }

    private static Entry Prepare(AudioSessionTarget target, bool togglingMute, Func<AudioSessionTarget, ISessionVolume?> resolve,
        Action<string, Exception> report)
    {
        var entry = new Entry(target);
        try
        {
            entry.Session = resolve(target);
            if (entry.Session?.IsAvailable() == true)
            {
                entry.Status = AudioSessionWriteStatus.Unchanged;
                if (togglingMute)
                    entry.Mute = entry.Session.ReadMute();
            }
        }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
        {
            report("audio.sessions.control.resolve", error);
            entry.Status = AudioSessionWriteStatus.Failed;
        }
        return entry;
    }

    private static void Write(Entry entry, float? volume, bool mute, Action<string, Exception> report)
    {
        if (entry is { Session: { } session, Status: AudioSessionWriteStatus.Unchanged })
        {
            try
            {
                if (!session.IsAvailable())
                    entry.Status = AudioSessionWriteStatus.Unavailable;
                else
                {
                    if (volume is float scalar)
                        entry.Volume = session.ReadVolume();
                    else
                        entry.Mute = session.ReadMute();

                    if (!Matches(entry, volume, mute))
                    {
                        if (volume is float desired)
                            session.SetVolume(desired);
                        else
                            session.SetMute(mute);
                        entry.Status = AudioSessionWriteStatus.Applied;
                    }
                }
            }
            catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
            {
                report("audio.sessions.control.write", error);
                entry.Status = AudioSessionWriteStatus.Failed;
            }
        }
    }

    private static AudioSessionWriteResult Verify(Entry entry, float? volume, bool mute, Action<string, Exception> report)
    {
        if (entry.Session is not null)
        {
            Read(entry, report);
            if (entry.Status is AudioSessionWriteStatus.Applied or AudioSessionWriteStatus.Unchanged &&
                !Matches(entry, volume, mute))
                entry.Status = AudioSessionWriteStatus.Unconfirmed;
        }

        return new(entry.Target, entry.Status,
            entry.Volume is float effective ? AudioDeviceMonitor.ToPercent(effective) : null, entry.Mute);
    }

    private static bool Matches(Entry entry, float? volume, bool mute) =>
        volume is float scalar ? Math.Abs((entry.Volume ?? float.NaN) - scalar) < 0.00001f : entry.Mute == mute;

    private static void Read(Entry entry, Action<string, Exception> report)
    {
        entry.Volume = null;
        entry.Mute = null;
        try
        {
            if (!entry.Session!.IsAvailable())
            {
                entry.Status = AudioSessionWriteStatus.Unavailable;
                return;
            }
        }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error))
        {
            report("audio.sessions.control.verify", error);
            if (entry.Status is AudioSessionWriteStatus.Applied or AudioSessionWriteStatus.Unchanged)
                entry.Status = AudioSessionWriteStatus.Unconfirmed;
            return;
        }

        try { entry.Volume = entry.Session.ReadVolume(); }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error)) { report("audio.sessions.control.volume", error); }
        try { entry.Mute = entry.Session!.ReadMute(); }
        catch (Exception error) when (AudioDeviceMonitor.IsReadFailure(error)) { report("audio.sessions.control.mute", error); }
    }

    private sealed class Entry(AudioSessionTarget target)
    {
        public AudioSessionTarget Target { get; } = target;
        public ISessionVolume? Session { get; set; }
        public AudioSessionWriteStatus Status { get; set; } = AudioSessionWriteStatus.Unavailable;
        public float? Volume { get; set; }
        public bool? Mute { get; set; }
    }
}
