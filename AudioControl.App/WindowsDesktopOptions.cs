using System.IO;
using Microsoft.Win32;

namespace AudioControl.App;

internal interface IStartupRegistration
{
    bool IsEnabled();
    void SetEnabled(bool enabled);
}

internal sealed class WindowsStartupRegistration : IStartupRegistration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "AudioControl";
    private readonly string? executable = Environment.ProcessPath;

    public bool IsEnabled()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey);
        return HasOwnedEntry(key?.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames), executable);
    }

    internal static bool HasOwnedEntry(object? value, string? path)
    {
        if (value is null)
            return false;
        if (path is not null && value is string command &&
            string.Equals(command, $"\"{path}\"", StringComparison.OrdinalIgnoreCase))
            return true;
        throw new InvalidOperationException("Startup entry belongs to another installation.");
    }

    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            if (existing is not null && HasOwnedEntry(existing.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames), executable))
                existing.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }
        if (executable is null || !Path.GetFileName(executable).Equals("AudioControl.App.exe", StringComparison.OrdinalIgnoreCase) ||
            executable.Length > 258 || !File.Exists(executable))
            throw new InvalidOperationException("The AudioControl app host is required.");

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        if (HasOwnedEntry(key.GetValue(ValueName, null, RegistryValueOptions.DoNotExpandEnvironmentNames), executable))
            return;
        key.SetValue(ValueName, $"\"{executable}\"", RegistryValueKind.String);
    }
}
