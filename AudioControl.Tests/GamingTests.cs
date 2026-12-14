using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using static AudioControl.Tests.MixerControlViewModelTests;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public void GamingCornersStayOnSelectedMonitorAtHighDpi()
    {
        foreach (var corner in Enum.GetValues<GamingCorner>())
        {
            var bounds = WindowLayout.GamingBounds(corner, -1920, -180, 0, 900, 144);
            Assert.Equal(corner is GamingCorner.TopLeft or GamingCorner.BottomLeft
                ? -1899 : -21 - bounds.Width, bounds.X);
            Assert.Equal(corner is GamingCorner.TopLeft or GamingCorner.TopRight
                ? -159 : 879 - bounds.Height, bounds.Y);
        }
        var small = WindowLayout.GamingBounds(GamingCorner.TopRight, 0, 0, 320, 240, 192);
        Assert.Equal(new WindowPlacement(0, 0, 320, 240, 192), small);
    }

    [Fact]
    public void GamingSilenceIsDistinctFromLowPositivePeaks()
    {
        Assert.Equal(0, SessionWatch.PeakPercent(0));
        Assert.Equal(1, SessionWatch.PeakPercent(0.0001f));
        Assert.Null(SessionWatch.PeakPercent(float.NaN));
    }

    [Fact]
    public Task GamingShortcutConflictsAndSaveFailuresPreservePreviousRegistration() => OnDispatcher(async dispatcher =>
    {
        var store = new GamingStore();
        var shell = new ShellViewModel(store, _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher);
        var keys = new GamingKeys();
        shell.AttachGaming(keys);
        var original = new ProfileShortcut(3, 'A');
        Assert.Equal(original, Assert.Single(keys.Active));
        shell.GamingShortcut = "Escape";
        shell.SaveGaming.Execute(null);
        Assert.Equal(original, Assert.Single(keys.Active));
        shell.GamingShortcut = "Ctrl+F1";
        keys.Active.Add(new(2, 0x70));
        shell.SaveGaming.Execute(null);
        Assert.Equal("Ctrl+Alt+A", store.Value.GamingShortcut);
        keys.Active.Remove(new(2, 0x70));
        store.Fail = true;
        shell.SaveGaming.Execute(null);
        Assert.Equal(original, Assert.Single(keys.Active));
        store.Fail = false;
        shell.GamingPosition = 3;
        shell.GamingOpacity = 72;
        shell.SaveGaming.Execute(null);
        Assert.Equal(new ProfileShortcut(2, 0x70), Assert.Single(keys.Active));
        Assert.Equal(GamingCorner.BottomLeft, shell.Corner);
        Assert.Equal(.72, shell.OverlayOpacity);
        shell.GamingShortcut = "";
        shell.SaveGaming.Execute(null);
        Assert.Empty(keys.Active);
        await CloseGamingShell(shell);
    });

    [Fact]
    public Task GamingUsesSignalInsteadOfFavoritesAndPreservesRowsAndTargets() => OnDispatcher(async dispatcher =>
    {
        var a = Controllable("a") with { Application = new("exe:game", "Game", default) };
        var other = Controllable("other", "b") with { Application = a.Application };
        var b = Controllable("b") with { Application = new("exe:chat", "Chat", default) };
        var system = Controllable("sys") with { IsSystemSound = true };
        var service = new MixerService(a, other, b, system);
        var mixer = new MixerViewModel(service, k => k, Rethrow, dispatcher) { Search = "unmatched" };
        var list = new GamingApplications(mixer, k => k);
        mixer.InventoryChanged += list.Rebuild;
        var editor = mixer.Personalization.Application(new("exe:game", null, false))!;
        editor.Alias = "Arcade";
        Assert.False(editor.Favorite);
        list.Rebuild(new(service.Current));
        list.Sample(new Dictionary<AudioSessionKey, int> { [system.Key] = 88, [a.Key] = 0 }, 0);
        Assert.Empty(list.Items);
        list.Sample(new Dictionary<AudioSessionKey, int> { [b.Key] = 1 }, 10);
        list.Sample(new Dictionary<AudioSessionKey, int> { [other.Key] = 30 }, 20);
        var game = list.Items[1];
        Assert.Equal("Chat", list.Items[0].Name);
        Assert.Equal("Arcade", game.Name);
        Assert.Equal(2, game.Targets.Count);
        game.SliderValue = 37;
        mixer.CommitDraft();
        game.ToggleMute.Execute(null);
        Assert.Equal(2, service.Operations.Count);
        Assert.All(service.Operations, op => Assert.Equal(2, op.Targets.Length));
        Assert.False(service.Current[2].IsMuted);
        Assert.Same(game, list.Items[1]);
        list.Rebuild(new([a, b]));
        Assert.Single(game.Targets);
        list.Expire(10_009);
        Assert.Equal(2, list.Items.Count);
        list.Expire(10_010);
        Assert.Same(game, Assert.Single(list.Items));
        game.DragTargets = game.Targets;
        list.Expire(10_020);
        Assert.Same(game, Assert.Single(list.Items));
        game.DragTargets = null;
        list.Rebuild(new([]));
        Assert.False(game.CanWrite);
        list.Expire(10_021);
        Assert.Empty(list.Items);
        await mixer.StopAsync();
    });

    [Fact]
    public Task GamingOverlayReleasesEscapeAndMeteringWhenHidden() => OnDispatcher(async dispatcher =>
    {
        var sessions = new FakeSessionMonitor();
        var devices = new FakeMonitor();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, devices, new FakeControl(),
            new FakeDefaults(), sessions, Rethrow, dispatcher);
        var keys = new GamingKeys();
        var panel = new GamingWindow(shell, keys);
        shell.AudioDevices.Start();
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            devices.Publish(Output, Output with { Direction = AudioDirection.Input, Id = "mic" });
            await ready;
            Assert.NotNull(shell.AudioDevices.FeaturedInput);
            Assert.False(panel.ShowActivated);
            Assert.False(panel.ShowInTaskbar);
            panel.Toggle();
            Assert.True(panel.IsVisible);
            Assert.Equal(new ProfileShortcut(0, 27), Assert.Single(keys.Active));
            Assert.True(sessions.MeterChanges.Last());
            panel.Toggle();
            Assert.False(panel.IsVisible);
            Assert.Null(panel.DataContext);
            Assert.Null(panel.Applications.ItemsSource);
            Assert.Empty(keys.Active);
            Assert.False(sessions.MeterChanges.Last());
            shell.SetWindowVisible(true);
            panel.Toggle();
            panel.Dismiss();
            Assert.True(sessions.MeterChanges.Last());
        }
        finally
        {
            panel.Shutdown();
            await CloseGamingShell(shell);
        }
    });

    [Fact]
    public Task GamingPanelTracksLiveSamplesAndDetachesWithoutChangingMainFilters() => OnDispatcher(async dispatcher =>
    {
        var current = Controllable("live") with { Application = new("exe:live", "Live", default) };
        var service = new MixerService(current);
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), service, Rethrow, dispatcher);
        shell.Mixer.Search = "unmatched";
        var panel = new GamingWindow(shell, new GamingKeys());
        shell.Mixer.Start();
        try
        {
            panel.Toggle();
            service.PublishMarker();
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            while (!panel.Applications.HasItems)
                await Task.Delay(10, timeout.Token);
            var row = Assert.IsType<GamingRow>(panel.Applications.Items[0]);
            Assert.Equal("Live", row.Name);
            Assert.Empty(shell.Mixer.Groups);
            shell.Personalization.Application(new("exe:live", null, false))!.Alias = "Radio";
            Assert.Equal("Radio", row.Name);
            panel.Dismiss();
            Assert.Empty(panel.Applications.Items);
            Assert.Empty(service.Operations);
            Assert.Equal("unmatched", shell.Mixer.Search);
        }
        finally
        {
            panel.Shutdown();
            await CloseGamingShell(shell);
        }
    });

    private static Task CloseGamingShell(ShellViewModel shell) => Task.WhenAll(shell.AudioDevices.StopAsync(),
        shell.Mixer.StopAsync(), shell.Microphone.CloseAsync(), shell.Profiles.CloseAsync(), shell.Duplication.CloseAsync());

    private sealed class GamingStore : IPreferencesStore
    {
        internal UserPreferences Value { get; private set; } = new();
        internal bool Fail { get; set; }
        public UserPreferences Load() => Value;
        public void Save(UserPreferences value) => Value = Fail ? throw new System.IO.IOException() : value;
    }

    private sealed class GamingKeys : IProfileShortcuts
    {
        public HashSet<ProfileShortcut> Active { get; } = [];
        public bool Register(Guid profile, ProfileShortcut shortcut) => Active.Add(shortcut);
        public void Unregister(Guid profile, ProfileShortcut shortcut) => Active.Remove(shortcut);
    }
}
