using System.Runtime.InteropServices;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public Task MicrophoneModesAndProfileCommandsFollowValidationAndRemainPassive() => OnDispatcher(async dispatcher =>
    {
        var engine = new MicrophoneEngine(true);
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher, microphone: engine);
        var view = new MicrophoneView { DataContext = shell.Microphone };
        var host = new System.Windows.Window { Content = view, DataContext = shell };
        try
        {
            await dispatcher.InvokeAsync(() => { }, System.Windows.Threading.DispatcherPriority.ApplicationIdle);
            var effects = Assert.IsType<System.Windows.Controls.Expander>(view.FindName("AdvancedEffects"));
            var details = Assert.IsType<System.Windows.Controls.Expander>(view.FindName("TechnicalDetails"));
            Assert.True(shell.Basic && shell.ShowAdvancedTools);
            Assert.True(shell.Profiles.ShowProcessing);
            Assert.Equal(System.Windows.Visibility.Collapsed, effects.Visibility);
            var isolation = Assert.IsType<System.Windows.Controls.CheckBox>(view.FindName("VoiceIsolation"));
            var strength = Assert.IsType<System.Windows.Controls.Slider>(view.FindName("IsolationStrength"));
            Assert.Contains("experimental", shell.Microphone.IsolationLabel);
            isolation.IsChecked = true;
            Assert.True(engine.ProcessingSettings.VoiceIsolationEnabled);
            shell.UseProfessional.Execute(null);
            strength.Value = 65;
            Assert.Equal(0.65, engine.ProcessingSettings.VoiceIsolationIntensity);
            shell.Microphone.Effects[1].Enabled = true;
            Assert.False(shell.Microphone.IsolationEnabled);
            Assert.False(isolation.IsChecked);
            isolation.IsChecked = true;
            Assert.False(shell.Microphone.Effects[1].Enabled);
            Assert.Equal(System.Windows.Visibility.Visible, effects.Visibility);
            Assert.Equal(System.Windows.Visibility.Collapsed, details.Visibility);
            shell.Microphone.Effects[0].Enabled = true;
            shell.Microphone.Effects[0].Parameters[0].Value = 120;
            Assert.Equal(120, engine.ProcessingSettings.HighPassHz);
            shell.CompactMode.Execute(null);
            shell.UseDeveloper.Execute(null);
            Assert.Equal(System.Windows.Visibility.Visible, details.Visibility);
            Assert.Contains("Ventana de audio", shell.Microphone.Details);
            shell.UseEnglish.Execute(null);
            Assert.Contains("Audio window", shell.Microphone.Details);
            Assert.Contains("voice isolation", shell.Microphone.IsolationLabel);
            Assert.Contains("65%", shell.Microphone.IsolationLevel);
            Assert.Equal("High-pass filter", shell.Microphone.Effects[0].Label);
            shell.UltraMode.Execute(null);
            shell.UseBasic.Execute(null);
            shell.Microphone.ResetEffects.Execute(null);
            Assert.False(engine.ProcessingSettings.HasEffects);
            Assert.Equal(MicrophoneState.Idle, engine.Snapshot.State);
        }
        finally
        {
            host.Close();
            await Task.WhenAll(shell.Microphone.CloseAsync(), shell.Mixer.StopAsync(),
                shell.AudioDevices.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    [Fact]
    public Task DeveloperDiagnosticsAreExplicitReadOnlyAndClearedOnExit() => OnDispatcher(async dispatcher =>
    {
        var devices = new FakeMonitor();
        var control = new FakeControl();
        var defaults = new FakeDefaults();
        var preferences = new FakePreferences { Current = new(Professional: true) };
        var inspected = new List<string>();
        var shell = new ShellViewModel(preferences, _ => { }, devices, control, defaults, new FakeSessionMonitor(),
            Rethrow, dispatcher, inspect: id =>
            {
                inspected.Add(id);
                return id == Output.Id ? new(96000, 6, 32, 24, "PCM", 10, 3) : throw new COMException("private", -1);
            });
        shell.AudioDevices.Start();
        try
        {
            var ready = WaitForFeaturedAsync(shell.AudioDevices);
            devices.Publish(Output, Output with { Id = "missing", State = AudioDeviceState.Disconnected },
                Output with { Id = "error" });
            await ready;
            Assert.True(shell.ProfessionalOnly);
            Assert.False(shell.OpenDiagnostics.CanExecute(null));
            await shell.Diagnostics.ReadAsync();
            Assert.Empty(inspected);
            var allowed = shell.ShowExperimentalTools;
            shell.UseDeveloper.Execute(null);
            Assert.True(shell.Professional && shell.Developer && preferences.Current.Developer);
            Assert.Equal(allowed, shell.ShowExperimentalTools);
            Assert.True(shell.OpenDiagnostics.CanExecute(null));
            await shell.Diagnostics.ReadAsync();
            Assert.Equal(["render", "error"], inspected);
            var text = shell.Diagnostics.Text;
            Assert.Contains("96000 Hz", text);
            Assert.Contains("6 canales", text);
            Assert.Contains("No disponible", text);
            Assert.Contains("HRESULT 0xFFFFFFFF", text);
            Assert.DoesNotContain("private", text);
            Assert.Contains("Latencia estimada", text);
            Assert.True(shell.Diagnostics.Copy.CanExecute(null));
            shell.UseEnglish.Execute(null);
            await shell.Diagnostics.ReadAsync();
            Assert.Contains("6 channels", shell.Diagnostics.Text);
            shell.UseBasic.Execute(null);
            Assert.Empty(shell.Diagnostics.Text);
            Assert.False(shell.Diagnostics.Copy.CanExecute(null));
            Assert.False(shell.ShowAdvancedTools);
            Assert.Empty(control.Writes);
            Assert.Empty(control.MuteRequests);
            Assert.Empty(defaults.Writes);
        }
        finally
        {
            await Task.WhenAll(shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    [Fact]
    public void MultichannelFormatIsReportedWithoutDuplicationRestrictions()
    {
        var bytes = new byte[40];
        BitConverter.GetBytes((ushort)0xfffe).CopyTo(bytes, 0);
        BitConverter.GetBytes((ushort)6).CopyTo(bytes, 2);
        BitConverter.GetBytes(96000).CopyTo(bytes, 4);
        BitConverter.GetBytes((ushort)32).CopyTo(bytes, 14);
        BitConverter.GetBytes((ushort)22).CopyTo(bytes, 16);
        BitConverter.GetBytes((ushort)24).CopyTo(bytes, 18);
        new Guid("00000001-0000-0010-8000-00AA00389B71").ToByteArray().CopyTo(bytes, 24);
        var pin = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            Assert.Equal(new EndpointDiagnostics(96000, 6, 32, 24, "PCM"), EndpointInspector.Parse(pin.AddrOfPinnedObject()));
            bytes[16] = 0;
            Assert.Null(EndpointInspector.Parse(pin.AddrOfPinnedObject()).Encoding);
        }
        finally { pin.Free(); }
    }

    [Theory]
    [InlineData(0x0202, true)]
    [InlineData(0x0203, true)]
    [InlineData(0x0400, true)]
    [InlineData(0x0401, true)]
    [InlineData(0x007B, false)]
    [InlineData(0x0200, false)]
    public void TrayRespondsToClicksAndKeyboardWithoutRestoringOnHover(int message, bool expected) =>
        Assert.Equal(expected, DesktopTray.IsActivation(message));
}
