using System.Diagnostics;

namespace AudioControl.App;

internal static class WindowsSoundSettings
{
    internal static void Open() => Open(startInfo =>
    {
        using var settings = Process.Start(startInfo);
    });

    internal static void Open(Action<ProcessStartInfo> launch) =>
        launch(new ProcessStartInfo("ms-settings:sound") { UseShellExecute = true });

    internal static void OpenVolumeMixer() => OpenVolumeMixer(startInfo =>
    {
        using var settings = Process.Start(startInfo);
    });

    internal static void OpenVolumeMixer(Action<ProcessStartInfo> launch) =>
        launch(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true });
}
