namespace AudioControl.Core;

public readonly record struct AudioSessionGroupKey(string? ApplicationKey, AudioSessionKey? IsolatedSession,
    bool IsSystemSound);

public sealed record AudioSessionGroup(AudioSessionGroupKey Key, IReadOnlyList<AudioSession> Sessions)
{
    public (int? Value, bool IsMixed) Volume => Summarize(session => session.VolumePercent);
    public (bool? Value, bool IsMixed) Mute => Summarize(session => session.IsMuted);
    public (AudioStreamState? Value, bool IsMixed) State => Summarize<AudioStreamState>(session => session.State);
    public int? Peak(IReadOnlyDictionary<AudioSessionKey, int> peaks)
    {
        int? max = null;
        for (var i = 0; i < Sessions.Count; i++)
        {
            if (peaks.TryGetValue(Sessions[i].Key, out var value))
                max = max.HasValue ? Math.Max(value, max.Value) : value;
        }

        return max;
    }

    private (T? Value, bool IsMixed) Summarize<T>(Func<AudioSession, T?> select) where T : struct
    {
        var values = Sessions.Select(select).Distinct().ToArray();
        if (values.Count(value => value.HasValue) > 1)
            return (null, true);

        return (values.Length == 1 ? values[0] : null, false);
    }
}

public static class AudioSessionGrouping
{
    public static IReadOnlyList<AudioSessionGroup> Build(IEnumerable<AudioSession> sessions) =>
        sessions.GroupBy(KeyFor)
            .Select(group => new AudioSessionGroup(group.Key, group.ToArray()))
            .ToArray();

    public static bool Matches(AudioSession session, string? endpointId, AudioSessionFilter filter) =>
        (endpointId is null || session.Key.EndpointId == endpointId) && filter switch
        {
            AudioSessionFilter.Active => session.State == AudioStreamState.Active && !session.ProcessExited,
            AudioSessionFilter.Inactive => session.State == AudioStreamState.Inactive && !session.ProcessExited,
            AudioSessionFilter.Expired => session.State == AudioStreamState.Expired || session.ProcessExited,
            _ => true
        };

    private static AudioSessionGroupKey KeyFor(AudioSession session)
    {
        if (session.IsSystemSound)
            return new(null, null, true);

        if (!session.IsMultiProcess && session.Application is { Key.Length: > 0 } app)
            return new(app.Key, null, false);

        return new(null, session.Key, false);
    }
}
