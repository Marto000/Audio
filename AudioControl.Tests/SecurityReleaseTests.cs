using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class SecurityReleaseTests
{
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task ProfileSkipsDependentWritesWhenASafeLevelCannotBeConfirmed(bool muteFails)
    {
        var control = new Control(muteFails);
        var service = new AudioProfileService(control, control, (_, _) => { });
        var profile = new AudioProfile(Guid.NewGuid(), "Home", [
            new("affected", AudioDirection.Output, 42, true, AudioDeviceRoles.Console),
            new("other", AudioDirection.Output, 20, null, AudioDeviceRoles.None)
        ]);
        var snapshot = new AudioDeviceSnapshot([
            new("affected", null, AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, 10, false),
            new("other", null, AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, 25, false)
        ]);

        var result = await service.ApplyAsync(profile, snapshot, CancellationToken.None);

        Assert.Equal(new ProfileResult(1, 0, 1), result);
        Assert.Equal(muteFails ? ["mute:affected", "volume:other"] :
            new[] { "mute:affected", "volume:affected", "volume:other" }, control.Writes);
    }

    private sealed class Control(bool muteFails) : IAudioEndpointControl, IDefaultAudioDeviceControl
    {
        public List<string> Writes { get; } = [];

        public Task<AudioWriteResult<int>> SetVolumeAsync(string id, int percent, CancellationToken token)
        {
            Writes.Add($"volume:{id}");
            return Task.FromResult(new AudioWriteResult<int>(
                id == "affected" ? AudioWriteStatus.Failed : AudioWriteStatus.Applied, percent));
        }

        public Task<AudioWriteResult<bool>> SetMuteAsync(string id, bool muted, CancellationToken token)
        {
            Writes.Add($"mute:{id}");
            return Task.FromResult(new AudioWriteResult<bool>(
                muteFails ? AudioWriteStatus.Failed : AudioWriteStatus.Applied, muted));
        }

        public Task<AudioWriteResult<bool>> ToggleMuteAsync(string id, CancellationToken token) =>
            throw new NotSupportedException();

        public Task<DefaultDeviceSupport> ProbeAsync(CancellationToken token) =>
            Task.FromResult(DefaultDeviceSupport.Available);

        public Task<DefaultDeviceChangeResult> SetDefaultAsync(string id, AudioDirection direction, AudioDeviceRoles roles,
            CancellationToken token)
        {
            Writes.Add($"roles:{id}");
            return Task.FromResult(new DefaultDeviceChangeResult(
                [new(roles, DefaultRoleStatus.Applied, id, true)], DefaultDeviceSupport.Available));
        }
    }
}
