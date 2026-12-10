using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class DuplicationViewModel : INotifyPropertyChanged
{
    private readonly IAudioDuplication? engine;
    private readonly Func<string, string> translate;
    private readonly DispatcherTimer timer;
    private readonly UiCommand start;
    private readonly UiCommand stop;
    private DuplicationSnapshot snapshot = new(DuplicationState.Stopped);
    private string? sourceId;
    private string? destinationId;
    private bool updatingEndpoints;
    private bool closing;

    public DuplicationViewModel(IAudioDuplication? engine, Func<string, string> translate, Dispatcher dispatcher)
    {
        this.engine = engine;
        this.translate = translate;
        start = new UiCommand(async () => await StartAsync(), CanStart);
        stop = new UiCommand(async () => await StopAsync(), () =>
            snapshot.State is DuplicationState.Preparing or DuplicationState.Running);
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand Start => start;
    public ICommand Stop => stop;
    public IReadOnlyList<EndpointOption> Endpoints { get; private set; } = [];
    public bool CanSelect => engine?.IsEnabled == true && !IsActive;
    public string SourceLabel => translate("DuplicationSource");
    public string DestinationLabel => translate("DuplicationDestination");
    public string StartLabel => translate("DuplicationStart");
    public string StopLabel => translate("DuplicationStop");
    public string Guidance => translate(engine?.IsEnabled == true ? "DuplicationGuidance" : "DuplicationDisabled");
    public string SelectionHint => engine?.IsEnabled == true && sourceId is not null &&
        StringComparer.OrdinalIgnoreCase.Equals(sourceId, destinationId)
        ? translate("DuplicationFailureSameEndpoint") : "";
    public string Status => translate($"Duplication{snapshot.State}");
    public string Error => snapshot.Error == DuplicationError.None ? "" :
        translate($"DuplicationFailure{snapshot.Error}");
    public string Metrics => snapshot.Metrics.CapacityFrames == 0 ? "" : string.Format(
        translate("DuplicationMetrics"), snapshot.Metrics.BufferedFrames, snapshot.Metrics.CapacityFrames,
        snapshot.Metrics.OverflowEvents, snapshot.Metrics.UnderflowEvents, snapshot.Metrics.DroppedFrames,
        snapshot.Metrics.MissingFrames, snapshot.Metrics.RunningTime, snapshot.Metrics.CaptureErrors,
        snapshot.Metrics.PlaybackErrors);
    public string Formats => snapshot.SourceFormat is { } source && snapshot.DestinationFormat is { } destination
        ? string.Format(translate("DuplicationFormats"), Describe(source), Describe(destination))
        : "";

    public string? SourceId
    {
        get => sourceId;
        set => SetSelection(ref sourceId, value);
    }

    public string? DestinationId
    {
        get => destinationId;
        set => SetSelection(ref destinationId, value);
    }

    private bool IsActive => snapshot.State is DuplicationState.Preparing or DuplicationState.Running or DuplicationState.Stopping;

    public void SetEndpoints(AudioDeviceSnapshot devices)
    {
        var next = devices.Devices.Where(d => d.Direction == AudioDirection.Output && d.State == AudioDeviceState.Active)
            .Select(d => new EndpointOption(d.Id, string.IsNullOrWhiteSpace(d.Name) ? translate("AudioUnnamed") : d.Name))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id, StringComparer.OrdinalIgnoreCase)
            .ToArray();
        if (Endpoints.SequenceEqual(next))
            return;

        if (!IsActive)
        {
            if (!HasEndpoint(next, sourceId))
                sourceId = null;
            if (!HasEndpoint(next, destinationId))
                destinationId = null;
        }
        Endpoints = next;
        updatingEndpoints = true;
        try
        {
            Changed(nameof(Endpoints));
            Changed(nameof(SourceId));
            Changed(nameof(DestinationId));
        }
        finally { updatingEndpoints = false; }
        Changed(nameof(SelectionHint));
        start.UpdateAvailability();
    }

    public async Task CloseAsync()
    {
        closing = true;
        timer.Stop();
        if (engine is not null)
            await engine.StopAsync();
    }

    public void UpdateLanguage() => Changed();

    private void SetSelection(ref string? field, string? value)
    {
        if (updatingEndpoints || IsActive || field == value)
            return;
        field = value;
        Changed(nameof(SelectionHint));
        start.UpdateAvailability();
    }

    private bool CanStart() => !closing && CanSelect && HasEndpoint(Endpoints, sourceId) &&
        HasEndpoint(Endpoints, destinationId) && !StringComparer.OrdinalIgnoreCase.Equals(sourceId, destinationId);

    private static bool HasEndpoint(IReadOnlyList<EndpointOption> options, string? id) =>
        id is not null && options.Any(item => StringComparer.OrdinalIgnoreCase.Equals(item.Id, id));

    private async Task StartAsync()
    {
        if (!CanStart())
            return;
        var operation = engine!.StartAsync(new(sourceId!, destinationId!));
        Refresh();
        await operation;
        if (!closing)
            Refresh();
    }

    private async Task StopAsync()
    {
        var operation = engine!.StopAsync();
        Refresh();
        await operation;
        if (!closing)
            Refresh();
    }

    private void Refresh()
    {
        if (closing || engine is null)
            return;
        var next = engine.Snapshot;
        if (snapshot != next)
        {
            var stateChanged = snapshot.State != next.State;
            var formatsChanged = snapshot.SourceFormat != next.SourceFormat || snapshot.DestinationFormat != next.DestinationFormat;
            var errorChanged = snapshot.Error != next.Error;
            snapshot = next;
            if (stateChanged)
            {
                Changed(nameof(Status));
                Changed(nameof(CanSelect));
                start.UpdateAvailability();
                stop.UpdateAvailability();
            }
            if (formatsChanged)
                Changed(nameof(Formats));
            if (errorChanged)
                Changed(nameof(Error));
            Changed(nameof(Metrics));
        }

        if (IsActive && !timer.IsEnabled)
            timer.Start();
        else if (!IsActive)
            timer.Stop();
    }

    private string Describe(DuplicationFormat format) =>
        string.Format(translate("DuplicationPcm"), format.SampleRate, format.Channels,
            format.ValidBits == format.Bits ? format.Bits.ToString() : $"{format.ValidBits}/{format.Bits}",
            translate(format.Encoding == PcmEncoding.Float ? "DuplicationFloat" : "DuplicationInteger"));

    private void Changed(string? property = null) => PropertyChanged?.Invoke(this, new(property));

    public sealed record EndpointOption(string Id, string Name);
}
