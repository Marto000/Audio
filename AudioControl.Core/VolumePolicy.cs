namespace AudioControl.Core;

// Only outgoing requests are constrained. Observations from Windows remain unchanged.
public readonly record struct VolumePolicy(bool Locked, int Maximum)
{
    public static VolumePolicy Unrestricted() => new(false, 100);

    public int Limit(int requested) => Math.Clamp(requested, 0, Math.Clamp(Maximum, 0, 100));
}
