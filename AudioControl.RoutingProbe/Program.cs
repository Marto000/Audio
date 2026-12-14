using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.RoutingProbe;

if (args is ["--routing-ipc"] or ["--routing-ipc", "--trial"])
    return await RoutingHelper.RunAsync(args.Length == 2);

#if AUDIOCONTROL_VALIDATION
// The validation package ships only the isolated routing transport.
return 2;
#else
if (args is ["--open-settings"])
{
    try
    {
        RoutingSettings.Open();
        return 0;
    }
    catch (Exception error) when (error is Win32Exception or InvalidOperationException)
    {
        Console.Error.WriteLine($"settings.open HRESULT=0x{error.HResult:X8}");
        return 1;
    }
}

if (args is ["--inspect-virtual-microphone"] or ["--probe-virtual-microphone", ..])
    return VirtualMicrophoneProbe.Run(args, VirtualPairInventory.Read, new AudioControl.Audio.WindowsMicrophoneBackend(),
        new AudioControl.Audio.WindowsDuplicationBackend(), Console.Out);

var verbose = args is ["--query", "--verbose"];
if (args.Length != 0 && args is not ["--query"] && !verbose)
{
    Console.Error.WriteLine("AudioControl.RoutingProbe [--query [--verbose] | --open-settings | --inspect-virtual-microphone | --probe-virtual-microphone steam-4f --synthetic]");
    return 2;
}

if (Environment.GetEnvironmentVariable(AudioControl.Core.RoutingEnrollment.DisableVariable) == "1")
{
    Console.WriteLine("Routing=Disabled");
    return 0;
}

var query = verbose || args is ["--query"];
using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
var revision = WindowsRoutingPolicySession.ReadUpdateRevision();
var probe = new RoutingPolicyProbe(() => WindowsRoutingPolicySession.Open(query, revision), ProbeInventory.ReadLifetime);
try
{
    Console.WriteLine($"WindowsBuild={Environment.OSVersion.Version.Build}.{revision?.ToString() ?? "?"} " +
        $"Architecture={RuntimeInformation.ProcessArchitecture} Host={RuntimeInformation.OSArchitecture}");
    var result = probe.Run(query ? ReadInventory : null);
    Console.WriteLine($"Capability={result.Capability} WinRT=0x{result.InitializationResult:X8} Coverage={result.Coverage}");
    foreach (var attempt in result.Activations)
        Console.WriteLine($"Factory={attempt.Variant} HRESULT=0x{attempt.HResult:X8}");

    ProbeOutput.Write(Console.Out, result, verbose);
    return result.Capability == ProbeCapability.ActivationError ? 1 : 0;
}
catch (Exception error) when (error is OperationCanceledException or InvalidOperationException or
    COMException or DllNotFoundException or EntryPointNotFoundException or OverflowException)
{
    Console.Error.WriteLine($"routing.probe {error.GetType().Name} HRESULT=0x{error.HResult:X8}");
    return 1;
}

RoutingInventory ReadInventory()
{
    var capture = new ProbeInventory((operation, error) =>
        Console.Error.WriteLine($"{operation} HRESULT=0x{error.HResult:X8}"), verbose);
    var inventory = capture.CaptureAsync(timeout.Token).GetAwaiter().GetResult();
    Console.WriteLine($"Candidates={inventory.Candidates.Count} " +
        $"WithMultipleActiveEndpoints={inventory.Candidates.Count(candidate => candidate.ActiveEndpoints.Count > 1)} " +
        $"InventoryComplete={inventory.Complete}");
    return inventory;
}

namespace AudioControl.RoutingProbe
{
    internal static class RoutingSettings
    {
        public static void Open() => Open(start =>
        {
            using var settings = Process.Start(start);
        });

        internal static void Open(Action<ProcessStartInfo> launch) =>
            launch(new ProcessStartInfo("ms-settings:apps-volume") { UseShellExecute = true });
    }
}
#endif
