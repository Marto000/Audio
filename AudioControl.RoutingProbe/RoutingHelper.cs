using System.Runtime.InteropServices;
using System.Text.Json;
using AudioControl.Core;

namespace AudioControl.RoutingProbe;

internal static class RoutingHelper
{
    internal static async Task<int> RunAsync(bool trial)
    {
        using var lifetime = new CancellationTokenSource(TimeSpan.FromSeconds(7));
        try
        {
            var request = await RoutingWire.ReadAsync<RoutingRequest>(Console.In, lifetime.Token).ConfigureAwait(false);
            if (request is null)
                return 2;

            // Activation, synchronous native calls and disposal stay on one MTA thread.
            var result = await Task.Run(() => Execute(request, trial, lifetime.Token), lifetime.Token).ConfigureAwait(false);
            await RoutingWire.WriteAsync(Console.Out, result, lifetime.Token).ConfigureAwait(false);
            return 0;
        }
        catch (Exception error) when (error is JsonException or IOException or InvalidOperationException or
            OperationCanceledException or COMException or DllNotFoundException or EntryPointNotFoundException)
        {
            return 2;
        }
    }

    private static RoutingResult Execute(RoutingRequest request, bool trial, CancellationToken token)
    {
        if (Environment.GetEnvironmentVariable(RoutingEnrollment.DisableVariable) == "1")
            return new(RoutingStatus.Disabled);

        static void IgnoreReadError(string operation, Exception error) { }
        RoutingInventory ReadInventory() =>
            new ProbeInventory(IgnoreReadError, verbose: true).CaptureAsync(token).GetAwaiter().GetResult();

        bool ActiveOutput(string id)
        {
            var snapshot = ProbeInventory.ReadDevicesAsync(IgnoreReadError, token).GetAwaiter().GetResult();
            return snapshot.Devices.Any(device => device.Id == id && device.Direction == AudioDirection.Output &&
                device.State == AudioDeviceState.Active);
        }

        var revision = WindowsRoutingPolicySession.ReadUpdateRevision();
        var operation = new RoutingTransaction(
            () => WindowsRoutingPolicySession.Open(true, revision, requestWrite: trial),
            ReadInventory, ProbeInventory.ReadLifetime, ActiveOutput);
        var result = operation.Run(request, trial);
        return result.Status == RoutingStatus.Incompatible &&
            (RuntimeInformation.OSArchitecture != Architecture.X64 ||
             !WindowsRoutingPolicySession.IsQueryBuild(Environment.OSVersion.Version.Build, revision, RuntimeInformation.ProcessArchitecture))
                ? result with { Reason = RoutingReason.UnsupportedWindows } : result;
    }
}
