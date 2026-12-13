using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class AudioProfileTests
{
    [Fact]
    public async Task ShortcutAndManualApplyHonorCurrentPolicyWithoutEditingTheProfile()
    {
        var policy = new VolumePolicy(true, 35);
        var control = new Control();
        var service = new AudioProfileService(control, control, (_, _) => { }, () => policy);
        var profile = new AudioProfile(Guid.NewGuid(), "Work",
            [new("present", AudioDirection.Output, 95, false, AudioDeviceRoles.Console)], "Ctrl+Alt+1");
        var model = new ProfileViewModel([profile], service, _ => true, key => key);
        model.SetSnapshot(Snapshot());
        model.StartApply(profile.Id);
        Assert.Empty(control.Writes);

        policy = new(false, 35);
        model.Selected = profile;
        model.SetRoutingBusy(true);
        Assert.False(model.Apply.CanExecute(null));
        model.StartApply(profile.Id);
        Assert.Empty(control.Writes);
        model.SetRoutingBusy(false);
        model.Apply.Execute(null);
        await model.CloseAsync();
        Assert.Equal(["volume:present:35", "mute:present:False", "roles:present:Console"], control.Writes);
        Assert.Equal(95, profile.Endpoints[0].VolumePercent);
    }

    [Fact]
    public async Task AppliesPresentDevicesAndReportsPartialAndMissingDevices()
    {
        var control = new Control { UnwritableVolume = "failed" };
        var service = new AudioProfileService(control, control, (_, _) => { });
        var profile = new AudioProfile(Guid.NewGuid(), "Home", [
            new("present", AudioDirection.Output, 42, true, AudioDeviceRoles.Console),
            new("failed", AudioDirection.Input, 20, false, AudioDeviceRoles.None),
            new("missing", AudioDirection.Output, 50, null, AudioDeviceRoles.None)
        ]);

        var result = await service.ApplyAsync(profile, Snapshot(), CancellationToken.None);

        Assert.Equal(new ProfileResult(1, 1, 1), result);
        Assert.Equal(["mute:present:True", "volume:present:42", "roles:present:Console", "volume:failed:20"], control.Writes);
    }

    [Fact]
    public async Task IncompatibleProfilesPerformNoWrites()
    {
        var control = new Control();
        var service = new AudioProfileService(control, control, (_, _) => { });
        var profile = new AudioProfile(Guid.NewGuid(), "Future",
            [new("present", AudioDirection.Output, 50, null, AudioDeviceRoles.None)], Version: 2);

        await Assert.ThrowsAsync<ArgumentException>(() => service.ApplyAsync(profile, Snapshot(), CancellationToken.None));
        Assert.False(AudioProfileService.IsCompatible(profile with
        {
            Version = 1,
            Endpoints = [.. profile.Endpoints, new("PRESENT", AudioDirection.Input, 8, null, AudioDeviceRoles.None)]
        }));
        Assert.Empty(control.Writes);
    }

    [Fact]
    public async Task ShortcutConflictAndFailedSavePreservePreviousBinding()
    {
        var control = new Control();
        var service = new AudioProfileService(control, control, (_, _) => { });
        var profile = new AudioProfile(Guid.NewGuid(), "Work",
            [new("present", AudioDirection.Output, 50, null, AudioDeviceRoles.None)], "Ctrl+Alt+1");
        var save = false;
        var model = new ProfileViewModel([profile], service, _ => save, key => key);
        var platform = new Shortcuts();
        model.AttachShortcuts(platform);
        model.Selected = profile;
        platform.Block = true;

        model.Shortcut = "Alt+Ctrl+2";
        model.SaveShortcut.Execute(null);
        Assert.Equal("ProfileShortcutConflict", model.Status);
        Assert.Same(profile, Assert.Single(model.Profiles));

        platform.Block = false;
        model.SaveShortcut.Execute(null);
        Assert.Equal("SaveError", model.Status);
        Assert.Single(platform.Registered);
        Assert.Same(profile, Assert.Single(model.Profiles));

        save = true;
        model.SaveShortcut.Execute(null);
        Assert.Equal("ProfileShortcutSaved", model.Status);
        Assert.True(ProfileShortcut.TryParse("Ctrl+Alt+2", out var expected));
        Assert.Equal(expected, Assert.Single(platform.Registered));
        Assert.Empty(control.Writes);
        await model.CloseAsync();
    }

    [Theory]
    [InlineData("Ctrl+Alt+2", true)]
    [InlineData("Alt+Shift+F11", true)]
    [InlineData("Ctrl+Ctrl+F1", false)]
    [InlineData("Shift+1", false)]
    [InlineData("Ctrl+F12", false)]
    [InlineData("Win+A", false)]
    public void ChecksSupportedShortcutSyntax(string gesture, bool valid) =>
        Assert.Equal(valid, ProfileShortcut.TryParse(gesture, out _));

    [Fact]
    public Task MicrophoneEffectsAreOptInAndDoNotWriteDevicesOrTriggerCapture() =>
        AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
        {
            var control = new Control();
            var service = new AudioProfileService(control, control, (_, _) => { });
            var profile = new AudioProfile(Guid.NewGuid(), "Speech",
                [new("present", AudioDirection.Output, 42, null, AudioDeviceRoles.None)]);
            var processor = new AudioControl.Audio.MicrophoneEngine(true);
            var mic = new MicrophoneViewModel(processor, key => key, dispatcher);
            var save = false;
            var model = new ProfileViewModel([profile], service, _ => save, key => key, mic) { Selected = profile };
            try
            {
                model.SetSnapshot(Snapshot());
                Assert.False(model.LoadProcessing.CanExecute(null));
                mic.LoadProcessing(new() { GateEnabled = true, GateDepthDb = 999, HighPassEnabled = true,
                    VoiceIsolationEnabled = true, VoiceIsolationIntensity = 0.65 });
                model.SaveProcessing.Execute(null);
                Assert.Equal("SaveError", model.Status);
                Assert.Null(model.Selected!.Microphone);
                save = true;
                model.Name = "Unsaved draft";
                model.SaveProcessing.Execute(null);
                Assert.Equal("Unsaved draft", model.Name);
                Assert.Equal(profile.Name, model.Selected!.Name);
                Assert.Equal(36, model.Selected!.Microphone!.GateDepthDb);
                mic.ResetEffects.Execute(null);
                model.Update.Execute(null);
                Assert.NotNull(model.Selected!.Microphone);
                model.LoadProcessing.Execute(null);
                Assert.True(mic.Settings.GateEnabled && mic.Settings.HighPassEnabled);
                Assert.True(mic.IsolationEnabled);
                Assert.Equal(65, mic.IsolationPercent);
                Assert.Empty(control.Writes);
                mic.ResetEffects.Execute(null);
                model.StartApply(profile.Id);
                Assert.False(mic.Settings.HasEffects);
                Assert.NotEmpty(control.Writes);
                model.ClearProcessing.Execute(null);
                Assert.Null(model.Selected!.Microphone);
                Assert.Equal(MicrophoneState.Idle, processor.Snapshot.State);
                var normal = new ProfileViewModel([profile], service, _ => true, key => key) { Selected = profile };
                Assert.False(normal.ShowProcessing);
                Assert.False(normal.SaveProcessing.CanExecute(null));
                await normal.CloseAsync();
            }
            finally { await Task.WhenAll(model.CloseAsync(), mic.CloseAsync()); }
        });

    private static AudioDeviceSnapshot Snapshot() => new([
        new("present", null, AudioDirection.Output, AudioDeviceState.Active, AudioDeviceRoles.None, 20, false),
        new("failed", null, AudioDirection.Input, AudioDeviceState.Active, AudioDeviceRoles.None, 10, true)
    ]);

    private sealed class Shortcuts : IProfileShortcuts
    {
        public HashSet<ProfileShortcut> Registered { get; } = [];
        public bool Block { get; set; }
        public bool Register(Guid profile, ProfileShortcut shortcut) => !Block && Registered.Add(shortcut);
        public void Unregister(Guid profile, ProfileShortcut shortcut) => Registered.Remove(shortcut);
    }

    private sealed class Control : IAudioEndpointControl, IDefaultAudioDeviceControl
    {
        public List<string> Writes { get; } = [];
        public string? UnwritableVolume { get; init; }

        public Task<AudioWriteResult<int>> SetVolumeAsync(string id, int percent, CancellationToken token)
        {
            Writes.Add($"volume:{id}:{percent}");
            return Task.FromResult(new AudioWriteResult<int>(
                id == UnwritableVolume ? AudioWriteStatus.Failed : AudioWriteStatus.Applied, percent));
        }

        public Task<AudioWriteResult<bool>> SetMuteAsync(string id, bool muted, CancellationToken token)
        {
            Writes.Add($"mute:{id}:{muted}");
            return Task.FromResult(new AudioWriteResult<bool>(AudioWriteStatus.Applied, muted));
        }

        public Task<AudioWriteResult<bool>> ToggleMuteAsync(string id, CancellationToken token) =>
            throw new InvalidOperationException("Profiles must use an idempotent mute operation.");

        public Task<DefaultDeviceSupport> ProbeAsync(CancellationToken token) =>
            Task.FromResult(DefaultDeviceSupport.Available);

        public Task<DefaultDeviceChangeResult> SetDefaultAsync(string id, AudioDirection direction, AudioDeviceRoles roles,
            CancellationToken token)
        {
            Writes.Add($"roles:{id}:{roles}");
            return Task.FromResult(new DefaultDeviceChangeResult(
                [new(roles, DefaultRoleStatus.Applied, id, true)], DefaultDeviceSupport.Available));
        }
    }
}
