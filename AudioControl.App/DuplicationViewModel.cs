using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class DuplicationViewModel : INotifyPropertyChanged
{
    private static readonly StringComparer Ids = StringComparer.OrdinalIgnoreCase;
    private readonly IAudioDuplication? engine;
    private readonly Func<string, string> translate;
    private readonly DispatcherTimer timer;
    private readonly ProcessLoopbackCatalog? processCatalog;
    private readonly ObservableCollection<DestinationRow> destinations = [];
    private readonly UiCommand add;
    private readonly UiCommand start;
    private readonly UiCommand stop;
    private readonly DuplicationVolume generalVolume;
    private readonly Func<VolumePolicy> volumePolicy;
    private DuplicationSnapshot snapshot = new(DuplicationState.Stopped, []);
    private string? sourceId;
    private bool applicationMode;
    private AudioSessionKey? applicationKey;
    private bool updatingApplications;
    private string? activeApplicationName;
    private string? candidateId;
    private bool updatingEndpoints;
    private bool closing;
    private bool powerUnavailable;
    private DuplicationLatencyProfile latencyProfile = DuplicationLatencyProfile.Balanced;
    private bool automaticCompensation = true;

    public DuplicationViewModel(IAudioDuplication? engine, Func<string, string> translate, Dispatcher dispatcher,
        ProcessLoopbackCatalog? processCatalog = null, Func<VolumePolicy>? volumePolicy = null)
    {
        this.engine = engine;
        this.volumePolicy = volumePolicy ?? VolumePolicy.Unrestricted;
        generalVolume = new(this.volumePolicy().Limit(DuplicationVolume.DefaultGeneralPercent));
        this.translate = translate;
        this.processCatalog = processCatalog;
        Destinations = new(destinations);
        add = new UiCommand(AddDestination, () => CanSelect && HasEndpoint(candidateId) && SelectionHint.Length == 0);
        start = new UiCommand(async () => await StartAsync(), CanStart);
        stop = new UiCommand(async () => await StopAsync(), () =>
            snapshot.State is DuplicationState.Preparing or DuplicationState.Running or DuplicationState.Partial);
        ToggleGeneralMute = new UiCommand(() =>
        {
            generalVolume.ToggleMute();
            RefreshGeneralLevel();
        }, () => CanAdjustVolume);
        ResetLevels = new UiCommand(RestoreSafeLevels, () => CanVolume);
        ResetSynchronization = new UiCommand(RestoreSynchronization, () => CanSelect);
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(250) };
        timer.Tick += (_, _) => Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public ICommand Add => add;
    public ICommand Start => start;
    public ICommand Stop => stop;
    public ICommand ToggleGeneralMute { get; }
    public UiCommand ResetLevels { get; }
    public UiCommand ResetSynchronization { get; }
    public bool ValidationEnabled => !powerUnavailable && engine?.IsEnabled == true;
    internal void DisableAfterPowerNotificationFailure()
    {
        powerUnavailable = true;
        _ = engine?.CloseAsync();
        Refresh();
        Changed(nameof(ValidationEnabled));
        Changed(nameof(Guidance));
        UpdateCommands();
    }
    public string ActivityText => $"{translate("Duplication")} · {Status}";
    public string SynchronizationSummary => string.Format(translate("DuplicationSettingsSummary"),
        translate($"DuplicationProfile{LatencyProfile}"), translate(AutomaticCompensation ? "DuplicationAutomaticCompensation" : "DuplicationCompensationOff"));
    public string LevelHint => translate("ValidationLow");
    public string DelayHint => translate("DuplicationDelayHint");
    public string SynchronizationLabel => translate("DuplicationSynchronization");
    public string ProfilesLabel => translate("DuplicationLatencyProfile");
    public string CompensationLabel => translate("DuplicationAutomaticCompensation");
    public string ResetSynchronizationLabel => translate("DuplicationResetSynchronization");
    public string SourceClockText => string.Format(translate("DuplicationSourceClock"), FormatClock(snapshot.SourceClock));
    public IReadOnlyList<LatencyOption> LatencyProfiles => Enum.GetValues<DuplicationLatencyProfile>()
        .Select(mode => new LatencyOption(mode, translate($"DuplicationProfile{mode}"))).ToArray();

    public DuplicationLatencyProfile LatencyProfile
    {
        get => latencyProfile;
        set
        {
            if (!CanSelect || value == latencyProfile)
                return;
            latencyProfile = value;
            Changed(nameof(LatencyProfile));
            Changed(nameof(SynchronizationSummary));
        }
    }

    public bool AutomaticCompensation
    {
        get => automaticCompensation;
        set
        {
            if (!CanSelect || value == automaticCompensation)
                return;
            automaticCompensation = value;
            Changed(nameof(AutomaticCompensation));
            Changed(nameof(SynchronizationSummary));
        }
    }
    public IReadOnlyList<EndpointOption> Endpoints { get; private set; } = [];
    public ReadOnlyObservableCollection<DestinationRow> Destinations { get; }
    public bool CanVolume => CanAdjustVolume && !volumePolicy().Locked;
    public bool CanAdjustVolume => engine is not null && !closing;
    public bool CanSelect => CanAdjustVolume && !IsActive;
    public string GeneralVolumeLabel => translate("DuplicationGeneralVolume");
    public string GeneralVolumeText => FormatPercent(generalVolume.Level.Percent);
    public string GeneralMuteLabel => translate(generalVolume.Level.IsMuted ? "DuplicationUnmuteGeneral" : "DuplicationMuteGeneral");
    public string ResetLevelsLabel => translate("DuplicationResetLevels");

    public double GeneralVolumePercent
    {
        get => generalVolume.Level.Percent;
        set
        {
            if (!CanVolume)
                return;
            SetLevel(generalVolume, value);
            RefreshGeneralLevel();
        }
    }
    public string SourceLabel => translate("DuplicationSource");
    public string SourceModeLabel => translate("DuplicationSourceMode");
    public string ApplicationLabel => translate("DuplicationApplicationMode");
    public IReadOnlyList<SourceModeOption> SourceModes =>
        [new(false, translate("DuplicationEndpointMode")), new(true, ApplicationLabel)];
    public IReadOnlyList<CaptureApplication> Applications { get; private set; } = [];
    public bool EndpointMode => !ApplicationMode;

    public bool ApplicationMode
    {
        get => applicationMode;
        set
        {
            if (!CanSelect || value == applicationMode)
                return;
            applicationMode = value;
            if (value)
                UpdateApplications();
            Changed(nameof(ApplicationMode));
            Changed(nameof(EndpointMode));
            UpdateCommands();
        }
    }

    public AudioSessionKey? ApplicationKey
    {
        get => applicationKey;
        set
        {
            if (!CanSelect || updatingApplications || value == applicationKey)
                return;
            applicationKey = value;
            UpdateCommands();
        }
    }

    private CaptureApplication? SelectedApplication => Applications.FirstOrDefault(item => item.Key == applicationKey);
    public string ActiveApplication => snapshot.State is DuplicationState.Running or DuplicationState.Partial && activeApplicationName is { } name
        ? string.Format(translate("DuplicationCapturingApplication"), name) : "";
    public string ApplicationScope => translate("DuplicationApplicationScope");
    public string ApplicationHint => engine?.SupportsApplicationCapture != true ? translate("DuplicationFailureProcessUnsupported")
        : SelectedApplication is { Identity: null } item ? item.Availability : "";
    public string DestinationLabel => translate("DuplicationDestination");
    public string AddLabel => translate("DuplicationAddDestination");
    public string StartLabel => translate(snapshot.State == DuplicationState.Error ? "DuplicationRestart" : "DuplicationStart");
    public string StopLabel => translate("DuplicationStop");
    public string Guidance => powerUnavailable ? translate("MicrophoneErrorPowerNotificationsUnavailable")
        : engine?.IsEnabled == true
        ? string.Format(translate("DuplicationGuidance"), engine.MaxDestinations, volumePolicy().Limit(DuplicationVolume.SafeDestinationPercent))
        : translate("DuplicationDisabled");

    public string SelectionHint
    {
        get
        {
            if (!CanSelect)
                return "";
            if (ApplicationMode && (KnownApplicationRoute(candidateId) || destinations.Any(row => KnownApplicationRoute(row.Id))))
                return translate("DuplicationFailureProcessRouteConflict");
            if (EndpointMode && sourceId is not null && (Ids.Equals(sourceId, candidateId) || destinations.Any(row => Ids.Equals(row.Id, sourceId))))
                return translate("DuplicationFailureSameEndpoint");
            if (candidateId is not null && destinations.Any(row => Ids.Equals(row.Id, candidateId)))
                return translate("DuplicationFailureDuplicateDestination");
            if (destinations.Count >= engine!.MaxDestinations)
                return string.Format(translate("DuplicationLimit"), engine.MaxDestinations);
            return "";
        }
    }

    public string Status => translate($"Duplication{snapshot.State}");
    public string Error => DescribeError(snapshot.Error);
    public string StopReason => snapshot.StopReason == DuplicationStopReason.None ? "" :
        translate($"DuplicationStopReason{snapshot.StopReason}");
    public string RecoveryAction => snapshot.State switch
    {
        DuplicationState.InterventionRequired => translate("DuplicationWaitForRelease"),
        DuplicationState.Partial => translate("DuplicationPartialAction"),
        DuplicationState.Error when closing => "",
        DuplicationState.Error when !snapshot.CanRestart => translate("DuplicationWaitForResume"),
        DuplicationState.Error when snapshot.Error == DuplicationError.ProcessIdentityChanged =>
            translate("DuplicationReselectApplication"),
        DuplicationState.Error => translate("DuplicationManualRecovery"),
        _ => ""
    };
    public string DiagnosticLabel => translate("DuplicationProfessionalDetails");
    public string DiagnosticText => DescribeFault(snapshot.Fault);

    private string DescribeFault(DuplicationFault? fault) => fault is { } item
        ? $"{item.Component} / {item.Operation} / {item.Error}" +
            (item.NativeCode is int code ? $" (0x{code:X8})" : "") : "";
    public string SourceFormat => snapshot.SourceFormat is { } source
        ? string.Format(translate("DuplicationSourceFormat"), Describe(source)) : "";
    public string Runtime => snapshot.SourceFormat is null ? "" :
        string.Format(translate("DuplicationRuntime"), snapshot.RunningTime, snapshot.CaptureErrors);

    public string? SourceId
    {
        get => sourceId;
        set => SetSelection(ref sourceId, value);
    }

    public string? CandidateId
    {
        get => candidateId;
        set => SetSelection(ref candidateId, value);
    }

    public bool IsActive => snapshot.ResourcesInUse ||
        snapshot.State is DuplicationState.Preparing or DuplicationState.Running or DuplicationState.Partial or DuplicationState.Stopping;

    public void SetEndpoints(AudioDeviceSnapshot devices)
    {
        var next = devices.Devices.Where(d => d.Direction == AudioDirection.Output && d.State == AudioDeviceState.Active)
            .Select(d => new EndpointOption(d.Id, string.IsNullOrWhiteSpace(d.Name) ? translate("AudioUnnamed") : d.Name))
            .OrderBy(d => d.Name, StringComparer.CurrentCultureIgnoreCase).ThenBy(d => d.Id, Ids)
            .ToArray();
        if (Endpoints.SequenceEqual(next))
            return;

        if (!IsActive)
        {
            if (!next.Any(option => Ids.Equals(option.Id, sourceId)))
                sourceId = null;
            if (!next.Any(option => Ids.Equals(option.Id, candidateId)))
                candidateId = null;
        }
        Endpoints = next;
        updatingEndpoints = true;
        try
        {
            Changed(nameof(Endpoints));
            Changed(nameof(SourceId));
            Changed(nameof(CandidateId));
        }
        finally { updatingEndpoints = false; }

        foreach (var row in destinations)
            row.SetEndpoint(next.FirstOrDefault(option => Ids.Equals(option.Id, row.Id)));

        UpdateCommands();
    }

    public async Task CloseAsync()
    {
        closing = true;
        try
        {
            if (engine is not null)
            {
                var operation = engine.CloseAsync();
                Refresh();
                await operation;
                Refresh();
            }
        }
        finally { timer.Stop(); }
    }

    public void UpdateLanguage()
    {
        Changed();
        if (ApplicationMode && !IsActive)
            UpdateApplications();
        foreach (var row in destinations)
            row.RefreshText();
    }

    private void SetSelection(ref string? field, string? value)
    {
        if (updatingEndpoints || IsActive || field == value)
            return;
        field = value;
        UpdateCommands();
    }

    private bool routingBusy;
    internal void SetRoutingBusy(bool value)
    {
        if (routingBusy == value)
            return;
        routingBusy = value;
        start.UpdateAvailability();
    }

    private bool CanStart() => !routingBusy && !powerUnavailable && engine?.IsEnabled == true && snapshot.CanRestart && CanSelect && destinations.Count != 0 &&
        (ApplicationMode
            ? engine.SupportsApplicationCapture && SelectedApplication?.Identity is { } identity && processCatalog?.Matches(identity) == true &&
                destinations.All(row => row.Available && !KnownApplicationRoute(row.Id))
            : HasEndpoint(sourceId) && destinations.All(row => row.Available && !Ids.Equals(row.Id, sourceId)));

    private bool KnownApplicationRoute(string? endpointId) => endpointId is not null && SelectedApplication?.Identity is { } selected &&
        processCatalog?.Inventory.Sessions.Any(item => item.ProcessId == selected.ProcessId && !item.ProcessExited &&
            item.State != AudioStreamState.Expired && Ids.Equals(item.Key.EndpointId, endpointId)) == true;

    public void SetInventory(AudioSessionInventory inventory)
    {
        processCatalog?.Publish(inventory);
        if (ApplicationMode && !IsActive)
            UpdateApplications();
    }

    private void UpdateApplications()
    {
        if (processCatalog is null)
            return;

        var previous = Applications.ToDictionary(item => item.Key);
        var candidates = processCatalog.Inventory.Sessions
            .Where(item => !item.IsSystemSound && !item.ProcessExited && item.State != AudioStreamState.Expired)
            .Select(processCatalog.Classify)
            .GroupBy(item => (item.Session.ProcessId, item.Session.ProcessCreation,
                Isolated: item.Session.ProcessId is null ? item.Session.Key : default))
            .Select(group => group.Any(item => item.Session.IsMultiProcess)
                ? group.First(item => item.Session.IsMultiProcess)
                : group.OrderByDescending(item => item.Identity is not null)
                    .ThenByDescending(item => item.Session.Key == applicationKey)
                    .ThenByDescending(item => item.Session.State == AudioStreamState.Active).First());

        var next = candidates.Select(item =>
        {
            var session = item.Session;
            var name = session.Application?.Name ?? session.DisplayName ?? translate("DuplicationUnknownApplication");
            var title = session.ProcessId is uint pid ? $"{name} · PID {pid}" : name;
            var icon = session.Application?.Icon ?? default;
            return new CaptureApplication(session.Key, item.Identity, title,
                translate($"DuplicationApplicationState{session.State}"), translate($"DuplicationEligibility{item.Eligibility}"),
                icon, previous.TryGetValue(session.Key, out var current) && current.IconBytes.Equals(icon)
                    ? current.Icon : MixerGroupRow.DecodeIcon(icon));
        }).OrderBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();

        if (!Applications.SequenceEqual(next))
        {
            Applications = next;
            if (applicationKey is { } key && (!previous.TryGetValue(key, out var selection) ||
                !next.Any(item => item.Key == key && item.Identity == selection.Identity)))
                applicationKey = null;
            updatingApplications = true;
            try
            {
                Changed(nameof(Applications));
                Changed(nameof(ApplicationKey));
            }
            finally { updatingApplications = false; }
        }
        UpdateCommands();
    }

    private bool HasEndpoint(string? id) => id is not null && Endpoints.Any(item => Ids.Equals(item.Id, id));

    private void AddDestination()
    {
        var option = Endpoints.First(item => Ids.Equals(item.Id, candidateId));
        destinations.Add(new(this, option));
        candidateId = null;
        Changed(nameof(CandidateId));
        UpdateCommands();
    }

    private void RemoveDestination(DestinationRow row)
    {
        destinations.Remove(row);
        UpdateCommands();
    }

    private async Task StartAsync()
    {
        var outputs = destinations.Select(row => new DuplicationDestination(row.Id, row.Volume, (int)row.DelayMs)).ToArray();
        var application = ApplicationMode ? SelectedApplication : null;
        activeApplicationName = application?.Name;
        var operation = engine!.StartAsync(new(ApplicationMode ? "" : sourceId!, outputs, generalVolume,
            latencyProfile, automaticCompensation, application?.Identity));
        Refresh();
        await operation;
        Refresh();
    }

    private async Task StopAsync()
    {
        var operation = engine!.StopAsync();
        Refresh();
        await operation;
        Refresh();
    }

    private async Task StopDestinationAsync(string id)
    {
        var operation = engine!.StopDestinationAsync(id);
        Refresh();
        await operation;
        Refresh();
    }

    internal void Refresh()
    {
        if (engine is null)
            return;
        var next = engine.Snapshot;
        if (!ReferenceEquals(snapshot, next))
        {
            var stateChanged = snapshot.State != next.State || snapshot.CanRestart != next.CanRestart ||
                snapshot.ResourcesInUse != next.ResourcesInUse;
            var formatChanged = snapshot.SourceFormat != next.SourceFormat;
            var errorChanged = snapshot.Error != next.Error;
            var sourceClockChanged = snapshot.SourceClock != next.SourceClock;
            snapshot = next;
            foreach (var row in destinations)
                row.Apply(next.Destinations.FirstOrDefault(item => Ids.Equals(row.Id, item.EndpointId)));
            if (stateChanged)
            {
                Changed(nameof(Status));
                Changed(nameof(ActivityText));
                Changed(nameof(StartLabel));
                Changed(nameof(CanSelect));
                Changed(nameof(IsActive));
                Changed(nameof(ActiveApplication));
                if (!IsActive && ApplicationMode)
                {
                    if (next.Error == DuplicationError.ProcessIdentityChanged)
                    {
                        applicationKey = null;
                        Changed(nameof(ApplicationKey));
                    }
                    UpdateApplications();
                }
                UpdateCommands();
                foreach (var row in destinations)
                    row.UpdateCommands();
            }
            if (formatChanged)
                Changed(nameof(SourceFormat));
            if (errorChanged)
                Changed(nameof(Error));
            if (sourceClockChanged)
                Changed(nameof(SourceClockText));
            Changed(nameof(Runtime));
            Changed(nameof(StopReason));
            Changed(nameof(RecoveryAction));
            Changed(nameof(DiagnosticText));
        }

        if (!closing && IsActive && !timer.IsEnabled)
            timer.Start();
        else if (!IsActive)
            timer.Stop();
    }

    private void UpdateCommands()
    {
        Changed(nameof(SelectionHint));
        Changed(nameof(ApplicationHint));
        add.UpdateAvailability();
        start.UpdateAvailability();
        stop.UpdateAvailability();
        ResetSynchronization.UpdateAvailability();
    }

    private void RestoreSynchronization()
    {
        LatencyProfile = DuplicationLatencyProfile.Balanced;
        AutomaticCompensation = true;
        foreach (var row in destinations)
            row.DelayMs = 0;
    }

    private string FormatClock(DuplicationClockMetrics clock)
    {
        var status = translate($"DuplicationClock{clock.State}");
        return clock.EffectiveSampleRate is double rate && clock.JitterMs is double jitter
            ? string.Format(translate("DuplicationClockDetails"), status, rate, jitter) : status;
    }

    private void SetLevel(DuplicationVolume level, double requested)
    {
        level.SetPercent(Math.Min(requested, volumePolicy().Limit(100)));
    }

    public void RefreshVolumePolicy()
    {
        // Only local copy gains are adjusted. No writes to Windows.
        SetLevel(generalVolume, generalVolume.Level.Percent);
        Changed(nameof(CanVolume));
        Changed(nameof(Guidance));
        ResetLevels.UpdateAvailability();
        foreach (var row in destinations)
        {
            SetLevel(row.Volume, row.Volume.Level.Percent);
            row.RefreshIndividualLevel();
        }
        RefreshGeneralLevel();
    }

    private void RestoreSafeLevels()
    {
        // Lower the individual levels before lifting the general level.
        foreach (var row in destinations)
            SetLevel(row.Volume, DuplicationVolume.SafeDestinationPercent);
        SetLevel(generalVolume, DuplicationVolume.DefaultGeneralPercent);
        RefreshGeneralLevel();
        foreach (var row in destinations)
            row.RefreshIndividualLevel();
    }

    private void RefreshGeneralLevel()
    {
        Changed(nameof(GeneralVolumePercent));
        Changed(nameof(GeneralVolumeText));
        Changed(nameof(GeneralMuteLabel));
        foreach (var row in destinations)
            row.RefreshEffectiveLevel();
    }

    private string FormatPercent(double value) => string.Format(translate("DuplicationPercent"), value);

    private string Describe(DuplicationFormat format) =>
        string.Format(translate("DuplicationPcm"), format.SampleRate, format.Channels,
            format.ValidBits == format.Bits ? format.Bits.ToString() : $"{format.ValidBits}/{format.Bits}",
            translate(format.Encoding == PcmEncoding.Float ? "DuplicationFloat" : "DuplicationInteger"));

    private string DescribeError(DuplicationError error) =>
        error == DuplicationError.None ? "" : translate($"DuplicationFailure{error}");

    private void Changed(string? property = null) => PropertyChanged?.Invoke(this, new(property));

    public sealed record EndpointOption(string Id, string Name);
    public sealed record LatencyOption(DuplicationLatencyProfile Mode, string Name);
    public sealed record SourceModeOption(bool IsApplication, string Name);
    public sealed record CaptureApplication(AudioSessionKey Key, ProcessLoopbackIdentity? Identity, string Name,
        string Playback, string Availability, ReadOnlyMemory<byte> IconBytes, BitmapSource? Icon);

    public sealed class DestinationRow : INotifyPropertyChanged
    {
        private readonly DuplicationViewModel owner;
        private readonly UiCommand remove;
        private readonly UiCommand stop;
        private DuplicationDestinationSnapshot? current;
        private int delayMs;

        internal DestinationRow(DuplicationViewModel owner, EndpointOption endpoint)
        {
            this.owner = owner;
            Volume = new(owner.volumePolicy().Limit(DuplicationVolume.SafeDestinationPercent));
            Id = endpoint.Id;
            Name = endpoint.Name;
            remove = new UiCommand(() => owner.RemoveDestination(this), () => owner.CanSelect);
            ToggleMute = new UiCommand(() =>
            {
                Volume.ToggleMute();
                RefreshIndividualLevel();
                RefreshEffectiveLevel();
            }, () => owner.CanAdjustVolume);
            stop = new UiCommand(async () => await owner.StopDestinationAsync(Id), () =>
                !owner.closing && owner.IsActive &&
                current?.State is DuplicationState.Preparing or DuplicationState.Running);
        }

        public event PropertyChangedEventHandler? PropertyChanged;
        public string Id { get; }
        public string Name { get; private set; }
        public bool Available { get; private set; } = true;
        public ICommand Remove => remove;
        public ICommand Stop => stop;
        public ICommand ToggleMute { get; }
        internal DuplicationVolume Volume { get; }
        public bool CanVolume => owner.CanVolume;
        public string VolumeLabel => owner.translate("DuplicationIndividualVolume");
        public string SynchronizationLabel => owner.SynchronizationLabel;
        public string DelayLabel => owner.translate("DuplicationManualDelay");
        public string AccessibleDelay => $"{DelayLabel} · {Name}";
        public string DelaySummary => $"{DelayLabel} · {DelayText}";
        public int MaximumDelayMs => DuplicationSynchronizationLimits.MaximumDelayMs;
        public string DelayText => string.Format(owner.translate("DuplicationMilliseconds"), delayMs);
        public bool CanEditDelay => owner.CanSelect;

        public double DelayMs
        {
            get => delayMs;
            set
            {
                if (!CanEditDelay)
                    return;
                var next = double.IsFinite(value) ? (int)Math.Round(Math.Clamp(value, 0, MaximumDelayMs)) : 0;
                if (delayMs == next)
                    return;
                delayMs = next;
                Changed(nameof(DelayMs));
                Changed(nameof(DelayText));
                Changed(nameof(DelaySummary));
            }
        }

        private bool HasSynchronization => current is { Synchronization.TargetBufferMs: > 0,
            State: DuplicationState.Running or DuplicationState.Stopping };
        public string SynchronizationStatus => !HasSynchronization ? "" :
            !current!.Synchronization.Primed ? owner.translate("DuplicationFilling") :
            owner.translate($"DuplicationCompensation{current.Synchronization.State}");

        public string SynchronizationText
        {
            get
            {
                if (!HasSynchronization)
                    return "";
                var sync = current!.Synchronization;
                var unavailable = owner.translate("DuplicationClockUnavailable");
                string FormatReading(double? value, string unit) => value.HasValue ? $"{value:F1} {unit}" : unavailable;
                return string.Format(owner.translate("DuplicationSyncDetails"), owner.FormatClock(sync.Clock),
                    owner.translate($"DuplicationCompensation{sync.State}"), FormatReading(sync.RelativeDriftPpm, "ppm"),
                    sync.CorrectionPpm, sync.Discontinuities, sync.BufferMs, sync.TargetBufferMs,
                    FormatReading(sync.NativePaddingMs, "ms"), FormatReading(sync.EstimatedQueuedPlaybackMs, "ms"),
                    FormatReading(sync.StreamMaximumMs, "ms"), sync.ProcessingMs);
            }
        }
        public string VolumeText => owner.FormatPercent(Volume.Level.Percent);
        public string MuteLabel => owner.translate(Volume.Level.IsMuted ? "DuplicationUnmuteCopy" : "DuplicationMuteCopy");
        public string AccessibleVolume => $"{VolumeLabel} · {Name}";
        public string AccessibleMute => $"{MuteLabel} · {Name}";
        public string EffectiveVolumeText
        {
            get
            {
                var general = owner.generalVolume.Level;
                var individual = Volume.Level;
                var percent = general.IsMuted || individual.IsMuted ? 0d : general.Percent * individual.Percent / 100d;
                return string.Format(owner.translate("DuplicationEffectiveVolume"), owner.FormatPercent(percent));
            }
        }

        public double VolumePercent
        {
            get => Volume.Level.Percent;
            set
            {
                if (!CanVolume)
                    return;
                owner.SetLevel(Volume, value);
                RefreshIndividualLevel();
                RefreshEffectiveLevel();
            }
        }

        public string RemoveLabel => owner.translate("DuplicationRemoveDestination");
        public string StopLabel => owner.translate("DuplicationStopDestination");
        public string AccessibleRemove => $"{RemoveLabel} · {Name}";
        public string AccessibleStop => $"{StopLabel} · {Name}";
        public string DiagnosticLabel => owner.DiagnosticLabel;
        public string DiagnosticText => owner.DescribeFault(current?.Fault);
        public string Status => owner.translate($"Duplication{current?.State ?? DuplicationState.Stopped}");
        public string Error => current is { Error: not DuplicationError.None } item ? owner.DescribeError(item.Error)
            : Available ? "" : owner.translate("DuplicationDestinationUnavailable");
        public string Format => current?.Format is { } format ? owner.Describe(format) : "";
        public string Metrics => current is { Metrics.CapacityFrames: > 0 } item ? string.Format(
            owner.translate("DuplicationDestinationMetrics"), item.Metrics.BufferedFrames, item.Metrics.CapacityFrames,
            item.Metrics.OverflowEvents, item.Metrics.UnderflowEvents, item.Metrics.DroppedFrames,
            item.Metrics.MissingFrames, item.Metrics.PlaybackErrors) : "";

        internal void Apply(DuplicationDestinationSnapshot? next)
        {
            if (current == next)
                return;
            var previous = current;
            current = next;
            if (previous?.State != next?.State || previous?.Error != next?.Error || previous?.Fault != next?.Fault)
            {
                RefreshText();
                UpdateCommands();
                return;
            }

            // Meter updates must not rebind the volume sliders or requery every command.
            if (previous?.Format != next?.Format)
                Changed(nameof(Format));
            if (previous?.Metrics != next?.Metrics)
                Changed(nameof(Metrics));
            if (previous?.Synchronization != next?.Synchronization)
            {
                Changed(nameof(SynchronizationText));
                if (previous?.Synchronization.Primed != next?.Synchronization.Primed ||
                    previous?.Synchronization.State != next?.Synchronization.State ||
                    previous?.Synchronization.TargetBufferMs != next?.Synchronization.TargetBufferMs)
                    Changed(nameof(SynchronizationStatus));
            }
        }

        internal void SetEndpoint(EndpointOption? option)
        {
            Available = option is not null;
            Name = option?.Name ?? Name;
            RefreshText();
        }

        internal void RefreshText() => Changed();

        internal void RefreshIndividualLevel()
        {
            Changed(nameof(CanVolume));
            Changed(nameof(VolumePercent));
            Changed(nameof(VolumeText));
            Changed(nameof(MuteLabel));
            Changed(nameof(AccessibleMute));
        }

        internal void RefreshEffectiveLevel() => Changed(nameof(EffectiveVolumeText));

        private void Changed(string? property = null) => PropertyChanged?.Invoke(this, new(property));

        internal void UpdateCommands()
        {
            remove.UpdateAvailability();
            stop.UpdateAvailability();
            Changed(nameof(CanEditDelay));
        }
    }
}
