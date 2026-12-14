using System.Collections.ObjectModel;

namespace AudioControl.App;

// Keep WPF item containers (focus, editors and expanders) for surviving rows.
internal sealed class StableRows<T> : ObservableCollection<T> where T : class
{
    internal bool Update(IReadOnlyList<T> next)
    {
        if (this.SequenceEqual(next))
            return false;

        var keep = next.ToHashSet();
        for (var i = Count - 1; i >= 0; i--)
            if (!keep.Contains(this[i]))
                RemoveAt(i);

        for (var i = 0; i < next.Count; i++)
        {
            if (i < Count && this[i] == next[i])
                continue;
            var old = IndexOf(next[i]);
            if (old < 0)
                Insert(i, next[i]);
            else
                Move(old, i);
        }
        return true;
    }
}
