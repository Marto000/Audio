using AudioControl.Core;

namespace AudioControl.Audio;

internal sealed class SessionStartPolicy
{
    internal sealed record Setting(int Percent);
    private volatile Setting? current;
    internal Setting? Current => current;

    public void Configure(bool enabled, VolumePolicy policy) =>
        current = enabled && !policy.Locked ? new(policy.Limit(20)) : null;

    // Run on the session worker before the new row can be edited. Never retry a failed write.
    internal bool ApplyOnce(ref Setting? ticket, AudioSession session, ISessionVolume volume, Action<string, Exception> report)
    {
        var setting = ticket;
        ticket = null;
        if (setting is null || !ReferenceEquals(setting, current) || session.IsSystemSound ||
            session.ProcessExited || session.ProcessId is not > 0 || session.VolumePercent is null ||
            session.State is not (AudioStreamState.Active or AudioStreamState.Inactive) ||
            session.ControlTarget is not { } target)
            return false;

        var result = SessionVolumeOperation.Apply([target], setting.Percent,
            _ => ReferenceEquals(setting, current) ? volume : null, report)[0];
        return result.Succeeded;
    }
}
