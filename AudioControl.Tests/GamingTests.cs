using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using static AudioControl.Tests.MixerControlViewModelTests;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public void GamingFallbackRequiresConfirmedRefusalAndUnchangedForeground()
    {
        Assert.True(GamingWindow.ShouldFallback(true, false, 1, 1));
        Assert.False(GamingWindow.ShouldFallback(false, false, 1, 1));
        Assert.False(GamingWindow.ShouldFallback(true, true, 1, 1));
        Assert.False(GamingWindow.ShouldFallback(true, false, 1, 2));
        Assert.False(GamingWindow.ShouldFallback(true, false, 0, 0));
        Assert.False(GamingWindow.ShouldFallback(true, false, 1, 0));
    }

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
        var game = new System.Windows.Window { WindowStyle = System.Windows.WindowStyle.None,
            Width = 320, Height = 180, ShowInTaskbar = false };
        shell.AudioDevices.Start();
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            devices.Publish(Output, Output with { Direction = AudioDirection.Input, Id = "mic" });
            await ready;
            Assert.NotNull(shell.AudioDevices.FeaturedInput);
            game.Show();
            var gameHandle = new System.Windows.Interop.WindowInteropHelper(game).Handle;
            var foregroundAvailable = TestForeground() == gameHandle;
            Assert.True(game.IsActive);
            Assert.True(panel.ShowActivated);
            Assert.False(panel.ShowInTaskbar);
            panel.Toggle();
            Assert.True(panel.IsVisible);
            Assert.True(game.IsVisible);
            Assert.Equal(System.Windows.WindowState.Normal, game.WindowState);
            Assert.True(panel.CloseButton.IsKeyboardFocused);
            panel.UpdateLayout();
            var button = panel.CloseButton;
            var point = button.TranslatePoint(new(button.ActualWidth / 2, button.ActualHeight / 2), panel);
            var hit = Assert.IsAssignableFrom<System.Windows.DependencyObject>(panel.InputHitTest(point));
            Assert.True(hit == button || button.IsAncestorOf(hit), hit.ToString());
            // Initialize the test dispatcher mouse source without moving the system pointer.
            var handle = new System.Windows.Interop.WindowInteropHelper(panel).Handle;
            SetCapture(handle);
            SendTestMessage(handle, 0x0200, 0, ((int)point.Y << 16) | (int)point.X);
            Assert.True(button.CaptureMouse());
            if (foregroundAvailable) Assert.Equal(handle, TestForeground());
            Assert.Equal(new ProfileShortcut(0, 27), Assert.Single(keys.Active));
            Assert.True(sessions.MeterChanges.Last());
            panel.Toggle();
            Assert.False(panel.IsVisible);
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            // Isolated desktops may have no system foreground window.
            if (foregroundAvailable) Assert.Equal(gameHandle, TestForeground());
            Assert.False(panel.IsMouseCaptureWithin);
            Assert.False(panel.IsKeyboardFocusWithin);
            Assert.Null(panel.DataContext);
            Assert.Null(panel.Applications.ItemsSource);
            Assert.Empty(keys.Active);
            Assert.False(sessions.MeterChanges.Last());
            shell.SetWindowVisible(true);
            panel.Toggle();
            Assert.True(panel.CloseButton.IsKeyboardFocused);
            game.Hide();
            game.Show();
            Assert.False(panel.IsVisible);
            Assert.True(game.IsActive);
            Assert.Empty(keys.Active);
            Assert.True(sessions.MeterChanges.Last());
        }
        finally
        {
            panel.Shutdown();
            game.Close();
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

    [Fact]
    public Task GamingHotkeysOperateWithoutPanelAndRespectPolicy() => OnDispatcher(async dispatcher =>
    {
        var devices = new FakeMonitor();
        var control = new FakeControl();
        var sessions = new FakeSessionMonitor();
        var store = new GamingStore();
        var shell = new ShellViewModel(store, _ => { }, devices, control, new FakeDefaults(),
            sessions, Rethrow, dispatcher);
        var keys = new GamingKeys();
        shell.AttachGaming(keys);
        var requests = new List<(bool Standalone, bool Toggle)>();
        shell.GamingRequested += (window, toggle) => requests.Add((window, toggle));
        shell.AudioDevices.Start();
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            devices.Publish(Output, Output with { Direction = AudioDirection.Input, Id = "mic" });
            await ready;
            shell.OutputUpKey = "Ctrl+1";
            shell.OutputDownKey = "ctrl + 1";
            shell.SaveGaming.Execute(null);
            Assert.Single(keys.Active);
            Assert.Contains(shell.OutputDownKeyLabel, shell.GamingStatus);
            shell.OutputDownKey = "Ctrl+2";
            shell.OutputMuteKey = "Ctrl+3";
            shell.InputUpKey = "Ctrl+4";
            shell.InputDownKey = "Ctrl+5";
            shell.InputMuteKey = "Ctrl+6";
            shell.GamingStandalone = true;
            shell.SaveGaming.Execute(null);
            Assert.Equal(7, keys.Active.Count);
            Assert.True(store.Value.GamingStandalone);
            Assert.Equal("Ctrl+6", store.Value.AudioHotkeys?.InputMute);
            void Press(char key) => Assert.True(shell.HandleGamingShortcut(keys.Ids[new(2, key)]));
            shell.MaximumVolume = 61;
            Press('1');
            Assert.Equal(61, shell.AudioDevices.Featured!.SliderValue);
            Press('2');
            Assert.Equal(59, shell.AudioDevices.Featured.SliderValue);
            Press('5');
            Assert.Equal(58, shell.AudioDevices.FeaturedInput!.SliderValue);
            Press('4');
            Assert.Equal(60, shell.AudioDevices.FeaturedInput.SliderValue);
            shell.VolumeLocked = true;
            var locked = shell.AudioDevices.Featured.SliderValue;
            Press('2');
            Assert.Equal(locked, shell.AudioDevices.Featured.SliderValue);
            Press('3');
            Press('6');
            Assert.Equal(2, control.MuteWrites);
            Assert.Empty(requests);
            Assert.DoesNotContain(true, sessions.MeterChanges);
            (shell.OutputUpKey, shell.OutputDownKey) = (shell.OutputDownKey, shell.OutputUpKey);
            shell.SaveGaming.Execute(null);
            shell.VolumeLocked = false;
            Press('1');
            Assert.Equal(locked - 2, shell.AudioDevices.Featured.SliderValue);
            Assert.True(shell.HandleGamingShortcut(keys.Ids[new(3, 'A')]));
            Assert.Equal((true, true), Assert.Single(requests));
            shell.OpenGamingWindow.Execute(null);
            Assert.Equal((true, false), requests.Last());
            Assert.False(shell.HandleGamingShortcut(Guid.NewGuid()));
            shell.GamingShortcut = "";
            shell.SaveGaming.Execute(null);
            Assert.Equal(6, keys.Active.Count);
            Press('3');
            Assert.Equal(3, control.MuteWrites);
            Assert.Equal(2, requests.Count);
        }
        finally { await CloseGamingShell(shell); }
    });

    [Fact]
    public Task GamingStandaloneKeepsLocalEscapeAndSuspendsWhenMinimized() => OnDispatcher(async dispatcher =>
    {
        var sessions = new FakeSessionMonitor();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), sessions, Rethrow, dispatcher);
        var keys = new GamingKeys();
        var panel = new GamingWindow(shell, keys, standalone: true);
        var other = new System.Windows.Window { Width = 200, Height = 100, ShowInTaskbar = false };
        try
        {
            panel.Toggle();
            Assert.True(panel.ShowInTaskbar);
            Assert.False(panel.Topmost);
            Assert.False(panel.AllowsTransparency);
            Assert.Empty(keys.Active);
            Assert.True(sessions.MeterChanges.Last());
            other.Show();
            Assert.True(panel.IsVisible);
            panel.WindowState = System.Windows.WindowState.Minimized;
            Assert.False(sessions.MeterChanges.Last());
            panel.WindowState = System.Windows.WindowState.Normal;
            Assert.True(sessions.MeterChanges.Last());
            panel.RaiseEvent(new System.Windows.Input.KeyEventArgs(System.Windows.Input.Keyboard.PrimaryDevice,
                System.Windows.PresentationSource.FromVisual(panel), 0, System.Windows.Input.Key.Escape)
                { RoutedEvent = System.Windows.Input.Keyboard.PreviewKeyDownEvent });
            Assert.False(panel.IsVisible);
            Assert.False(sessions.MeterChanges.Last());
            Assert.Null(panel.DataContext);
            Assert.Empty(keys.Active);
        }
        finally
        {
            panel.Shutdown();
            other.Close();
            await CloseGamingShell(shell);
        }
    });

    [Theory]
    [InlineData("minimized")]
    [InlineData("rejected")]
    [InlineData("lost-after-hide")]
    [InlineData("changed-thread")]
    [InlineData("changed-process")]
    [InlineData("switch-during-restore")]
    [InlineData("reopened")]
    public Task GamingReturnChecksOwnershipAndRespectsFocusChanges(string scenario) => OnDispatcher(async dispatcher =>
    {
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher);
        var desktop = new TestGamingDesktop();
        var panel = new GamingWindow(shell, new GamingKeys(), desktop: desktop);
        var notices = 0;
        panel.ReturnFailed += () => notices++;
        try
        {
            panel.Toggle();
            desktop.Current = new System.Windows.Interop.WindowInteropHelper(panel).Handle;
            desktop.Iconic = scenario is "minimized" or "switch-during-restore";
            desktop.DeferShow = scenario == "switch-during-restore";
            desktop.Reject = scenario is "rejected" or "reopened";
            if (scenario == "changed-thread") desktop.Owner = (12, 88);
            if (scenario == "changed-process") desktop.Owner = (99, 34);
            panel.Dismiss();
            if (scenario == "switch-during-restore") desktop.Current = 3;
            if (scenario == "lost-after-hide") desktop.Current = 0;
            if (scenario == "reopened")
            {
                desktop.Current = 1;
                panel.Toggle();
            }
            await panel.FocusRecovery.WaitAsync(TimeSpan.FromSeconds(3));
            Assert.Equal(scenario == "reopened", panel.IsVisible);
            Assert.Equal(scenario is "rejected" or "lost-after-hide" ? 1 : 0, notices);
            Assert.Equal(scenario is "minimized" or "switch-during-restore" ? 1 : 0, desktop.Shows);
            Assert.Equal(scenario is "changed-thread" or "changed-process" or "switch-during-restore" ? 0 : 1,
                desktop.Attempts);
            if (scenario == "minimized") Assert.Equal((nint)1, desktop.Current);
            if (scenario == "switch-during-restore") Assert.Equal((nint)3, desktop.Current);
        }
        finally
        {
            panel.Shutdown();
            await CloseGamingShell(shell);
        }
    });

    private sealed class TestGamingDesktop : GamingDesktop
    {
        internal nint Current = 1;
        internal (uint, uint) Owner = (12, 34);
        internal bool Iconic, Reject, DeferShow;
        internal int Shows, Attempts;
        internal override nint Foreground => Current;
        internal override (uint Process, uint Thread) VisibleOwner(nint window) => window == 1 ? Owner : default;
        internal override bool Minimized(nint window) => Iconic;
        internal override bool ShowWithoutActivation(nint window)
        {
            Assert.Equal((nint)1, window);
            Shows++;
            if (!DeferShow) Iconic = false;
            return true;
        }

        internal override bool Activate(nint window)
        {
            Attempts++;
            if (!Reject) Current = window;
            return !Reject;
        }
    }

    private static Task CloseGamingShell(ShellViewModel shell) => Task.WhenAll(shell.AudioDevices.StopAsync(),
        shell.Mixer.StopAsync(), shell.Microphone.CloseAsync(), shell.Profiles.CloseAsync(), shell.Duplication.CloseAsync());

    private sealed class GamingStore : IPreferencesStore
    {
        internal UserPreferences Value { get; private set; } = new();
        internal bool Fail { get; set; }
        public UserPreferences Load() => Value;
        public void Save(UserPreferences value) => Value = Fail ? throw new System.IO.IOException() : value;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "GetForegroundWindow")]
    private static extern nint TestForeground();

    private sealed class GamingKeys : IProfileShortcuts
    {
        public HashSet<ProfileShortcut> Active { get; } = [];
        public Dictionary<ProfileShortcut, Guid> Ids { get; } = [];
        public bool Register(Guid profile, ProfileShortcut shortcut)
        {
            if (!Active.Add(shortcut)) return false;
            Ids.Add(shortcut, profile);
            return true;
        }
        public void Unregister(Guid profile, ProfileShortcut shortcut)
        {
            Assert.Equal(profile, Ids[shortcut]);
            Ids.Remove(shortcut);
            Active.Remove(shortcut);
        }
    }
}
