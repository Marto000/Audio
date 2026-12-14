using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using AudioControl.App;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public void ValidationRequiresOptInAndHonorsIndependentKillSwitches()
    {
        string[] all = ["--validate-experimental"];
        var off = (RoutingAccess.Disabled, false, false);
        Assert.Equal(off, AudioControl.App.App.SelectFeatures([], false, true, false));
        Assert.Equal(off, AudioControl.App.App.SelectFeatures(
            [.. all, "--validate-routing", "--validate-microphone", "--validate-duplication"], true, false, false));
        Assert.Equal((RoutingAccess.Experimental, true, true), AudioControl.App.App.SelectFeatures(all, false, true, false));
        Assert.Equal((RoutingAccess.Disabled, true, true), AudioControl.App.App.SelectFeatures(all, false, true, true));
        Assert.Equal(off, AudioControl.App.App.SelectFeatures(
            [.. all, "--disable-routing", "--disable-microphone", "--disable-duplication"], false, true, false));
        Assert.Equal((RoutingAccess.Disabled, false, true),
            AudioControl.App.App.SelectFeatures(["--validate-microphone"], false, true, false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task FactoryResetPreservesOnlyExplicitScopeAndSurvivesClosing(bool delete) => OnDispatcher(async dispatcher =>
    {
        var directory = Directory.CreateTempSubdirectory("AudioControl-reset-");
        try
        {
            var store = new JsonPreferencesStore(directory.FullName, new LocalErrorLog(directory.FullName));
            var profile = new AudioProfile(Guid.NewGuid(), "Test", [], "Ctrl+F1");
            var initial = new UserPreferences(AppLanguage.English, AppTheme.Dark, [profile], [],
                new(20, 10, 620, 480, 96), WindowFormat.Compact, true, true, true, true, 28, true);
            store.Save(initial);
            var startup = new FakeStartup();
            startup.SetEnabled(true);
            var control = new FakeControl();
            var defaults = new FakeDefaults();
            var shell = new ShellViewModel(store, _ => { }, new FakeMonitor(), control, defaults, new FakeSessionMonitor(),
                Rethrow, dispatcher);
            shell.AttachDesktop(startup, null);
            Assert.False(shell.TryFactoryReset(delete, _ => false));
            Assert.True(startup.Enabled);
            Assert.Equal(28, store.Load().MaximumVolume);
            Assert.True(shell.TryFactoryReset(delete, message =>
            {
                Assert.Contains(delete ? "permanently deleted" : "will be kept", message);
                Assert.Contains("Windows", message);
                return true;
            }));
            shell.SavePlacement(new(20, 20, 700, 500, 96));
            var saved = store.Load();
            Assert.Equal(new UserPreferences(), saved with { Profiles = null });
            if (delete)
                Assert.Null(saved.Profiles);
            else
                Assert.Equal(profile.Id, Assert.Single(saved.Profiles!).Id);
            Assert.False(startup.Enabled);
            Assert.Empty(control.Writes);
            Assert.Empty(control.MuteRequests);
            Assert.Empty(defaults.Writes);
            await shell.Profiles.CloseAsync();
        }
        finally { directory.Delete(true); }
    });

    [Fact]
    public Task FactoryResetRollsBackStartupOnLockedFileAndProtectsUnreadableProfiles() => OnDispatcher(async dispatcher =>
    {
        var directory = Directory.CreateTempSubdirectory("AudioControl-reset-");
        try
        {
            var file = Path.Combine(directory.FullName, "preferences.json");
            var store = new JsonPreferencesStore(directory.FullName, new LocalErrorLog(directory.FullName));
            store.Save(new(Theme: AppTheme.Dark));
            var startup = new FakeStartup();
            startup.SetEnabled(true);
            var shell = new ShellViewModel(store, _ => { }, new FakeMonitor(), new FakeControl(), new FakeDefaults(),
                new FakeSessionMonitor(), (_, _) => { }, dispatcher);
            shell.AttachDesktop(startup, null);
            using (File.OpenRead(file))
                Assert.False(shell.TryFactoryReset(true, _ => true));
            Assert.Equal([true, false, true], startup.Writes);
            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            Assert.Empty(directory.GetFiles("*.tmp"));
            startup.Fail = true;
            Assert.False(shell.TryFactoryReset(false, _ => true));
            Assert.Equal(AppTheme.Dark, store.Load().Theme);
            File.WriteAllText(file, "{");
            Assert.False(shell.TryFactoryReset(false, _ => true));
            Assert.Contains("perfiles", shell.FactoryError);
            Assert.Equal("{", File.ReadAllText(file));
            await shell.Profiles.CloseAsync();
        }
        finally { directory.Delete(true); }
    });

    [Fact]
    public Task MuteAndOrdinaryNotificationsKeepScrolledCardAndFocus() => OnDispatcher(async dispatcher =>
    {
        var monitor = new FakeMonitor();
        var wait = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl { BeforeMuteResult = (_, token) => wait.Task.WaitAsync(token) };
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, monitor, control, new FakeDefaults(),
            new FakeSessionMonitor(), Rethrow, dispatcher);
        var window = new MainWindow { DataContext = shell, Height = 450, Width = 720,
            ShowActivated = false, Opacity = 0, ShowInTaskbar = false };
        var scroll = Assert.IsType<ScrollViewer>(window.FindName("PageScroll"));
        var devices = Enumerable.Range(0, 12).Select(i => Output with
        {
            Name = $"Output {i:D2}", Id = $"out{i}", DefaultRoles = i == 0 ? AudioDeviceRoles.Multimedia : 0
        }).ToArray();
        shell.AudioDevices.Start();
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            monitor.Publish(devices.ToArray());
            await ready;
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var row = shell.AudioDevices.Sections[0].Active[8];
            Button Mute() => Assert.Single(VisibleButtons(scroll), b => b.Command == row.ToggleMute);
            var button = Mute();
            button.BringIntoView();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            FocusManager.SetFocusedElement(window, button);
            var offset = scroll.VerticalOffset;
            Assert.True(offset > 0);
            button.Command.Execute(null);
            Assert.True(button.IsEnabled);
            Assert.False(shell.TryFactoryReset(true, _ => true));
            Assert.NotEmpty(shell.FactoryError);
            devices[8] = devices[8] with { IsMuted = true };
            var updated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            shell.AudioDevices.SnapshotChanged += _ => updated.TrySetResult();
            monitor.Publish(devices.ToArray());
            await updated.Task;
            wait.SetResult();
            await row.FlushAsync();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Same(button, Mute());
            Assert.Same(button, FocusManager.GetFocusedElement(window));
            Assert.Equal(offset, scroll.VerticalOffset);
            Assert.Single(control.MuteRequests);
        }
        finally
        {
            wait.TrySetResult();
            window.Close();
            await Task.WhenAll(shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    [System.Runtime.InteropServices.DllImport("user32.dll", EntryPoint = "SendMessageW")]
    private static extern nint SendTestMessage(nint handle, int message, nint wParam, nint lParam);

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern nint SetCapture(nint handle);

    [Fact]
    public Task SliderCapturesClampsAndReleasesOnMouseUpLossDisableAndClose() => OnDispatcher(async dispatcher =>
    {
        var slider = new Slider { Maximum = 100, IsSnapToTickEnabled = true, Width = 250 };
        VolumeWheel.SetEnabled(slider, true);
        var window = new Window { Content = slider, ShowActivated = false, Opacity = 0,
            Width = 300, Height = 100, ShowInTaskbar = false };
        try
        {
            window.Show();
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            var track = Assert.IsType<Track>(slider.Template.FindName("PART_Track", slider));
            void Begin()
            {
                // Initialize WPF's mouse source on this STA without moving the system pointer.
                var handle = new System.Windows.Interop.WindowInteropHelper(window).Handle;
                SetCapture(handle);
                SendTestMessage(handle, 0x0200, 0, (30 << 16) | 150);
                Assert.True(VolumeWheel.BeginDrag(slider, track, track.ActualWidth / 2),
                    $"visible={slider.IsVisible} enabled={slider.IsEnabled} source={Mouse.PrimaryDevice.ActiveSource} captured={Mouse.Captured} active={window.IsActive}");
                Assert.Same(slider, Mouse.Captured);
                Assert.Equal(50d, slider.Value);
            }
            Begin();
            VolumeWheel.SetPosition(slider, track, -32);
            Assert.Equal(0d, slider.Value);
            VolumeWheel.SetPosition(slider, track, 500);
            Assert.Equal(100d, slider.Value);
            slider.RaiseEvent(new MouseButtonEventArgs(Mouse.PrimaryDevice, 0, MouseButton.Left)
                { RoutedEvent = Mouse.PreviewMouseUpEvent });
            Assert.False(slider.IsMouseCaptured);
            Begin();
            slider.ReleaseMouseCapture();
            Begin();
            slider.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(slider), 0, Key.Escape)
                { RoutedEvent = Keyboard.PreviewKeyDownEvent });
            Assert.False(slider.IsMouseCaptured);
            Begin();
            slider.IsEnabled = false;
            Assert.False(slider.IsMouseCaptured);
            slider.IsEnabled = true;
            Begin();
            window.Close();
            Assert.False(slider.IsMouseCaptured);
        }
        finally { if (window.IsLoaded) window.Close(); }
    });
}
