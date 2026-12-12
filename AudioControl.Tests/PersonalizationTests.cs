using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public Task HideSearchAndCycleFavoritesPreserveRealSelection() => OnDispatcher(async dispatcher =>
    {
        var monitor = new FakeMonitor();
        var control = new FakeControl();
        var defaults = new FakeDefaults();
        var selectors = new DefaultAudioDevicesViewModel(defaults, () => { }, () => { }, DefaultTranslation, Rethrow);
        var view = new AudioDevicesViewModel(monitor, control, key => key, Rethrow, dispatcher, selectors);
        var items = view.Personalization;
        view.Start();
        try
        {
            var ready = WaitForFeaturedAsync(view);
            monitor.Publish(Output, Output with { Id = "second", DefaultRoles = AudioDeviceRoles.None });
            var current = await ready;
            var first = items.Device(Output.Id);
            first.Alias = "Desk";
            first.Favorite = true;
            var second = items.Device("second");
            second.Favorite = true;
            second.Order = 1;
            Assert.Equal("second", view.Sections[0].Active[0].Details.Id);
            Assert.Equal("Speakers", current.OriginalName);
            items.Search = "desk";
            Assert.Same(current, Assert.Single(view.Sections[0].Active));
            first.Hidden = true;
            Assert.Empty(view.Sections[0].Active);
            Assert.Equal("Desk", view.Featured?.Name);
            Assert.Contains("Desk", selectors.MainSelectors[0].Header);
            items.ShowHidden = true;
            items.Search = "speakers";
            Assert.Equal(2, view.Sections[0].Active.Count);
            first.Hidden = false;
            Assert.Empty(defaults.Writes);
            view.NextFavorite.Execute(null);
            Assert.Equal(("second", AudioDirection.Output, DefaultAudioDevicesViewModel.MainRoles),
                Assert.Single(defaults.Writes));
            view.SetPeaks(new Dictionary<AudioSessionKey, int>
            {
                [new(Output.Id, "first")] = 17,
                [new(Output.Id, "second")] = 65
            });
            Assert.Equal(65, current.Meter.Peak);
            view.SetPeaks(new Dictionary<AudioSessionKey, int>());
            Assert.False(current.Meter.HasPeak);
            Assert.Empty(control.Writes);
            Assert.Equal(0, control.MuteWrites);
        }
        finally { await view.StopAsync(); }
    });

    [Fact]
    public void AmbiguousAndTransientIdentitiesNeverAcquireAnotherAlias()
    {
        ItemAppearance[] saved = [];
        var items = new PersonalizationViewModel([], changes => { saved = changes; return true; }, key => key);
        var editor = Assert.IsType<ItemEditor>(items.Application(new(@"exe:C:\Test.exe", null, false)));
        editor.Alias = "Voice";
        editor.Icon = ItemIcon.Chat;
        Assert.DoesNotContain("Test.exe", Assert.Single(saved).Key);
        var loaded = new PersonalizationViewModel(saved, _ => false, key => key);
        Assert.Null(loaded.Application(new("process:23:123", null, false)));
        Assert.Null(loaded.Application(new(null, new("render", "23"), false)));
        Assert.Empty(loaded.Application(new(@"exe:C:\Other.exe", null, false))!.Alias);
        var restored = loaded.Application(new(@"exe:C:\Test.exe", null, false))!;
        restored.Alias = "Unsaved";
        Assert.Equal("Voice", restored.Alias);
        Assert.Equal(ItemIcon.Chat, restored.Icon);
        Assert.Empty(ItemAppearance.Normalize([saved[0], saved[0] with { Alias = "ambiguous" }]));
    }

    [Fact]
    public Task FormatAndVisualResetKeepProfilesAndVolumePolicy() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl();
        var defaults = new FakeDefaults();
        var profile = new AudioProfile(Guid.NewGuid(), "Home", [new(Output.Id, AudioDirection.Output, 42, false, AudioDeviceRoles.None)]);
        var store = new FakePreferences { Current = new(Profiles: [profile]) };
        var shell = new ShellViewModel(store, _ => { }, new FakeMonitor(), control,
            defaults, new FakeSessionMonitor(), Rethrow, dispatcher);
        shell.Professional = true;
        shell.AlwaysOnTop = true;
        shell.MaximumVolume = 42;
        shell.VolumeLocked = true;
        shell.Personalization.Device(Output.Id).Alias = "Desk";
        shell.CompactMode.Execute(null);
        Assert.True(shell.Compact);
        shell.UltraMode.Execute(null);
        Assert.True(shell.Ultra);
        shell.Personalization.Search = "Desk";
        shell.ResetAppearance.Execute(null);
        Assert.False(shell.Compact || shell.Ultra || shell.Professional || shell.AlwaysOnTop);
        Assert.Empty(shell.Personalization.Device(Output.Id).Alias);
        Assert.Empty(shell.Personalization.Search);
        Assert.True(shell.VolumeLocked);
        Assert.Equal(42, shell.MaximumVolume);
        Assert.Equal(profile, Assert.Single(store.Current.Profiles!));
        Assert.Empty(defaults.Writes);
        Assert.Empty(control.Writes);
        Assert.Equal(0, control.MuteWrites);
        await shell.Profiles.CloseAsync();
    });
}
