namespace AudioControl.Core;

public readonly record struct DuplicationLevel(int Percent, bool IsMuted)
{
    public float Gain => IsMuted ? 0f : Math.Clamp(Percent, 0, 100) / 100f;
}

// A render worker samples both fields together, with no lock or queued commands.
public sealed class DuplicationVolume
{
    public const int SafeDestinationPercent = 10;
    public const int DefaultGeneralPercent = 100;
    private const int MuteBit = 1 << 7;
    private int state;

    public DuplicationVolume(double percent) => state = Normalize(percent);

    public DuplicationLevel Level
    {
        get
        {
            var value = Volatile.Read(ref state);
            return new(value & ~MuteBit, (value & MuteBit) != 0);
        }
    }

    public void SetPercent(double percent)
    {
        var normalized = Normalize(percent);
        int before;
        do { before = Volatile.Read(ref state); }
        while (Interlocked.CompareExchange(ref state, (before & MuteBit) | normalized, before) != before);
    }

    public void ToggleMute()
    {
        int before;
        do { before = Volatile.Read(ref state); }
        while (Interlocked.CompareExchange(ref state, before ^ MuteBit, before) != before);
    }

    private static int Normalize(double percent) => double.IsFinite(percent)
        ? (int)Math.Round(Math.Clamp(percent, 0, 100), MidpointRounding.AwayFromZero)
        : 0;
}
