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
        return key?.GetValue(ValueName) is string;
    }

    public void SetEnabled(bool enabled)
    {
        if (!enabled)
        {
            using var existing = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
            existing?.DeleteValue(ValueName, throwOnMissingValue: false);
            return;
        }
        if (executable is null || !Path.GetFileName(executable).Equals("AudioControl.App.exe", StringComparison.OrdinalIgnoreCase) ||
            executable.Length > 258 || !File.Exists(executable))
            throw new InvalidOperationException("The AudioControl app host is required.");

        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, $"\"{executable}\"", RegistryValueKind.String);
    }
}
