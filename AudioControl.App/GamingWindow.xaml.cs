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
    private long keyboardEditUntil;
    private nint previous;
    private uint previousProcess;
    private bool open, shuttingDown, escapeRegistered;

    internal GamingWindow(ShellViewModel shell, IProfileShortcuts keys)
    {
        this.shell = shell;
        this.keys = keys;
        apps = new(shell.Mixer, shell.Translate);
        InitializeComponent();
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
        Deactivated += (_, _) => { if (open) Dismiss(false); };
    }

    internal void Toggle()
    {
        if (open) { Dismiss(); return; }
        previous = GetForegroundWindow();
        GetWindowThreadProcessId(previous, out previousProcess);
        WindowLayout.PositionGaming(this, previous, shell.Corner);
        Opacity = shell.OverlayOpacity;
        DataContext = shell;
        PanelScroll.ScrollToTop();
        Applications.ItemsSource = apps.Items;
        Profile.SelectedItem = shell.Profiles.Selected;
        RefreshApps();
        shell.Mixer.InventoryChanged += apps.Rebuild;
        shell.Mixer.MeterSample += Sample;
        shell.Personalization.AppearanceChanged += RefreshApps;
        shell.SetGamingVisible(true);
        Sample(shell.Mixer.Peaks);
        open = true;
        try
        {
            escapeRegistered = keys.Register(shell.EscapeId, Escape);
            EscapeNotice.Text = escapeRegistered ? "" : shell.Translate("GamingEscapeBusy");
            EscapeNotice.Visibility = escapeRegistered ? Visibility.Collapsed : Visibility.Visible;
            Show();
            WindowLayout.PositionGaming(this, previous, shell.Corner);
            timer.Start();
        }
        catch
        {
            Dismiss(false);
            throw;
        }
    }

    private void RefreshApps() => apps.Rebuild(shell.Mixer.Inventory);
    private void Sample(IReadOnlyDictionary<AudioSessionKey, int> values) => apps.Sample(values, Environment.TickCount64);

    private void Tick(object? sender, EventArgs e)
    {
        var current = GetForegroundWindow();
        if (current != 0 && current != previous && current != new WindowInteropHelper(this).Handle)
        {
            Dismiss(false);
            return;
        }
        // The monitor coalesces identical samples, including sustained tones.
        Sample(shell.Mixer.Peaks);
        if (Environment.TickCount64 >= keyboardEditUntil && !IsMouseCaptureWithin &&
            !(IsMouseOver && Mouse.LeftButton == MouseButtonState.Pressed))
            apps.Expire(Environment.TickCount64);
    }

    internal void Dismiss() => Dismiss(true);

    private void Dismiss(bool restore)
    {
        if (!open) return;
        open = false;
        timer.Stop();
        if (escapeRegistered) keys.Unregister(shell.EscapeId, Escape);
        shell.Mixer.InventoryChanged -= apps.Rebuild;
        shell.Mixer.MeterSample -= Sample;
        shell.Personalization.AppearanceChanged -= RefreshApps;
        shell.SetGamingVisible(false);
        Profile.IsDropDownOpen = false;
        if (IsMouseCaptureWithin) Mouse.Capture(null);
        Applications.ItemsSource = null;
        apps.Clear();
        DataContext = null;
        // Never bring a game forward after the user has switched to a different application.
        if (restore && previous != 0 && previousProcess != 0 && IsWindowVisible(previous) && !IsIconic(previous) &&
            GetWindowThreadProcessId(previous, out var process) != 0 && process == previousProcess &&
            GetForegroundWindow() == new WindowInteropHelper(this).Handle)
            SetForegroundWindow(previous);
        Hide();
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

    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(nint window);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint window);
}
