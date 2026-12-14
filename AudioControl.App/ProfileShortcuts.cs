using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace AudioControl.App;

internal readonly record struct ProfileShortcut(uint Modifiers, uint Key)
{
    public static bool TryParse(string text, out ProfileShortcut shortcut)
    {
        shortcut = default;
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        if (parts.Length < 2)
            return false;

        uint modifiers = 0;
        foreach (var part in parts[..^1])
        {
            uint modifier = part.ToUpperInvariant() switch { "ALT" => 1, "CTRL" => 2, "SHIFT" => 4, _ => 0 };
            if (modifier == 0 || (modifiers & modifier) != 0)
                return false;
            modifiers |= modifier;
        }

        var name = parts[^1].ToUpperInvariant();
        uint key = name switch
        {
            [>= 'A' and <= 'Z'] or [>= '0' and <= '9'] => name[0],
            ['F', >= '1' and <= '9'] => (uint)(0x70 + name[1] - '1'),
            "F10" => 0x79,
            "F11" => 0x7A,
            _ => 0
        };
        if (key == 0 || (modifiers & 3) == 0)
            return false;
        shortcut = new(modifiers, key);
        return true;
    }
}

internal interface IProfileShortcuts
{
    bool Register(Guid profile, ProfileShortcut shortcut);
    void Unregister(Guid profile, ProfileShortcut shortcut);
}

internal sealed class WindowsProfileShortcuts : IProfileShortcuts, IDisposable
{
    private readonly HwndSource source;
    private readonly Action<Guid> apply;
    private readonly Dictionary<int, (Guid Profile, ProfileShortcut Shortcut)> bindings = [];
    private int nextId;

    public WindowsProfileShortcuts(HwndSource source, Action<Guid> apply)
    {
        this.source = source;
        this.apply = apply;
        source.AddHook(Receive);
    }

    public bool Register(Guid profile, ProfileShortcut shortcut)
    {
        if (bindings.Values.Any(value => value.Shortcut == shortcut) || (shortcut.Key != 0x1B && nextId >= 0xBFFF))
            return false;
        // Reserve zero for Escape so opening the overlay does not exhaust registration IDs.
        var id = shortcut.Key == 0x1B ? 0 : ++nextId;
        if (!RegisterHotKey(source.Handle, id, shortcut.Modifiers | 0x4000, shortcut.Key))
            return false;
        bindings.Add(id, (profile, shortcut));
        return true;
    }

    public void Unregister(Guid profile, ProfileShortcut shortcut)
    {
        foreach (var binding in bindings)
        {
            if (binding.Value != (profile, shortcut))
                continue;
            _ = UnregisterHotKey(source.Handle, binding.Key);
            bindings.Remove(binding.Key);
            break;
        }
    }

    private nint Receive(nint window, int message, nint wParam, nint lParam, ref bool handled)
    {
        if (message == 0x0312 && bindings.TryGetValue((int)wParam, out var binding))
        {
            handled = true;
            var id = (int)wParam;
            _ = source.Dispatcher.InvokeAsync(() =>
            {
                if (bindings.ContainsKey(id))
                    apply(binding.Profile);
            });
        }
        return 0;
    }

    public void Dispose()
    {
        foreach (var id in bindings.Keys)
            _ = UnregisterHotKey(source.Handle, id);
        bindings.Clear();
        source.RemoveHook(Receive);
    }

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(nint window, int id, uint modifiers, uint key);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(nint window, int id);
}
