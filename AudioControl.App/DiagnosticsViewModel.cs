using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class DiagnosticsViewModel : INotifyPropertyChanged
{
    private readonly Func<string, string> translate;
    private readonly Func<string, EndpointDiagnostics>? inspect;
    private readonly Func<AudioDeviceSnapshot?> devices;
    private readonly Func<AudioSessionInventory?> sessions;
    private readonly Func<IReadOnlyDictionary<AudioSessionKey, int>> peaks;
    private readonly DuplicationViewModel duplication;
    private readonly MicrophoneViewModel microphone;
    private readonly Func<bool> experimental;
    private readonly Func<bool> enabled;
    private int generation;
    private bool busy;

    public DiagnosticsViewModel(Func<string, string> translate, Func<string, EndpointDiagnostics>? inspect,
        Func<AudioDeviceSnapshot?> devices, Func<AudioSessionInventory?> sessions,
        Func<IReadOnlyDictionary<AudioSessionKey, int>> peaks, DuplicationViewModel duplication,
        MicrophoneViewModel microphone, Func<bool> experimental, Func<bool> enabled)
    {
        this.translate = translate;
        this.inspect = inspect;
        this.devices = devices;
        this.sessions = sessions;
        this.peaks = peaks;
        this.duplication = duplication;
        this.microphone = microphone;
        this.experimental = experimental;
        this.enabled = enabled;
        Refresh = new UiCommand(async () => await ReadAsync(), () => enabled() && !busy);
        Copy = new UiCommand(CopyReport, () => enabled() && !busy && Text.Length > 0);
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public UiCommand Refresh { get; }
    public UiCommand Copy { get; }
    public string RefreshLabel => translate("DiagnosticsRefresh");
    public string CopyLabel => translate("DiagnosticsCopy");
    public string Label => translate("DiagnosticsLabel");
    public string Text { get; private set; } = "";
    public string Status { get; private set; } = "";
    private string Missing => translate("DuplicationClockUnavailable");

    public void Clear()
    {
        generation++;
        Text = Status = "";
        Changed();
    }

    private void Changed()
    {
        Refresh.UpdateAvailability();
        Copy.UpdateAvailability();
        PropertyChanged?.Invoke(this, new(null));
    }

    private void CopyReport()
    {
        try
        {
            Clipboard.SetText(Text);
            Status = translate("DiagnosticsCopied");
        }
        catch (Exception error) when (error is ExternalException or System.Threading.ThreadStateException)
        {
            Status = translate("DiagnosticsCopyError");
        }
        Changed();
    }

    internal async Task ReadAsync()
    {
        if (busy || !enabled())
            return;

        var request = generation;
        busy = true;
        Status = translate("DiagnosticsBusy");
        Changed();
        try
        {
            var inventory = devices();
            var mixer = sessions();
            var levels = peaks();
            var report = new StringBuilder();
            report.AppendLine($"{translate("DiagnosticsMeasured")} · {DateTime.Now:G}");
            if (inventory == null || inventory.Issues.HasFlag(AudioReadIssues.Unavailable))
                report.AppendLine(translate("AudioUnavailable"));
            if (inventory?.Issues.HasFlag(AudioReadIssues.PartialData) == true)
                report.AppendLine(translate("AudioPartial"));
            if (inventory?.Issues.HasFlag(AudioReadIssues.Polling) == true)
                report.AppendLine(translate("AudioPolling"));
            var results = await Task.Run(() =>
            {
                var values = new Dictionary<string, EndpointDiagnostics>(StringComparer.Ordinal);
                foreach (var device in inventory?.Devices ?? [])
                {
                    if (inspect == null || device.State != AudioDeviceState.Active)
                        continue;
                    try { values[device.Id] = inspect(device.Id); }
                    catch (Exception error) when (error is not OutOfMemoryException)
                    {
                        values[device.Id] = new(ErrorCode: error.HResult);
                    }
                }
                return values;
            });
            if (request != generation || !enabled())
                return;

            foreach (var device in inventory?.Devices ?? [])
            {
                var direction = translate(device.Direction == AudioDirection.Output ? "ShellOutput" : "ShellInput");
                report.AppendLine().AppendLine($"{direction} · {device.Name ?? Missing} · {device.Id}");
                var roles = Enum.GetValues<AudioDeviceRoles>()
                    .Where(role => role != AudioDeviceRoles.None && device.DefaultRoles.HasFlag(role))
                    .Select(role => translate("Role" + role));
                report.AppendLine(string.Join(" · ", roles.Prepend(translate("AudioState" + device.State))));
                report.AppendLine(Levels(device.VolumePercent, device.IsMuted));
                var info = results.GetValueOrDefault(device.Id);
                report.AppendLine(info is { SampleRate: > 0, Channels: > 0, Bits: > 0 }
                    ? string.Format(translate("DiagnosticsFormat"), info.SampleRate, info.Channels, info.Encoding,
                        info.Bits, info.ValidBits)
                    : $"{translate("DiagnosticsUnknown")} · {Missing}");
                string Ms(double? value) => value.HasValue ? $"{value:F2} ms" : Missing;
                report.AppendLine(string.Format(translate("DiagnosticsPeriod"), Ms(info?.DefaultPeriodMs), Ms(info?.MinimumPeriodMs)));
                if (info?.ErrorCode is int code)
                    report.AppendLine($"{translate("DiagnosticsErrors")} · HRESULT 0x{code:X8}");
            }

            report.AppendLine().AppendLine($"{translate("DiagnosticsSessions")} · {mixer?.Sessions.Count.ToString() ?? Missing}");
            if (mixer?.HasErrors == true)
                report.AppendLine(translate("MixerPartial"));
            foreach (var session in mixer?.Sessions ?? [])
            {
                report.AppendLine($"{session.Application?.Name ?? session.DisplayName ?? Missing} · PID {session.ProcessId?.ToString() ?? Missing} · {translate("MixerSession" + session.State)}");
                report.AppendLine(Levels(session.VolumePercent, session.IsMuted));
                report.AppendLine($"{inventory?.Devices.FirstOrDefault(d => d.Id == session.Key.EndpointId)?.Name ?? session.EndpointName} · {session.Key.EndpointId}");
                report.AppendLine($"{session.SessionId ?? Missing} · {session.InstanceId ?? session.Key.InstanceKey}");
                report.AppendLine($"{translate("DiagnosticsPeak")} · {(levels.TryGetValue(session.Key, out var peak) ? peak + " %" : Missing)}");
            }

            report.AppendLine().AppendLine(StreamDetails());
            Text = report.ToString().TrimEnd();
            Status = "";
        }
        finally
        {
            busy = false;
            Changed();
        }
    }

    private string Levels(int? volume, bool? mute)
    {
        var level = volume is int percent ? percent + " %" : Missing;
        var state = mute is bool muted ? translate(muted ? "AudioMuted" : "AudioUnmuted") : Missing;
        return string.Format(translate("AudioVolume"), level) + " · " + string.Format(translate("AudioMute"), state);
    }

    private string StreamDetails()
    {
        var source = duplication;
        if (!experimental())
            return translate("DiagnosticsBuffer") + " · " + Missing + Environment.NewLine + translate("DiagnosticsEstimate") + " · " + Missing;
        source.Refresh();
        var result = new StringBuilder();
        void Line(params string?[] lines)
        {
            foreach (var line in lines)
                if (!string.IsNullOrWhiteSpace(line))
                    result.AppendLine(line);
        }
        Line(translate("Duplication"), source.Status, source.Error, source.DiagnosticText, source.ActiveApplication,
            source.EndpointMode ? source.SourceId : null, source.SourceFormat,
            source.SourceClockText, source.Runtime, source.StopReason, source.RecoveryAction, source.SynchronizationSummary);
        foreach (var item in source.Destinations)
            Line(item.Name + " · " + item.Id, item.Status, item.Error, item.DiagnosticText, item.Format,
                item.DelaySummary, item.Metrics, item.SynchronizationStatus, item.SynchronizationText);
        if (!source.Destinations.Any(item => item.Metrics.Length > 0))
            Line(translate("DiagnosticsBuffer") + " · " + Missing);
        if (!source.Destinations.Any(item => item.SynchronizationText.Length > 0))
            Line(translate("DiagnosticsEstimate") + " · " + Missing);
        Line(translate("MicrophoneSection"), microphone.Status, microphone.Error, microphone.DiagnosticEndpointId);
        if (microphone.HasFormat)
            Line(microphone.Format, microphone.Levels, microphone.Saturation, microphone.OutputLevels,
                microphone.OutputSaturation, microphone.ActivityStatus, microphone.Reduction, microphone.Details);
        else
            Line(translate("DiagnosticsBuffer") + " · " + Missing);
        return result.ToString();
    }
}
