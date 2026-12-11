using System.ComponentModel;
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
    private const uint SetFocus = 3;
    private const uint SetVersion = 4;
    private readonly HwndSource source;
    private readonly Window window;
    private readonly ShellViewModel shell;
    private readonly ContextMenu menu = new() { Placement = PlacementMode.MousePoint };
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");
    private NotificationIcon data;
    private bool available;

    public DesktopTray(HwndSource source, Window window, ShellViewModel shell)
    {
        this.source = source;
        this.window = window;
        this.shell = shell;
        data = new NotificationIcon
        {
            Size = (uint)Marshal.SizeOf<NotificationIcon>(),
            Window = source.Handle,
            Id = 1,
            Flags = 0x87, // Message, icon, tooltip and standard tooltip with version 4.
            Callback = CallbackMessage,
            Icon = LoadIcon(0, 32512), // Shared application icon.
            Tip = "AudioControl",
            Info = "",
            InfoTitle = "",
            Version = 4
        };
        if (data.Icon == 0 || !Register())
            throw new Win32Exception("Could not register the notification icon.");

        menu.SetResourceReference(Control.BackgroundProperty, "SurfaceBrush");
        menu.SetResourceReference(Control.ForegroundProperty, "TextBrush");
        menu.Closed += (_, _) => ShellNotifyIcon(SetFocus, ref data);
        source.AddHook(Receive);
    }

    public void Hide()
    {
        if (available)
            window.Hide();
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
            if (!Register() && !window.IsVisible)
                ShowWindow();
        }
        else if (message == CallbackMessage)
        {
            handled = true;
            switch ((int)lParam & 0xFFFF)
            {
                case 0x007B: // WM_CONTEXTMENU
                    OpenMenu();
                    break;
                case 0x0400: // NIN_SELECT
                case 0x0401: // NIN_KEYSELECT
                    ShowWindow();
                    break;
            }
        }
        return 0;
    }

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
        window.Show();
        if (window.WindowState == WindowState.Minimized)
            window.WindowState = WindowState.Normal;
        window.Activate();
    }

    public void Dispose()
    {
        menu.IsOpen = false;
        source.RemoveHook(Receive);
        if (available)
            ShellNotifyIcon(Delete, ref data);
        available = false;
    }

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

    [DllImport("user32.dll", EntryPoint = "LoadIconW", ExactSpelling = true)]
    private static extern nint LoadIcon(nint instance, nint resource);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessage(string message);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(nint hwnd);
}
