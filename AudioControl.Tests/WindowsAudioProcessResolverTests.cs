using AudioControl.Infrastructure;

namespace AudioControl.Tests;

public sealed class WindowsAudioProcessResolverTests
{
    [Fact]
    public void LiveProcessResolvesStableLocalIdentityAcrossObservations()
    {
        var resolver = new WindowsAudioProcessResolver();

        using var first = resolver.Observe((uint)Environment.ProcessId, () => { });
        using var second = resolver.Observe((uint)Environment.ProcessId, () => { });

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEmpty(first.Identity.Key);
        Assert.Equal(first.Identity, second.Identity);
        Assert.False(first.HasExited);
    }

    [Fact]
    public void UnavailableProcessLeavesItsIdentityUnresolved()
    {
        var resolver = new WindowsAudioProcessResolver();
        using var result = resolver.Observe(uint.MaxValue, () => { });

        Assert.Null(result);
    }
}
