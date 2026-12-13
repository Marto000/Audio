// Included only in a temporary build by medir-escritorio.ps1.
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows;

namespace AudioControl.App;

internal static class DesktopSample
{
    [StructLayout(LayoutKind.Sequential)]
    private struct Io { public ulong Reads, Writes, Others, ReadBytes, WriteBytes, OtherBytes; }

    [DllImport("kernel32.dll")]
    private static extern bool GetProcessIoCounters(nint process, out Io counters);

    [DllImport("user32.dll")]
    private static extern uint GetGuiResources(nint process, uint flags);

    public static void Attach(Window window, ShellViewModel shell)
    {
        window.ShowActivated = false;
        window.ShowInTaskbar = false;
        window.ContentRendered += Sample;
        async void Sample(object? sender, EventArgs args)
        {
            window.ContentRendered -= Sample;
            window.IsEnabled = false;
            using var process = Process.GetCurrentProcess();
            var startup = DateTime.UtcNow - process.StartTime.ToUniversalTime();
            Console.WriteLine(FormattableString.Invariant(
                $"startup={startup.TotalMilliseconds:F1} ms logical={Environment.ProcessorCount} managed={GC.GetTotalAllocatedBytes()} B"));
            await Measure("Home");
            shell.OpenMixer.Execute(null);
            await Measure("Mixer");
            if (Environment.GetEnvironmentVariable("AUDIOCONTROL_NAVIGATION") is "1" or "collect")
            {
                for (int batch = 1; batch <= 4; batch++)
                {
                    for (int cycle = 0; cycle < 25; cycle++)
                    {
                        foreach (var command in new[] { shell.OpenHome, shell.OpenProfiles, shell.OpenSettings, shell.OpenMixer })
                        {
                            command.Execute(null);
                            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.ApplicationIdle);
                        }
                    }
                    await Measure($"Navigation{batch}");
                    // Diagnostic pass only, after the timing window in the disposable instrumented copy.
                    if (Environment.GetEnvironmentVariable("AUDIOCONTROL_NAVIGATION") == "collect")
                    {
                        GC.Collect();
                        GC.WaitForPendingFinalizers();
                        GC.Collect();
                    }
                    var gc = GC.GetGCMemoryInfo();
                    Console.WriteLine(FormattableString.Invariant(
                        $"cycles={batch * 25} managedBytes={GC.GetTotalMemory(false)} committedGC={gc.TotalCommittedBytes} gen2={GC.CollectionCount(2)} GDI={GetGuiResources(process.Handle, 0)} USER={GetGuiResources(process.Handle, 1)}"));
                }
            }
            window.WindowState = WindowState.Minimized;
            await Measure("Minimized");
            window.Hide();
            await Measure("Hidden");
            if (int.TryParse(Environment.GetEnvironmentVariable("AUDIOCONTROL_IDLE_MINUTES"), out var minutes))
                for (int i = 1; i <= minutes; i++)
                    await Measure($"Idle{i}", 60000);
            window.Close();

            async Task Measure(string name, int duration = 5000)
            {
                if (duration == 5000)
                    await Task.Delay(2500);
                process.Refresh();
                var cpu = process.TotalProcessorTime;
                var allocated = GC.GetTotalAllocatedBytes(true);
                if (!GetProcessIoCounters(process.Handle, out var before))
                    throw new InvalidOperationException();
                var start = Stopwatch.GetTimestamp();
                await Task.Delay(duration);
                var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                if (!GetProcessIoCounters(process.Handle, out var after))
                    throw new InvalidOperationException();
                process.Refresh();
                var used = (process.TotalProcessorTime - cpu).TotalMilliseconds;
                var delta = GC.GetTotalAllocatedBytes(true) - allocated;
                Console.WriteLine(FormattableString.Invariant(
                    $"{name} ms={elapsed:F0} CPUms={used:F2} CPU%={100 * used / elapsed / Environment.ProcessorCount:F3} privateMiB={process.PrivateMemorySize64 / 1048576d:F2} residentMiB={process.WorkingSet64 / 1048576d:F2} threads={process.Threads.Count} handles={process.HandleCount} read={after.ReadBytes-before.ReadBytes} write={after.WriteBytes-before.WriteBytes} allocated={delta} sessions={shell.Mixer.Inventory?.Sessions.Count}"));
            }
        }
    }
}
