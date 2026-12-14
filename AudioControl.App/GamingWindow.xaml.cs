using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal partial class GamingWindow : Window
{
    private static readonly ProfileShortcut Escape = new(0, 0x1B);
    private readonly ShellViewModel shell;
    private readonly IProfileShortcuts keys;
    private readonly GamingApplications apps;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(200) };
    private readonly bool standalone;
    private bool tracking, activationRejected;
    internal event Action? ActivationFailed;
    private long keyboardEditUntil;
    private nint previous;
    private readonly GamingDesktop desktop;
    private (uint Process, uint Thread) previousOwner;
    private int session;
    internal event Action? ReturnFailed;
    internal Task FocusRecovery { get; private set; } = Task.CompletedTask;
    private bool open, shuttingDown, escapeRegistered;

    internal GamingWindow(ShellViewModel shell, IProfileShortcuts keys, bool standalone = false, GamingDesktop? desktop = null)
    {
        this.desktop = desktop ?? new();
        this.shell = shell;
        this.keys = keys;
        apps = new(shell.Mixer, shell.Translate);
        InitializeComponent();
        this.standalone = standalone;
        if (standalone)
        {
            AllowsTransparency = false;
            WindowStyle = WindowStyle.SingleBorderWindow;
            ResizeMode = ResizeMode.CanMinimize;
            ShowInTaskbar = true;
            Topmost = false;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            StateChanged += (_, _) => TrackApps(open && WindowState != WindowState.Minimized);
        }
        timer.Tick += Tick;
        PreviewKeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape)
            {
                if (e.OriginalSource is Slider)
                    keyboardEditUntil = Environment.TickCount64 + 600;
                return;
            }
            e.Handled = true;
            Dismiss();
        };
        Closing += (_, e) =>
        {
            if (shuttingDown) return;
            e.Cancel = true;
            Dispatcher.InvokeAsync(Dismiss);
        };
        Deactivated += (_, _) => { if (open && !standalone) Dismiss(false); };
    }

    internal void Toggle()
    {
        if (open) { Dismiss(); return; }
        session++;
        previous = desktop.Foreground;
        // Only a window observed in normal use may be unminimized on return.
        previousOwner = previous != 0 && !desktop.Minimized(previous) ? desktop.VisibleOwner(previous) : default;
        if (standalone)
            WindowState = WindowState.Normal;
        else
        {
            WindowLayout.PositionGaming(this, previous, shell.Corner);
            Opacity = shell.OverlayOpacity;
        }
        DataContext = shell;
        PanelScroll.ScrollToTop();
        Applications.ItemsSource = apps.Items;
        Profile.SelectedItem = shell.Profiles.Selected;
        open = true;
        activationRejected = false;
        try
        {
            escapeRegistered = !standalone && keys.Register(shell.EscapeId, Escape);
            EscapeNotice.Text = standalone || escapeRegistered ? "" : shell.Translate("GamingEscapeBusy");
            EscapeNotice.Visibility = standalone || escapeRegistered ? Visibility.Collapsed : Visibility.Visible;
            if (!standalone && previous != 0 && desktop.Foreground != previous)
            {
                Dismiss(false);
                return;
            }
            Show();
            if (!open) return;
            if (!standalone) WindowLayout.PositionGaming(this, previous, shell.Corner);
            // Never compete with an Alt+Tab or infer failure from fullscreen geometry.
            if (previous != 0 && desktop.Foreground == previous && PreviousAvailable())
                activationRejected = !Activate();
            if (!open) return;
            if (IsActive) CloseButton.Focus();
            TrackApps(WindowState != WindowState.Minimized);
        }
        catch
        {
            Dismiss(false);
            throw;
        }
    }

    private void TrackApps(bool enabled)
    {
        if (enabled == tracking) return;
        tracking = enabled;
        if (enabled)
        {
            RefreshApps();
            shell.Mixer.InventoryChanged += apps.Rebuild;
            shell.Mixer.MeterSample += Sample;
            shell.Personalization.AppearanceChanged += RefreshApps;
            shell.SetGamingVisible(true);
            Sample(shell.Mixer.Peaks);
            timer.Start();
        }
        else
        {
            timer.Stop();
            shell.Mixer.InventoryChanged -= apps.Rebuild;
            shell.Mixer.MeterSample -= Sample;
            shell.Personalization.AppearanceChanged -= RefreshApps;
            shell.SetGamingVisible(false);
            apps.Clear();
        }
    }

    private void RefreshApps() => apps.Rebuild(shell.Mixer.Inventory);
    private void Sample(IReadOnlyDictionary<AudioSessionKey, int> values) => apps.Sample(values, Environment.TickCount64);

    private void Tick(object? sender, EventArgs e)
    {
        if (!open || !tracking) return;
        if (!standalone)
        {
            var current = desktop.Foreground;
            if (current != 0 && current != previous && current != new WindowInteropHelper(this).Handle)
            {
                Dismiss(false);
                return;
            }
            if (ShouldFallback(activationRejected, IsActive, previous, current) && PreviousAvailable())
            {
                Dismiss(false);
                if (desktop.Foreground == previous) ActivationFailed?.Invoke();
                return;
            }
            activationRejected = false;
        }
        // The monitor coalesces identical samples, including sustained tones.
        Sample(shell.Mixer.Peaks);
        if (Environment.TickCount64 >= keyboardEditUntil && !IsMouseCaptureWithin &&
            !(IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed))
            apps.Expire(Environment.TickCount64);
    }

    // Only an explicit refusal with the original foreground unchanged warrants a second window.
    internal static bool ShouldFallback(bool rejected, bool active, nint original, nint current) =>
        rejected && !active && original != 0 && current == original;

    internal void Dismiss() => Dismiss(true);

    private void Dismiss(bool restore)
    {
        if (!open) return;
        open = false;
        if (escapeRegistered) keys.Unregister(shell.EscapeId, Escape);
        Profile.IsDropDownOpen = false;
        if (IsMouseCaptureWithin) Mouse.Capture(null);
        TrackApps(false);
        Applications.ItemsSource = null;
        DataContext = null;
        if (restore && !standalone && PreviousOwned() &&
            desktop.Foreground == new WindowInteropHelper(this).Handle)
            FocusRecovery = ReturnToPreviousAsync(session);
        else
            Hide();
    }

    private bool PreviousOwned() =>
        previousOwner is (> 0, > 0) && desktop.VisibleOwner(previous) == previousOwner;

    private bool PreviousAvailable() => PreviousOwned() && !desktop.Minimized(previous);

    private async Task ReturnToPreviousAsync(int closingSession)
    {
        var panel = new WindowInteropHelper(this).Handle;
        // Some fullscreen games minimize on deactivation. Request display without
        // queuing a future activation on the game's thread after a possible Alt+Tab.
        if (desktop.Minimized(previous) && desktop.Foreground == panel && desktop.ShowWithoutActivation(previous))
        {
            for (var i = 0; i < 4 && desktop.Minimized(previous); i++)
            {
                await Task.Delay(30);
                if (shuttingDown || closingSession != session) return;
                if (!PreviousOwned() || desktop.Foreground != panel) break;
            }
        }

        // Make at most one foreground request, while the panel still owns it.
        var minimized = desktop.Minimized(previous);
        var attempt = PreviousOwned() && desktop.Foreground == panel;
        var accepted = attempt && !minimized && desktop.Activate(previous);
        Hide();
        if (!attempt) return;

        // A successful API result alone cannot confirm the final foreground after Hide.
        await Task.Delay(150);
        if (shuttingDown || closingSession != session || !PreviousOwned()) return;
        var current = desktop.Foreground;
        if (current == previous && !desktop.Minimized(previous)) return;
        if (!accepted || current == 0 || current == panel || current == previous ||
            desktop.VisibleOwner(current).Process == Environment.ProcessId)
            ReturnFailed?.Invoke();
    }

    internal void Shutdown()
    {
        shuttingDown = true;
        Dismiss(false);
        Close();
    }

    private void CollapseChoices(object sender, RoutedEventArgs e)
    {
        if (sender is ItemsControl { Parent: Expander selector })
            selector.IsExpanded = false;
    }

    private void ClosePanel(object sender, RoutedEventArgs e) => Dismiss();
    private void SelectProfile(object sender, SelectionChangedEventArgs e) =>
        ApplyButton.IsEnabled = Profile.SelectedItem is AudioProfile;
    private void ApplyProfile(object sender, RoutedEventArgs e)
    {
        if (Profile.SelectedItem is AudioProfile profile) shell.Profiles.StartApply(profile.Id);
    }

}

// Isolate foreground decisions from the real desktop in regression tests.
internal class GamingDesktop
{
    internal virtual nint Foreground => GetForegroundWindow();
    internal virtual bool Minimized(nint window) => IsIconic(window);
    internal virtual bool Activate(nint window) => SetForegroundWindow(window);
    internal virtual bool ShowWithoutActivation(nint window) => ShowWindowAsync(window, 4); // SW_SHOWNOACTIVATE

    internal virtual (uint Process, uint Thread) VisibleOwner(nint window)
    {
        if (window == 0 || !IsWindowVisible(window)) return default;
        var thread = GetWindowThreadProcessId(window, out var process);
        return (process, thread);
    }

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool ShowWindowAsync(nint window, int command);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
}
