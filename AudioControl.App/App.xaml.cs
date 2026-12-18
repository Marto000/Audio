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

    internal static bool ValidationDistribution
    {
        get
        {
#if AUDIOCONTROL_VALIDATION
            return true;
#else
            return false;
#endif
        }
    }

    internal static bool EchoAvailable { get; } = ValidationDistribution &&
        System.IO.File.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "F13", "ac_aec3.dll"));

    internal static bool NeuralAvailable { get; } = ValidationDistribution &&
        System.IO.Directory.Exists(System.IO.Path.Combine(AppContext.BaseDirectory, "F12"));

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        if (e.Args is ["--version"])
        {
            Console.WriteLine(System.Diagnostics.FileVersionInfo.GetVersionInfo(typeof(App).Assembly.Location).ProductVersion);
            Shutdown();
            return;
        }

#if AUDIOCONTROL_VALIDATION
        if (e.Args is ["--f13-worker"])
        {
            try { EchoNative.Start(); Shutdown(0); }
            catch (Exception) { Shutdown(1); }
            return;
        }
        if (e.Args is ["--f12-worker"])
        {
            try { DeepFilterNative.Start(); Shutdown(0); }
            catch (Exception) { Shutdown(1); }
            return;
        }
#endif
        var features = ResolveStartupFeatures(e.Args);
        if (e.Args.Contains("--verify-public-distribution", StringComparer.Ordinal))
        {
            Shutdown(PublicDistribution && features == (RoutingAccess.Disabled, false, false) ? 0 : 1);
            return;
        }

        if (e.Args.Contains("--verify-validation-distribution", StringComparer.Ordinal))
        {
            var expectedRouting = Environment.GetEnvironmentVariable(RoutingEnrollment.DisableVariable) == "1"
                ? RoutingAccess.Disabled : RoutingAccess.Experimental;
            Shutdown(ValidationDistribution && ResolveStartupFeatures([]) == (RoutingAccess.Disabled, false, false) &&
                features == (expectedRouting, true, true) &&
                ResolveStartupFeatures(["--validate-experimental", "--disable-routing", "--disable-microphone",
                    "--disable-duplication"]) == (RoutingAccess.Disabled, false, false) ? 0 : 1);
            return;
        }

        var directory = System.IO.Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ValidationDistribution ? "AudioControl.Validation" : "AudioControl");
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
        var processCatalog = features.Duplication ? new ProcessLoopbackCatalog((uint)Environment.ProcessId) : null;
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
        var microphone = microphoneEnabled ? new MicrophoneEngine(true, NeuralAvailable, EchoAvailable,
            ShowVirtualMicrophoneSimulation(e.Args, PublicDistribution, ValidationDistribution),
            ShowVirtualMicrophoneDriver(e.Args, PublicDistribution)) : null;
        var shell = new ShellViewModel(store, ApplyTheme, monitor, control, defaultControl, sessionMonitor, log.Write,
            Dispatcher, routing, duplication, processCatalog, microphone, EndpointInspector.Read);
        void PowerModeChanged(object sender, PowerModeChangedEventArgs args)
        {
            if (args.Mode is not (PowerModes.Suspend or PowerModes.Resume))
                return;
            var suspended = args.Mode == PowerModes.Suspend;
            microphone?.SetSuspended(suspended);
            _ = Dispatcher.InvokeAsync(shell.Microphone.UpdateSimulationAvailability);
            if (duplication?.IsEnabled == true)
            {
                duplication.SetSuspended(suspended);
                _ = Dispatcher.InvokeAsync(shell.Duplication.Refresh);
            }
        }

        void SessionChanged(object sender, SessionSwitchEventArgs args)
        {
            if (args.Reason is SessionSwitchReason.SessionLock or SessionSwitchReason.SessionLogoff or
                SessionSwitchReason.ConsoleDisconnect or SessionSwitchReason.RemoteDisconnect)
                microphone?.SetSimulationSessionLocked(true);
            else if (args.Reason is SessionSwitchReason.SessionUnlock or SessionSwitchReason.ConsoleConnect)
                microphone?.SetSimulationSessionLocked(false);
            _ = Dispatcher.InvokeAsync(() =>
            {
                shell.Microphone.Refresh();
                shell.Microphone.UpdateSimulationAvailability();
            });
        }

        var sessionSubscribed = false;
        if (microphone?.SimulationAvailable == true || microphone?.DriverAvailable == true)
        {
            try
            {
                SystemEvents.SessionSwitch += SessionChanged;
                sessionSubscribed = true;
            }
            catch (Exception error) when (error is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                microphone.SetSimulationSessionLocked(true);
                log.Write("microphone.session-notifications", error);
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
        var closing = false;
        WindowsProfileShortcuts? profileShortcuts = null;
        DesktopTray? tray = null;
        GamingWindow? gaming = null, audioWindow = null;

        void RequestGaming(bool standalone, bool toggle)
        {
            if (closing || profileShortcuts is null) return;
            if (audioWindow is { IsVisible: true })
            {
                if (toggle && audioWindow.WindowState != WindowState.Minimized)
                    audioWindow.Dismiss();
                else
                {
                    audioWindow.WindowState = WindowState.Normal;
                    audioWindow.Activate();
                }
                return;
            }
            if (standalone)
            {
                gaming?.Dismiss();
                audioWindow ??= new GamingWindow(shell, profileShortcuts, standalone: true);
                audioWindow.Toggle();
                return;
            }
            if (gaming is null)
            {
                gaming = new GamingWindow(shell, profileShortcuts);
                gaming.ActivationFailed += () => RequestGaming(standalone: true, toggle: false);
                gaming.ReturnFailed += () => tray?.NotifyGamingReturn();
            }
            gaming.Toggle();
        }

        if (source is not null)
        {
            profileShortcuts = new WindowsProfileShortcuts(source, id =>
            {
                if (closing) return;
                if (id == shell.EscapeId)
                    gaming?.Dismiss();
                else if (!shell.HandleGamingShortcut(id))
                    shell.Profiles.StartApply(id);
            });
            shell.Profiles.AttachShortcuts(profileShortcuts);
            shell.GamingRequested += RequestGaming;
            shell.AttachGaming(profileShortcuts);
            try { tray = new DesktopTray(source, window, shell); }
            catch (Exception error) when (error is InvalidOperationException or System.Runtime.InteropServices.ExternalException)
            {
                log.Write("tray.initialize", error);
            }
        }
        if (ValidationDistribution)
            shell.SetTray(tray is null ? null : tray.Hide);
        else
            shell.AttachDesktop(new WindowsStartupRegistration(), tray is null ? null : tray.Hide);

        async void CloseWindow(object? sender, System.ComponentModel.CancelEventArgs args)
        {
            args.Cancel = true;
            if (closing)
                return;

            closing = true;
            shell.GamingRequested -= RequestGaming;
            gaming?.Shutdown();
            audioWindow?.Shutdown();
            sessionMonitor.ConfigureNewSessions(false, default);
            shell.SetWindowVisible(false);
            if (window.Content is UIElement content)
                content.IsEnabled = false;
            shell.Diagnostics.Clear();
            // Let WPF finish dispatching Closing before calling Close again.
            await System.Windows.Threading.Dispatcher.Yield();
            if (microphone?.Snapshot.ResourcesInUse == true)
                shell.OpenMicrophone.Execute(null);
            else if (duplication?.Snapshot.ResourcesInUse == true)
                shell.OpenDuplication.Execute(null);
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
                if (sessionSubscribed)
                {
                    try { SystemEvents.SessionSwitch -= SessionChanged; }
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
        return SelectFeatures(args, PublicDistribution, ValidationDistribution,
            Environment.GetEnvironmentVariable(RoutingEnrollment.DisableVariable) == "1");
    }

    internal static (RoutingAccess Routing, bool Duplication, bool Microphone) SelectFeatures(
        string[] args, bool isPublic, bool validation, bool routingDisabled)
    {
        if (isPublic)
            return (RoutingAccess.Disabled, false, false);

        bool Has(string option) => args.Contains(option, StringComparer.Ordinal);
        var all = validation && Has("--validate-experimental");
        var trial = all || Has("--validate-routing");
        var routing = RoutingEnrollment.Resolve(routingDisabled || Has("--disable-routing") || (validation && !trial),
            trial, RoutingEnrollment.NormalWritesApproved);
        return (routing, !Has("--disable-duplication") && (all || Has("--validate-duplication")),
            !Has("--disable-microphone") && (all || MicrophoneEngine.ValidationRequested(args)));
    }

    internal static bool ShowVirtualMicrophoneSimulation(IEnumerable<string> args, bool isPublic, bool validation) =>
        !isPublic && !validation && args.Contains("--validate-virtual-microphone", StringComparer.Ordinal);

    internal static bool ShowVirtualMicrophoneDriver(IEnumerable<string> args, bool isPublic) =>
        !isPublic && args.Contains("--validate-virtual-driver", StringComparer.Ordinal);

    private void ApplyTheme(AppTheme theme) => ThemeManager.Apply(this, theme);
}
