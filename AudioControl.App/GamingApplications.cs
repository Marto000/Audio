using System.Collections.ObjectModel;
using AudioControl.Core;

namespace AudioControl.App;

// Keep an independent projection. The mixer's search, device and state filters never restrict Gaming targets.
internal sealed class GamingApplications(MixerViewModel mixer, Func<string, string> translate)
{
    private IReadOnlyList<AudioSessionGroup> groups = [];
    private readonly Dictionary<AudioSessionGroupKey, GamingRow> rows = [];
    public ObservableCollection<GamingRow> Items { get; } = [];

    public void Rebuild(AudioSessionInventory? inventory)
    {
        groups = AudioSessionGrouping.Build((inventory?.Sessions ?? []).Where(s =>
            !s.IsSystemSound && !s.ProcessExited && s.State != AudioStreamState.Expired));
        var active = new HashSet<AudioSessionGroupKey>();
        foreach (var group in groups)
        {
            active.Add(group.Key);
            if (rows.TryGetValue(group.Key, out var row))
                row.Update(group);
        }
        foreach (var row in Items)
            if (!active.Contains(row.Key))
                row.Update(null);
    }

    public void Sample(IReadOnlyDictionary<AudioSessionKey, int> peaks, long now)
    {
        for (var i = 0; i < groups.Count; i++)
        {
            var group = groups[i];
            if (group.Peak(peaks) is not > 0) continue;
            if (!rows.TryGetValue(group.Key, out var row))
            {
                row = new GamingRow(mixer, translate, group.Key);
                row.Update(group);
                rows.Add(group.Key, row);
                Items.Add(row);
            }
            row.LastSignal = now;
        }
    }

    public void Expire(long now)
    {
        for (var i = Items.Count - 1; i >= 0; i--)
        {
            var row = Items[i];
            if (now - row.LastSignal < 10_000 || row.DragTargets is not null) continue;
            rows.Remove(row.Key);
            Items.RemoveAt(i);
        }
    }

    public void Clear()
    {
        groups = [];
        rows.Clear();
        Items.Clear();
    }
}

internal sealed class GamingRow(MixerViewModel mixer, Func<string, string> translate, AudioSessionGroupKey key)
    : MixerControlRow(mixer, translate)
{
    internal AudioSessionGroupKey Key => key;
    internal long LastSignal { get; set; }
    public string Name { get; private set; } = "";
    public string OriginalName { get; private set; } = "";

    internal void Update(AudioSessionGroup? group)
    {
        if (group is null)
        {
            UpdateControl([], default, default, Name);
            return;
        }
        var original = Owner.SessionName(group.Sessions[0]);
        var alias = Owner.Personalization.Application(key)?.Alias ?? "";
        Name = alias.Length == 0 ? original : alias;
        OriginalName = Name == original ? "" : original;
        var eligible = group.Sessions.Where(s => s.ControlTarget.HasValue).ToArray();
        var summary = eligible.Length == 0 ? group : group with { Sessions = eligible };
        UpdateControl(eligible.Select(s => s.ControlTarget!.Value).ToArray(), summary.Volume, summary.Mute, Name);
    }
}
