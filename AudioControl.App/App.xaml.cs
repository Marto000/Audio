using System.Threading.Channels;
using System.Windows;
using System.Windows.Interop;
using Microsoft.Win32;
using AudioControl.Audio;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.App;

public partial class App : Application
{
    internal static bool PublicDistribution
    {
        get
        {
#if AUDIOCONTROL_PUBLIC
            return true;
#else
            return false;
#endif
        }
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--version"])
        {
            Console.WriteLine(typeof(App).Assembly.GetName().Version!.ToString(3));
            Shutdown();
            return;
        }

        var features = ResolveStartupFeatures(e.Args);
        if (e.Args.Contains("--verify-public-distribution", StringComparer.Ordinal))
        {
            Shutdown(PublicDistribution && features == (RoutingAccess.Disabled, false, false) ? 0 : 1);
            return;
        }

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
        var routingAccess = features.Routing;
        var routing = routingAccess == RoutingAccess.Disabled ? null :
            new RoutingProcessClient(routingAccess == RoutingAccess.Experimental);
        var processCatalog = PublicDistribution ? null : new ProcessLoopbackCatalog((uint)Environment.ProcessId);
        var duplicationEnabled = features.Duplication;
        var diagnostics = !duplicationEnabled ? null : Channel.CreateBounded<DuplicationDiagnostic>(new BoundedChannelOptions(32)
        {
            SingleReader = true,
            FullMode = BoundedChannelFullMode.DropOldest
        });
        var duplication = processCatalog is null ? null :
            new DuplicationEngine(duplicationEnabled, processCatalog, new WindowsProcessLoopbackGuard(),
                diagnostics is null ? null : item => diagnostics.Writer.TryWrite(item));
        var diagnosticWriter = diagnostics is not null ? Task.Run(async () =>
        {
            await foreach (var item in diagnostics.Reader.ReadAllAsync())
                log.WriteDuplication(item);
        }) : Task.CompletedTask;
        var microphoneEnabled = features.Microphone;
        var microphone = microphoneEnabled ? new MicrophoneEngine(true) : null;
        var shell = new ShellViewModel(store, ApplyTheme, monitor, control, defaultControl, sessionMonitor, log.Write,
            Dispatcher, routing, duplication, processCatalog, microphone, EndpointInspector.Read);
        void PowerModeChanged(object sender, PowerModeChangedEventArgs args)
        {
            if (args.Mode is not (PowerModes.Suspend or PowerModes.Resume))
                return;
            var suspended = args.Mode == PowerModes.Suspend;
            microphone?.SetSuspended(suspended);
            if (duplication?.IsEnabled == true)
            {
                duplication.SetSuspended(suspended);
                _ = Dispatcher.InvokeAsync(shell.Duplication.Refresh);
            }
        }

        var powerSubscribed = false;
        if (duplicationEnabled || microphoneEnabled)
        {
            try
            {
                SystemEvents.PowerModeChanged += PowerModeChanged;
                powerSubscribed = true;
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                log.Write(duplicationEnabled ? "duplication.power-notifications" : "microphone.power-notifications", error);
                if (duplication?.IsEnabled == true)
                    shell.Duplication.DisableAfterPowerNotificationFailure();
                if (microphone is not null)
                {
                    microphone.DisableAfterPowerNotificationFailure();
                    shell.Microphone.Refresh();
                }
            }
            SessionEnding += (_, _) =>
            {
                _ = microphone?.CloseAsync();
                _ = duplication?.CloseAsync();
            };
        }
        var window = new MainWindow { DataContext = shell };
        MainWindow = window;
        WindowLayout.Attach(window, shell.Placement, shell.SavePlacement);
        shell.ResizeRequested += (width, height) => WindowLayout.Resize(window, width, height);
        var source = HwndSource.FromHwnd(new WindowInteropHelper(window).EnsureHandle());
        WindowsProfileShortcuts? profileShortcuts = null;
        DesktopTray? tray = null;

        if (source is not null)
        {
            profileShortcuts = new WindowsProfileShortcuts(source, shell.Profiles.StartApply);
            shell.Profiles.AttachShortcuts(profileShortcuts);
            try { tray = new DesktopTray(source, window, shell); }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                log.Write("tray.initialize", error);
            }
        }
        shell.AttachDesktop(new WindowsStartupRegistration(), tray is null ? null : tray.Hide);

        var closing = false;
        async void CloseWindow(object? sender, System.ComponentModel.CancelEventArgs args)
        {
            args.Cancel = true;
            if (closing)
                return;

            closing = true;
            shell.SetWindowVisible(false);
            shell.Diagnostics.Clear();
            // Let WPF finish dispatching Closing before calling Close again.
            await System.Windows.Threading.Dispatcher.Yield();
            if (microphone?.Snapshot.ResourcesInUse == true)
                shell.OpenMicrophone.Execute(null);
            else if (duplication?.Snapshot.ResourcesInUse == true)
                shell.OpenDuplication.Execute(null);
            if (window.Content is UIElement content)
                content.IsEnabled = false;

            void ReleaseDesktop(IDisposable? item)
            {
                try { item?.Dispose(); }
                catch (Exception error) { log.Write("desktop.close", error); }
            }

            ReleaseDesktop(profileShortcuts);
            ReleaseDesktop(tray);
            try
            {
                await Task.WhenAll(shell.Profiles.CloseAsync(), shell.Microphone.CloseAsync(), shell.Duplication.CloseAsync(),
                    shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync());
            }
            catch (Exception error) { log.Write("audio.close", error); }
            finally
            {
                if (powerSubscribed)
                {
                    try { SystemEvents.PowerModeChanged -= PowerModeChanged; }
                    catch (Exception error) { log.Write("desktop.close", error); }
                }
                diagnostics?.Writer.TryComplete();
                try { await diagnosticWriter; }
                catch (Exception error) { log.Write("duplication.diagnostics", error); }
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

    private static (RoutingAccess Routing, bool Duplication, bool Microphone) ResolveStartupFeatures(string[] args)
    {
        if (PublicDistribution)
            return (RoutingAccess.Disabled, false, false);

        var routing = RoutingEnrollment.Resolve(
            args.Contains("--disable-routing", StringComparer.Ordinal) ||
                Environment.GetEnvironmentVariable(RoutingEnrollment.DisableVariable) == "1",
            args.Contains("--validate-routing", StringComparer.Ordinal), RoutingEnrollment.NormalWritesApproved);
        return (routing, args.Contains("--validate-duplication", StringComparer.Ordinal),
            MicrophoneEngine.ValidationRequested(args));
    }

    private void ApplyTheme(AppTheme theme) => ThemeManager.Apply(this, theme);
}
