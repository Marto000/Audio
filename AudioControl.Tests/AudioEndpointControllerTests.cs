using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class AudioEndpointControllerTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(43)]
    [InlineData(100)]
    public async Task WritesValidVolumeWithEventContextAndReleasesSession(int percent)
    {
        var fixture = new Fixture();
        var result = await fixture.Control.SetVolumeAsync("endpoint", percent, default);

        Assert.Equal(new AudioWriteResult<int>(AudioWriteStatus.Applied, percent), result);
        Assert.Equal(percent, fixture.Session.Volume);
        Assert.Equal(fixture.Context, Assert.Single(fixture.Session.Contexts));
        Assert.Equal(1, fixture.Refreshes);
        Assert.Equal(1, fixture.Session.Disposals);
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(101)]
    [InlineData(int.MaxValue)]
    public async Task RejectsInvalidVolumeBeforeOpeningEndpoint(int percent)
    {
        var fixture = new Fixture();
        Assert.Equal(AudioWriteStatus.InvalidValue, (await fixture.Control.SetVolumeAsync("endpoint", percent, default)).Status);
        Assert.Equal(0, fixture.Opens);
    }

    [Fact]
    public async Task MuteAndUnmutePreserveVolume()
    {
        var fixture = new Fixture();
        var muted = await fixture.Control.SetMuteAsync("endpoint", true, default);
        var unmuted = await fixture.Control.SetMuteAsync("endpoint", false, default);

        Assert.Equal(new AudioWriteResult<bool>(AudioWriteStatus.Applied, true), muted);
        Assert.Equal(new AudioWriteResult<bool>(AudioWriteStatus.Applied, false), unmuted);
        Assert.Equal(60, fixture.Session.Volume);
        Assert.Equal(0, fixture.Session.VolumeWrites);
        Assert.Equal(2, fixture.Session.Disposals);
    }

    [Fact]
    public async Task ToggleReadsCurrentMuteAndPreservesVolumeThroughRepeatedCycles()
    {
        var fixture = new Fixture();
        await fixture.Control.SetMuteAsync("endpoint", true, default);

        for (var cycle = 0; cycle < 3; cycle++)
        {
            Assert.Equal(new AudioWriteResult<bool>(AudioWriteStatus.Applied, false),
                await fixture.Control.ToggleMuteAsync("endpoint", default));
            Assert.Equal(new AudioWriteResult<bool>(AudioWriteStatus.Applied, true),
                await fixture.Control.ToggleMuteAsync("endpoint", default));
        }

        Assert.Equal(60, fixture.Session.Volume);
        Assert.Equal(0, fixture.Session.VolumeWrites);
    }

    [Theory]
    [InlineData(unchecked((int)0x80070005), AudioWriteStatus.AccessDenied)]
    [InlineData(unchecked((int)0x88890004), AudioWriteStatus.Unavailable)]
    public async Task FailedUnmuteKeepsMuteAndReportsFailure(int hresult, AudioWriteStatus status)
    {
        var fixture = new Fixture();
        await fixture.Control.SetMuteAsync("endpoint", true, default);
        fixture.Session.WriteError = new COMException("simulate failure during unmute", hresult);

        Assert.Equal(status, (await fixture.Control.ToggleMuteAsync("endpoint", default)).Status);
        Assert.True(fixture.Session.Muted);
        Assert.Equal(60, fixture.Session.Volume);
        Assert.Equal("audio.mute.write", Assert.Single(fixture.Errors));
        Assert.Equal(2, fixture.Session.Disposals);
    }

    [Fact]
    public async Task IdenticalValuesDoNotWriteOrRequestRefresh()
    {
        var fixture = new Fixture();
        Assert.Equal(AudioWriteStatus.Unchanged, (await fixture.Control.SetVolumeAsync("endpoint", 60, default)).Status);
        Assert.Equal(AudioWriteStatus.Unchanged, (await fixture.Control.SetMuteAsync("endpoint", false, default)).Status);
        Assert.Empty(fixture.Session.Contexts);
        Assert.Equal(0, fixture.Refreshes);
    }

    [Fact]
    public async Task UnavailableVolumeDoesNotPreventIndependentMute()
    {
        var fixture = new Fixture();
        fixture.Session.Volume = null;

        Assert.Equal(AudioWriteStatus.Unsupported, (await fixture.Control.SetVolumeAsync("endpoint", 20, default)).Status);
        Assert.Equal(AudioWriteStatus.Applied, (await fixture.Control.SetMuteAsync("endpoint", true, default)).Status);
        Assert.Equal(0, fixture.Session.VolumeWrites);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task NeverWritesAnInactiveOrRecentlyDisconnectedEndpoint(bool initiallyActive)
    {
        var fixture = new Fixture();
        fixture.Session.States = new Queue<bool>([initiallyActive, false]);

        Assert.Equal(AudioWriteStatus.Unavailable, (await fixture.Control.SetVolumeAsync("endpoint", 20, default)).Status);
        Assert.Empty(fixture.Session.Contexts);
        Assert.Equal(1, fixture.Refreshes);
        Assert.Equal(1, fixture.Session.Disposals);
    }

    [Theory]
    [InlineData(unchecked((int)0x88890004), AudioWriteStatus.Unavailable)]
    [InlineData(unchecked((int)0x80004001), AudioWriteStatus.Unsupported)]
    [InlineData(unchecked((int)0x80070005), AudioWriteStatus.AccessDenied)]
    [InlineData(unchecked((int)0x80004005), AudioWriteStatus.Failed)]
    public async Task FailedNativeWriteIsReportedAndReleasesTheSession(int hresult, AudioWriteStatus status)
    {
        var fixture = new Fixture();
        fixture.Session.WriteError = new COMException("simulate endpoint error", hresult);

        Assert.Equal(status, (await fixture.Control.SetMuteAsync("endpoint", true, default)).Status);
        Assert.Equal("audio.mute.write", Assert.Single(fixture.Errors));
        Assert.Equal(1, fixture.Refreshes);
        Assert.Equal(1, fixture.Session.Disposals);
    }

    [Fact]
    public async Task CanceledCommandDoesNotOpenEndpoint()
    {
        var fixture = new Fixture();
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            fixture.Control.SetVolumeAsync("endpoint", 20, cancellation.Token));
        Assert.Equal(0, fixture.Opens);
    }

    [Fact]
    public void NotificationContextSeparatesOwnAndExternalEvents()
    {
        var context = Guid.NewGuid();
        var address = Marshal.AllocHGlobal(Marshal.SizeOf<Guid>());
        try
        {
            Marshal.StructureToPtr(context, address, false);
            Assert.True(CoreAudioInterop.IsOwnVolumeNotification(address, context));
            Marshal.StructureToPtr(Guid.Empty, address, false);
            Assert.False(CoreAudioInterop.IsOwnVolumeNotification(address, context));
            Assert.False(CoreAudioInterop.IsOwnVolumeNotification(0, context));
        }
        finally { Marshal.FreeHGlobal(address); }
    }

    private sealed class Fixture
    {
        public Guid Context { get; } = Guid.NewGuid();
        public FakeSession Session { get; } = new();
        public AudioEndpointController Control { get; }
        public List<string> Errors { get; } = [];
        public int Refreshes { get; private set; }
        public int Opens { get; private set; }

        public Fixture()
        {
            Control = new AudioEndpointController(_ =>
            {
                Opens++;
                return Session;
            }, () => Refreshes++, Context, (operation, _) => Errors.Add(operation));
        }
    }

    private sealed class FakeSession : IAudioEndpointSession
    {
        public int? Volume { get; set; } = 60;
        public bool Muted { get; private set; }
        public Queue<bool> States { get; set; } = new();
        public Exception? WriteError { get; set; }
        public List<Guid> Contexts { get; } = [];
        public int VolumeWrites { get; private set; }
        public int Disposals { get; private set; }

        public bool IsActive() => States.Count == 0 || States.Dequeue();
        public int? ReadVolume() => Volume;
        public bool? ReadMute() => Muted;

        public void WriteVolume(int percent, Guid context)
        {
            Write(context);
            Volume = percent;
            VolumeWrites++;
        }

        public void WriteMute(bool muted, Guid context)
        {
            Write(context);
            Muted = muted;
        }

        private void Write(Guid context)
        {
            if (WriteError is not null)
                throw WriteError;

            Contexts.Add(context);
        }

        public void Dispose() => Disposals++;
    }
}
