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
            var mixerHost = Assert.IsType<ContentControl>(window.FindName("MixerHost"));
            Assert.Null(FindControl<MixerView>(mixerHost));
            Assert.Null(FindControl<MicrophoneView>(content));
            Assert.Null(FindControl<DuplicationView>(content));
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
            Assert.Same(shell.Mixer, Assert.IsType<MixerView>(FindControl<MixerView>(mixerHost)).DataContext);
            var group = Assert.Single(shell.Mixer.Groups);
            Assert.Equal(23, group.SliderValue);
            shell.Personalization.Search = "desk";
            await Layout();
            Assert.True(shell.ShowHome && shell.ShowMixer);
            Assert.Empty(shell.Mixer.Groups);
            var search = Assert.IsType<TextBox>(window.FindName("SearchBox"));
            Assert.True(search.Focusable && search.IsTabStop);
            Assert.Equal(shell.Personalization.SearchLabel, System.Windows.Automation.AutomationProperties.GetName(search));
            var escape = Assert.Single(window.InputBindings.OfType<KeyBinding>(), binding => binding.Key == Key.Escape);
            Assert.Same(shell.ClearSearch, escape.Command);
            escape.Command.Execute(null);
            Assert.Empty(shell.Personalization.Search);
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
            Assert.True(shell.NormalContent && shell.ShowProfiles);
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
    public Task DeferredToolsLoadOnDemandWithoutStartingAudio() => OnDispatcher(async dispatcher =>
    {
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher);
        var window = new MainWindow { DataContext = shell };
        try
        {
            var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
            shell.UseDeveloper.Execute(null);
            foreach (var command in new[] { shell.OpenMicrophone, shell.OpenDuplication, shell.OpenProfiles, shell.OpenSettings })
            {
                command.Execute(null);
                await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                root.Measure(new Size(580, 400));
                root.Arrange(new Rect(0, 0, 580, 400));
                root.UpdateLayout();
                if (shell.ShowMicrophone)
                    Assert.Same(shell.Microphone, Assert.IsType<MicrophoneView>(FindControl<MicrophoneView>(root)).DataContext);
                if (shell.ShowDuplication)
                    Assert.Same(shell.Duplication, Assert.IsType<DuplicationView>(FindControl<DuplicationView>(root)).DataContext);
            }
            Assert.False(shell.Microphone.ShowActivity || shell.Duplication.IsActive);
            Assert.Contains("perfiles", shell.Profiles.SelectionStatus);
            shell.UseEnglish.Execute(null);
            Assert.Contains("profiles", shell.Profiles.SelectionStatus);
        }
        finally
        {
            window.Close();
            await Task.WhenAll(shell.Profiles.CloseAsync(), shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(),
                shell.Duplication.CloseAsync(), shell.Microphone.CloseAsync());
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
                var host = Assert.IsType<ContentControl>(window.FindName("MixerHost"));
                Assert.IsType<MixerView>(host.ContentTemplate.LoadContent());
            }
            finally { window.Close(); }
            return Task.CompletedTask;
        });
}
