using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AudioControl.App;
using static AudioControl.Tests.MixerControlViewModelTests;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public Task BoundNavigationSearchAndFormatChangesNeverWriteAudio() => OnDispatcher(async dispatcher =>
    {
        var devices = new FakeMonitor();
        var control = new FakeControl();
        var defaults = new FakeDefaults();
        var sessions = new MixerService(Controllable("music"));
        var store = new FakePreferences { Current = new(MaximumVolume: 12) };
        var shell = new ShellViewModel(store, _ => { }, devices, control, defaults, sessions, Rethrow, dispatcher);
        var window = new MainWindow { DataContext = shell };
        shell.AudioDevices.Start();
        shell.Mixer.Start();
        shell.SetWindowVisible(true);
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            devices.Publish(Output);
            var row = await ready;
            var content = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
            async Task Layout()
            {
                await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                content.Measure(new Size(650, 540));
                content.Arrange(new Rect(0, 0, 650, 540));
                content.UpdateLayout();
            }

            await Layout();
            shell.UseDeveloper.Execute(null);
            shell.OpenDiagnostics.Execute(null);
            await Layout();
            Assert.True(shell.ShowDiagnostics);
            shell.UseBasic.Execute(null);
            Assert.True(shell.ShowSettings);
            shell.OpenHome.Execute(null);
            shell.Personalization.Device(Output.Id).Alias = "Desk";
            shell.Professional = true;
            shell.OpenMixer.Execute(null);
            await Layout();
            var group = Assert.Single(shell.Mixer.Groups);
            Assert.Equal(23, group.SliderValue);
            shell.Personalization.Search = "desk";
            await Layout();
            Assert.True(shell.ShowHome && shell.ShowMixer);
            Assert.Empty(shell.Mixer.Groups);
            shell.OpenSettings.Execute(null);
            shell.UseEnglish.Execute(null);
            await Layout();
            Assert.Equal("Find devices and applications", shell.Personalization.SearchLabel);
            shell.CompactMode.Execute(null);
            shell.OpenProfiles.Execute(null);
            await Layout();
            shell.UltraMode.Execute(null);
            await Layout();
            shell.OpenProfiles.Execute(null);
            Assert.True(shell.Compact && shell.ShowProfiles);
            shell.FullMode.Execute(null);
            shell.ResetAppearance.Execute(null);
            await Layout();
            await row.FlushAsync();
            shell.Mixer.CommitDraft();
            Assert.Equal(60, row.SliderValue);
            Assert.Equal(12, store.Current.MaximumVolume);
            Assert.Empty(control.Writes);
            Assert.Empty(control.MuteRequests);
            Assert.Empty(defaults.Writes);
            Assert.Empty(sessions.Operations);
        }
        finally
        {
            window.Close();
            await Task.WhenAll(shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    [Fact]
    public Task WheelNeedsControlAndHoverAndHonorsTheBoundPolicy() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl();
        var policy = new AudioControl.Core.VolumePolicy(false, 61);
        var row = new AudioEndpointRowViewModel(Output, Details, control, key => key, Rethrow, dispatcher,
            volumePolicy: () => policy);
        try
        {
            var template = Assert.IsType<DataTemplate>(new DevicesView().FindResource("ActiveDeviceCard"));
            var root = Assert.IsAssignableFrom<FrameworkElement>(template.LoadContent());
            root.DataContext = row;
            var slider = Assert.IsType<Slider>(FindControl<Slider>(root));
            await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            Assert.True(VolumeWheel.GetEnabled(slider));
            Assert.False(VolumeWheel.TryAdjust(slider, ModifierKeys.None, true, 120));
            Assert.False(VolumeWheel.TryAdjust(slider, ModifierKeys.Control, false, 120));
            await row.FlushAsync();
            Assert.Empty(control.Writes);
            Assert.True(VolumeWheel.TryAdjust(slider, ModifierKeys.Control, true, 120));
            await row.FlushAsync();
            Assert.Equal(61, Assert.Single(control.Writes));
            policy = new(true, 61);
            row.RefreshVolumePolicy();
            Assert.False(VolumeWheel.TryAdjust(slider, ModifierKeys.Control, true, -120));
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task ShellLoadsSharedTemplatesWithoutOpeningAnAudioSession() =>
        OnDispatcher(_ =>
        {
            var window = new MainWindow();
            try
            {
                var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
                root.Measure(new Size(620, 520));
                root.Arrange(new Rect(0, 0, 620, 520));
                Assert.IsType<Style>(window.FindResource("Navigation"));
                Assert.IsType<TextBox>(window.FindName("SearchBox"));
                Assert.IsType<MixerView>(window.FindName("MixerScreen"));
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });
}
