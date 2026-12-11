using System.Windows;
using AudioControl.Audio;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        var directory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AudioControl");
        var log = new LocalErrorLog(System.IO.Path.Combine(directory, "logs"));
        DispatcherUnhandledException += (_, args) => log.Write("ui.unhandled", args.Exception);
        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception error)
                log.Write("process.unhandled", error);
        };

        IPreferencesStore store = new JsonPreferencesStore(directory, log);
        var monitor = new AudioDeviceMonitor(log.Write);
        var control = new AudioEndpointController(monitor, log.Write);
        var defaultControl = new DefaultAudioDeviceController(log.Write);
        var sessionMonitor = new AudioSessionMonitor(new WindowsAudioProcessResolver(), log.Write);
        var routingAccess = RoutingEnrollment.Resolve(
            e.Args.Contains("--disable-routing", StringComparer.Ordinal) ||
                Environment.GetEnvironmentVariable(RoutingEnrollment.DisableVariable) == "1",
            e.Args.Contains("--validate-routing", StringComparer.Ordinal), RoutingEnrollment.NormalWritesApproved);
        var routing = routingAccess == RoutingAccess.Disabled ? null :
            new RoutingProcessClient(routingAccess == RoutingAccess.Experimental);
        var processCatalog = new ProcessLoopbackCatalog((uint)Environment.ProcessId);
        var duplication = new DuplicationEngine(e.Args.Contains("--validate-duplication", StringComparer.Ordinal),
            processCatalog, new WindowsProcessLoopbackGuard());
        var shell = new ShellViewModel(store, ApplyTheme, monitor, control, defaultControl, sessionMonitor, log.Write,
            Dispatcher, routing, duplication, processCatalog);
        var window = new MainWindow { DataContext = shell };
        MainWindow = window;

        var closing = false;
        async void CloseWindow(object? sender, System.ComponentModel.CancelEventArgs args)
        {
            args.Cancel = true;
            if (closing)
                return;

            closing = true;
            // Let WPF finish dispatching Closing before calling Close again.
            await System.Windows.Threading.Dispatcher.Yield();
            window.IsEnabled = false;
            try { await Task.WhenAll(shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Duplication.CloseAsync()); }
            catch (Exception error) { log.Write("audio.close", error); }
            finally
            {
                window.Closing -= CloseWindow;
                window.Close();
            }
        }

        window.Closing += CloseWindow;
        void SyncMixerVisibility() => shell.SetWindowVisible(!closing && window.IsVisible && window.WindowState != WindowState.Minimized);
        window.IsVisibleChanged += (_, _) => SyncMixerVisibility();
        window.StateChanged += (_, _) => SyncMixerVisibility();
        shell.Mixer.Start();
        shell.AudioDevices.Start();
        window.Show();
    }

    private void ApplyTheme(AppTheme theme)
    {
        Resources.MergedDictionaries[0] = new ResourceDictionary
        {
            Source = new Uri($"Themes/{theme}.xaml", UriKind.Relative)
        };
    }
}
