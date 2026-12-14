using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using AudioControl.Core;

namespace AudioControl.App;

internal static class WindowLayout
{
    private const int DisplayChange = 0x007E;
    private const int SettingChange = 0x001A;
    private const int SetWorkArea = 0x002F;

    internal static void Attach(Window window, WindowPlacement? placement, Action<WindowPlacement> save)
    {
        if (placement is not { Width: > 0, Height: > 0, Dpi: >= 48 and <= 960 })
            placement = null;
        if (placement != null)
            window.WindowStartupLocation = WindowStartupLocation.Manual;

        window.SourceInitialized += (_, _) =>
        {
            var handle = new WindowInteropHelper(window).Handle;
            var normal = placement;
            var maximized = placement?.Maximized ?? false;

            void Remember()
            {
                if (window.WindowState != WindowState.Normal || IsZoomed(handle) || IsIconic(handle))
                    return;
                if (GetWindowRect(handle, out var rect) && rect.Right > rect.Left && rect.Bottom > rect.Top)
                    normal = new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, GetDpiForWindow(handle));
            }

            void Recover()
            {
                if (window.WindowState != WindowState.Normal || !window.IsLoaded)
                    return;
                Remember();
                if (normal != null)
                    Place(window, handle, normal);
            }

            HwndSource.FromHwnd(handle)?.AddHook((nint hwnd, int message, nint wParam, nint lParam, ref bool handled) =>
            {
                if (message == DisplayChange || message == SettingChange && wParam == SetWorkArea)
                    window.Dispatcher.InvokeAsync(Recover);
                return 0;
            });
            window.Loaded += (_, _) =>
            {
                if (placement != null)
                    Place(window, handle, placement);
                else
                    Recover();
                Remember();
                if (maximized)
                    window.WindowState = WindowState.Maximized;
                window.SizeChanged += (_, _) => Remember();
                window.LocationChanged += (_, _) => Remember();
                window.IsVisibleChanged += (_, _) =>
                {
                    if (window.IsVisible)
                        Recover();
                };
                window.StateChanged += (_, _) =>
                {
                    if (window.WindowState != WindowState.Minimized)
                        maximized = window.WindowState == WindowState.Maximized;
                    if (window.WindowState == WindowState.Normal)
                        window.Dispatcher.InvokeAsync(Recover);
                };
            };
            window.Closing += (_, _) =>
            {
                Remember();
                if (normal != null)
                    save(normal with { Maximized = maximized });
            };
        };
    }

    internal static void EnsureVisible(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        if (window.WindowState == WindowState.Normal && handle != 0 && GetWindowRect(handle, out var rect) &&
            rect.Right > rect.Left && rect.Bottom > rect.Top)
            Place(window, handle, new(rect.Left, rect.Top, rect.Right - rect.Left, rect.Bottom - rect.Top, GetDpiForWindow(handle)));
    }

    internal static void Resize(Window window, double width, double height)
    {
        window.WindowState = WindowState.Normal;
        var handle = new WindowInteropHelper(window).Handle;
        if (handle != 0 && GetWindowRect(handle, out var rect))
        {
            var dpi = GetDpiForWindow(handle);
            Place(window, handle, new(rect.Left, rect.Top, Pixels(width, dpi), Pixels(height, dpi), dpi));
        }
        else
        {
            window.Width = width;
            window.Height = height;
        }
    }

    internal static void PositionGaming(Window window, nint foreground, GamingCorner corner)
    {
        if (!GetWindowRect(foreground, out var rect)) rect = default;
        var monitor = MonitorFromRect(ref rect, 2);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info)) return;
        var handle = new WindowInteropHelper(window).EnsureHandle();
        if (GetDpiForMonitor(monitor, 0, out var dpi, out _) != 0 || dpi <= 0)
            dpi = GetDpiForWindow(handle);
        var area = info.Work;
        var target = GamingBounds(corner, area.Left, area.Top, area.Right, area.Bottom, dpi);
        SetWindowPos(handle, 0, target.X, target.Y, target.Width, target.Height, 0x0004 | 0x0010);
    }

    internal static WindowPlacement GamingBounds(GamingCorner corner, int left, int top, int right, int bottom, int dpi)
    {
        var margin = Pixels(14, dpi);
        var width = Math.Min(Pixels(362, dpi), right - left);
        var height = Math.Min(Pixels(456, dpi), bottom - top);
        var x = corner is GamingCorner.TopRight or GamingCorner.BottomRight ? right - width - margin : left + margin;
        var y = corner is GamingCorner.BottomLeft or GamingCorner.BottomRight ? bottom - height - margin : top + margin;
        return new(Math.Clamp(x, left, right - width), Math.Clamp(y, top, bottom - height), width, height, dpi);
    }

    private static int Pixels(double size, int dpi) => (int)Math.Ceiling(size * dpi / 96d);

    private static void Place(Window window, nint handle, WindowPlacement placement)
    {
        var rect = new NativeRect
        {
            Left = placement.X, Top = placement.Y,
            Right = (int)Math.Min(int.MaxValue, (long)placement.X + placement.Width),
            Bottom = (int)Math.Min(int.MaxValue, (long)placement.Y + placement.Height)
        };
        var monitor = MonitorFromRect(ref rect, 2); // MONITOR_DEFAULTTONEAREST
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfoW(monitor, ref info))
            return;

        var work = info.Work;
        if (GetDpiForMonitor(monitor, 0, out var dpi, out _) != 0 || dpi <= 0)
            dpi = GetDpiForWindow(handle);
        var target = Fit(placement, work.Left, work.Top, work.Right, work.Bottom, dpi, window.MinWidth, window.MinHeight);
        const int noZOrderOrActivation = 0x0004 | 0x0010;
        SetWindowPos(handle, 0, target.X, target.Y, target.Width, target.Height, noZOrderOrActivation);
    }

    internal static WindowPlacement Fit(WindowPlacement saved, int left, int top, int right, int bottom, int dpi,
        double minimumWidth, double minimumHeight)
    {
        int Scale(int value, double minimum, int available) =>
            (int)Math.Min(available, Math.Max(Pixels(minimum, dpi), Math.Round((double)value * dpi / saved.Dpi)));

        var width = Scale(saved.Width, minimumWidth, right - left);
        var height = Scale(saved.Height, minimumHeight, bottom - top);
        return new(Math.Clamp(saved.X, left, right - width), Math.Clamp(saved.Y, top, bottom - height),
            width, height, dpi, saved.Maximized);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left, Top, Right, Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo { public int Size; public NativeRect Bounds, Work; public int Flags; }

    [DllImport("user32.dll")] private static extern bool GetWindowRect(nint hwnd, out NativeRect rect);
    [DllImport("user32.dll")] private static extern bool IsIconic(nint hwnd);
    [DllImport("user32.dll")] private static extern bool IsZoomed(nint hwnd);
    [DllImport("user32.dll")] private static extern int GetDpiForWindow(nint hwnd);
    [DllImport("user32.dll")] private static extern nint MonitorFromRect(ref NativeRect rect, int flags);
    [DllImport("user32.dll")] private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);
    [DllImport("shcore.dll")] private static extern int GetDpiForMonitor(nint monitor, int type, out int x, out int y);
    [DllImport("user32.dll")] private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y, int width, int height, int flags);
}
