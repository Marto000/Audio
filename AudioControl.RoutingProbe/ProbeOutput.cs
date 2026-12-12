using System.Text.Json;

namespace AudioControl.RoutingProbe;

internal static class ProbeOutput
{
    public static void Write(TextWriter output, ProbeReport report, bool verbose)
    {
        if (!verbose)
        {
            foreach (var group in report.Observations.GroupBy(item => (item.Kind, item.Role, item.State, item.Effective, item.HResult, item.EndpointState)))
            {
                var item = group.Key;
                var hresult = item.HResult is int code ? $" HRESULT={Format(code)}" : "";
                output.WriteLine($"Kind={item.Kind} Role={item.Role?.ToString() ?? "-"} " +
                    $"Policy={item.State} Effective={item.Effective}{hresult} Count={group.Count()} EndpointState={item.EndpointState?.ToString() ?? "-"}");
            }
            return;
        }

        foreach (var candidate in report.Candidates)
        {
            var target = candidate.Target;
            var metadata = target.Details is null ? "Unavailable" : target.ReportedPidOnly ? "ReportedPidOnly" : "VerifiedProcess";
            var decision = candidate.Observations.FirstOrDefault(item => item.Role is null)?.State.ToString() ?? "-";
            var reportedKind = target.Details?.Package is not null ? "Packaged" :
                target.Details?.Aumid is not null ? "Aumid" : "-";
            output.WriteLine($"PID={(target.Pid == 0 ? "-" : target.Pid)} Kind={target.Kind} ReportedProcessKind={reportedKind} " +
                $"Process={Quote(target.Details?.Name)} Package={Quote(target.Details?.Package)} AUMID={Quote(target.Details?.Aumid)} " +
                $"Metadata={metadata} Reason={target.Reason} Decision={decision} ProcessHRESULT={Format(target.ProcessHResult)} " +
                $"ActiveOutputs={JsonSerializer.Serialize(candidate.ActiveOutputs)}");

            foreach (var role in Enum.GetValues<RoutingRole>())
            {
                var item = candidate.Observations.FirstOrDefault(observation => observation.Role == role);
                var label = item?.State == PolicyState.Default ? "RoleDefaultOutput" : "ConfiguredOutput";
                output.WriteLine($"  Role={role} Policy={item?.State.ToString() ?? "NotQueried"} " +
                    $"{label}={Quote(item?.ConfiguredOutput)} Effective={item?.Effective.ToString() ?? "NotCompared"} " +
                    $"HRESULT={Format(item?.HResult)} EndpointState={item?.EndpointState?.ToString() ?? "-"}");
            }
        }
    }

    private static string Quote(string? value) => value is null ? "-" : JsonSerializer.Serialize(value);
    private static string Format(int? value) => value is int code ? $"0x{code:X8}" : "-";
}
