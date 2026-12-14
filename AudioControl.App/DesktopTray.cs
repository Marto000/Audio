using System.ComponentModel;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Interop;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class DesktopTray : IDisposable
{
    private const int CallbackMessage = 0x8051;
    private const uint Add = 0;
    private const uint Delete = 2;
    private const uint Modify = 1;
    private const uint SetVersion = 4;
    private readonly HwndSource source;
    private readonly Window window;
    private readonly ShellViewModel shell;
    private readonly ContextMenu menu = new() { Placement = PlacementMode.MousePoint };
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private NotificationIcon data;
    private (string File, int Size) iconSettings;
    private bool available;

    public DesktopTray(HwndSource source, Window window, ShellViewModel shell)
    {
        this.source = source;
        this.window = window;
        this.shell = shell;
        iconSettings = CurrentIcon();
        data = new NotificationIcon
        {
            Size = (uint)Marshal.SizeOf<NotificationIcon>(),
            Window = source.Handle,
            Id = 1,
            Flags = 0x87, // Message, icon, tooltip and standard tooltip with version 4.
            Callback = CallbackMessage,
            Icon = LoadTrayIcon(iconSettings),
            Tip = "AudioControl",
            Info = "",
            InfoTitle = "",
            Version = 4
        };
        if (data.Icon == 0 || !Register())
        {
            if (data.Icon != 0)
                DestroyIcon(data.Icon);
            throw new Win32Exception("Could not register the notification icon.");
        }

        menu.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        menu.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        source.AddHook(Receive);
    }

    internal static string IconFile(bool lightTaskbar) => lightTaskbar ? "bandeja-oscura.ico" : "bandeja-clara.ico";

    private static (string File, int Size) CurrentIcon() =>
        (IconFile(ThemeManager.LightTaskbar), GetSystemMetricsForDpi(49, GetDpiForSystem())); // SM_CXSMICON

    private static nint LoadTrayIcon((string File, int Size) icon)
    {
        const uint imageIcon = 1, loadFromFile = 0x10;
        nint Load(string name) => LoadImage(0, Path.Combine(AppContext.BaseDirectory, "Branding", name),
            imageIcon, icon.Size, icon.Size, loadFromFile);

        var handle = Load(icon.File);
        return handle != 0 ? handle : Load("principal.ico");
    }

    private void UpdateIcon()
    {
        var next = CurrentIcon();
        if (next == iconSettings)
            return;

        var replacement = LoadTrayIcon(next);
        if (replacement == 0)
            return;

        var previous = data.Icon;
        data.Icon = replacement;
        if (available && !ShellNotifyIcon(Modify, ref data))
        {
            data.Icon = previous;
            DestroyIcon(replacement);
            return;
        }

        iconSettings = next;
        DestroyIcon(previous);
    }

    public void Hide()
    {
        // Explorer may have lost the icon. Never hide without a working way back.
        available = ShellNotifyIcon(Modify, ref data) || Register();
        if (available)
            window.Hide();
        else
            shell.SetTray(null);
    }

    internal void NotifyGamingReturn()
    {
        if (!available) return;
        var notice = data;
        notice.Flags = 0x10; // NIF_INFO
        notice.InfoTitle = shell.GamingTitle;
        notice.Info = shell.Translate("GamingReturn");
        notice.InfoFlags = 0x10; // NIIF_NOSOUND
        ShellNotifyIcon(Modify, ref notice);
    }

    private bool Register()
    {
        if (!ShellNotifyIcon(Add, ref data))
            return false;
        if (ShellNotifyIcon(SetVersion, ref data))
            return available = true;
        ShellNotifyIcon(Delete, ref data);
        return false;
    }

    private nint Receive(nint hwnd, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (taskbarCreated != 0 && message == taskbarCreated)
        {
            available = false;
            UpdateIcon();
            if (!Register() && !window.IsVisible)
                ShowWindow();
            shell.SetTray(available ? Hide : null);
        }
        else if (message is 0x001A or 0x0015 or 0x031A or 0x007E or 0x02E0)
        {
            // Settings, system colors, theme, display or DPI changed.
            UpdateIcon();
        }
        else if (message == CallbackMessage)
        {
            handled = true;
            var notification = (int)(lParam & 0xFFFF);
            if (notification == 0x007B) // WM_CONTEXTMENU
                OpenMenu();
            else if (IsActivation(notification))
                ShowWindow();
        }
        return 0;
    }

    // WM_LBUTTONUP, WM_LBUTTONDBLCLK, NIN_SELECT and NIN_KEYSELECT.
    internal static bool IsActivation(int notification) => notification is 0x0202 or 0x0203 or 0x0400 or 0x0401;

    private void OpenMenu()
    {
        menu.Items.Clear();
        menu.Items.Add(CreateItem(shell.TrayShowLabel, ShowWindow));
        var profiles = new MenuItem { Header = shell.ProfilesLabel };
        foreach (var profile in shell.Profiles.Profiles.Where(AudioProfileService.IsCompatible))
            profiles.Items.Add(CreateItem(profile.Name.Replace("_", "__"), () =>
            {
                ShowWindow();
                shell.OpenProfiles.Execute(null);
                shell.Profiles.Selected = profile;
                shell.Profiles.StartApply(profile.Id);
            }));
        profiles.IsEnabled = profiles.Items.Count > 0 && !shell.Profiles.Busy;
        menu.Items.Add(profiles);
        menu.Items.Add(CreateItem(shell.TrayExitLabel, window.Close));
        SetForegroundWindow(source.Handle);
        menu.IsOpen = true;
        menu.Focus();
    }

    private static MenuItem CreateItem(string label, Action action)
    {
        var item = new MenuItem { Header = label };
        item.Click += (_, _) => action();
        return item;
    }

    private void ShowWindow()
    {
        menu.IsOpen = false;
        if (!window.IsVisible)
            window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        WindowLayout.EnsureVisible(window);
        SetForegroundWindow(source.Handle);
        window.Activate();
        window.Focus();
    }

    public void Dispose()
    {
        menu.IsOpen = false;
        source.RemoveHook(Receive);
        if (available)
            ShellNotifyIcon(Delete, ref data);
        available = false;
        if (data.Icon != 0)
        {
            DestroyIcon(data.Icon);
            data.Icon = 0;
        }
    }

    [DllImport("user32.dll")]
    private static extern int GetSystemMetricsForDpi(int index, uint dpi);

    [DllImport("user32.dll")]
    private static extern uint GetDpiForSystem();

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(nint icon);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotificationIcon
    {
        public uint Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint Callback;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)] public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", ExactSpelling = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(uint message, ref NotificationIcon data);

    [DllImport("user32.dll", EntryPoint = "LoadImageW", ExactSpelling = true, CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
