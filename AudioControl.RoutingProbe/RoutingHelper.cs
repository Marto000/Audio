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

        if (!RoutingTransaction.Valid(request))
            return new(RoutingStatus.Failed);
        var revision = WindowsRoutingPolicySession.ReadUpdateRevision();
        if (RuntimeInformation.OSArchitecture != Architecture.X64 ||
            !WindowsRoutingPolicySession.IsQueryBuild(Environment.OSVersion.Version.Build, revision, RuntimeInformation.ProcessArchitecture))
            return new(RoutingStatus.Incompatible, Reason: RoutingReason.UnsupportedWindows);

        using var process = ProbeProcess.Open(request.Target.ProcessId);
        if (process.IsInvalid)
            return new(RoutingStatus.IdentityChanged);

        static void IgnoreReadError(string operation, Exception error) { }
        RoutingInventory ReadInventory() =>
            new ProbeInventory(IgnoreReadError, verbose: true).CaptureAsync(token).GetAwaiter().GetResult();

        bool ActiveOutput(string id)
        {
            var snapshot = ProbeInventory.ReadDevicesAsync(IgnoreReadError, token).GetAwaiter().GetResult();
            return (snapshot.Issues & (AudioReadIssues.Unavailable | AudioReadIssues.PartialData)) == 0 &&
                RoutingEndpoint.Resolve(id, snapshot.Devices, true).State == RoutingEndpointState.Available;
        }

        var operation = new RoutingTransaction(
            () => WindowsRoutingPolicySession.Open(true, revision, requestWrite: trial),
            ReadInventory, _ => ProbeProcess.Read(process).Lifetime, ActiveOutput);
        return operation.Run(request, trial, token);
    }
}
