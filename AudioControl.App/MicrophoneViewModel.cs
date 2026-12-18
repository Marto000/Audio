using System.ComponentModel;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class MicrophoneViewModel : INotifyPropertyChanged
{
    private readonly IMicrophoneCapture? engine;
    private readonly IVirtualMicrophoneControl? virtualControl;
    private readonly Func<bool, bool>? saveVirtualDetails;
    private VirtualMicrophoneSnapshot virtualSnapshot;
    private bool consent, driverConsent;
    private bool virtualDetails;
    private readonly bool hasSimulation, hasDriver;
    private readonly Func<string, string> translate;
    private readonly IMicrophoneProcessingControl? processing;
    private readonly DispatcherTimer timer;
    private MicrophoneSnapshot snapshot;
    private Endpoint? selected;
    private bool inventoryAvailable;
    private bool lostInput;
    private bool closed;
    private AudioDeviceSnapshot? lastInventory;

    public MicrophoneViewModel(IMicrophoneCapture? engine, Func<string, string> translate, Dispatcher dispatcher,
        bool virtualDetails = false, Func<bool, bool>? saveVirtualDetails = null)
    {
        this.engine = engine;
        this.translate = translate;
        virtualControl = engine as IVirtualMicrophoneControl;
        hasSimulation = virtualControl?.SimulationAvailable == true;
        hasDriver = virtualControl?.DriverAvailable == true;
        this.virtualDetails = virtualDetails;
        this.saveVirtualDetails = saveVirtualDetails;
        StartSimulation = new UiCommand(() =>
        {
            SimulationConsent = false;
            virtualControl?.StartSimulation();
            Refresh();
        }, () => CanConsent && consent);
        StartDriver = new UiCommand(() =>
        {
            DriverConsent = false;
            virtualControl?.StartDriver();
            Refresh();
        }, () => CanDriverConsent && driverConsent);
        processing = engine as IMicrophoneProcessingControl;
        Effects = BuildEffects();
        ResetEffects = new UiCommand(ResetProcessing, () => CanProcess);
        Start = new UiCommand(StartCapture, () => CanSelect && inventoryAvailable && ValidationEnabled &&
            selected?.State == AudioDeviceState.Active && Endpoints.Contains(selected));
        Stop = new UiCommand(() => { engine?.Stop(); Refresh(); },
            () => snapshot.State is MicrophoneState.Preparing or MicrophoneState.Capturing);
        StopSimulation = new UiCommand(() => { virtualControl?.Stop(); Refresh(); },
            () => VirtualActive && snapshot.State is MicrophoneState.Preparing or MicrophoneState.Capturing);
        timer = new DispatcherTimer(DispatcherPriority.Background, dispatcher) { Interval = TimeSpan.FromMilliseconds(100) };
        timer.Tick += (_, _) => Refresh();
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public UiCommand Start { get; }
    public UiCommand StartSimulation { get; }
    public UiCommand StartDriver { get; }
    public UiCommand StopSimulation { get; }
    public bool ShowVirtualMicrophone => ShowSimulation || ShowDriver;
    public bool ShowSimulation => !closed && hasSimulation;
    public bool ShowDriver => !closed && hasDriver;
    internal Func<bool>? SimulationBlocked { get; set; }
    public bool VirtualActive => virtualControl?.VirtualSnapshot.Active == true;
    public bool CanConsent => ShowSimulation && !VirtualActive && virtualControl?.SimulationAvailable == true &&
        CanSelect && SimulationBlocked?.Invoke() != true;

    public bool CanDriverConsent => ShowDriver && !VirtualActive && virtualControl?.DriverAvailable == true &&
        CanSelect && SimulationBlocked?.Invoke() != true;
    public string DriverTitle => translate("VirtualDriverTitle");
    public string DriverGuide => translate("VirtualDriverGuide");
    public string DriverConsentLabel => translate("VirtualDriverConsent");
    public string DriverStartLabel => translate("VirtualDriverStart");
    public bool DriverConsent
    {
        get => driverConsent;
        set
        {
            driverConsent = value && CanDriverConsent;
            Notify(nameof(DriverConsent));
            StartDriver.UpdateAvailability();
        }
    }

    internal void UpdateSimulationAvailability()
    {
        Notify(nameof(ShowVirtualMicrophone));
        Notify(nameof(CanConsent));
        Notify(nameof(ShowSimulation));
        Notify(nameof(ShowDriver));
        Notify(nameof(CanDriverConsent));
        if (!CanDriverConsent && driverConsent) DriverConsent = false;
        StartDriver.UpdateAvailability();
        if (!CanConsent && consent)
            SimulationConsent = false;
        StartSimulation.UpdateAvailability();
    }
    public string VirtualTitle => translate("VirtualMicrophoneTitle");
    public string VirtualGuide => translate("VirtualMicrophoneGuide");
    public string VirtualConsentLabel => translate("VirtualMicrophoneConsent");
    public string VirtualStartLabel => translate("VirtualMicrophoneStart");
    private bool DriverDisplay => virtualSnapshot.Proprietary || (ShowDriver && !ShowSimulation && !VirtualActive);
    public string VirtualDetailsLabel => translate(DriverDisplay ? "VirtualDriverDetails" : "VirtualMicrophoneDetails");
    public string VirtualStatus => translate((DriverDisplay ? "VirtualDriver" : "VirtualMicrophone") + virtualSnapshot.State) +
        (virtualSnapshot.Error == VirtualMicrophoneError.None ? "" : " Â· " + translate("VirtualMicrophone" + virtualSnapshot.Error));
    public string VirtualMetrics => string.Format(translate("VirtualMicrophoneMetrics"), virtualSnapshot.Metrics.BufferedMs,
        virtualSnapshot.Metrics.PaddingMs, virtualSnapshot.Metrics.CorrectionPpm, virtualSnapshot.Metrics.SilentOutputFrames) +
        (virtualSnapshot.DriverMetrics is { } driver ? Environment.NewLine + string.Format(translate("VirtualDriverMetrics"),
            driver.Accepted, driver.Published, driver.Dropped, driver.Deficit, driver.Rejected, driver.Skipped, driver.Credits, driver.Queued) : "");

    public bool SimulationConsent
    {
        get => consent;
        set
        {
            consent = value && CanConsent;
            Notify(nameof(SimulationConsent));
            StartSimulation.UpdateAvailability();
        }
    }

    public bool VirtualDetails
    {
        get => virtualDetails;
        set
        {
            if (value != virtualDetails && (saveVirtualDetails?.Invoke(value) ?? true))
                virtualDetails = value;
            Notify(nameof(VirtualDetails));
        }
    }
    public UiCommand Stop { get; }
    public UiCommand ResetEffects { get; }
    public IReadOnlyList<MicrophoneEffectOption> Effects { get; }
    public bool ValidationEnabled => !closed && engine?.Enabled == true;
    public bool CanProcess => ValidationEnabled && processing is not null;
    public bool CanSelectEcho => CanProcess && App.EchoAvailable;
    public string EchoLabel => translate("EchoLabel");
    public bool EchoEnabled
    {
        get => Settings.EchoCancellation;
        set
        {
            if (CanSelectEcho && value != EchoEnabled)
                LoadProcessing(Settings with { EchoCancellation = value });
        }
    }

    public string EchoHint => translate(snapshot.State == MicrophoneState.Capturing && EchoEnabled
        ? snapshot.Echo switch
        {
            EchoStatus.Hybrid => "EchoHybrid",
            EchoStatus.Nlms => "EchoNlms",
            EchoStatus.Waiting => "EchoWaiting",
            EchoStatus.Unsupported => "EchoUnsupported",
            _ => "EchoHint"
        } : "EchoHint");

    public bool CanSelectSuppression => CanProcess && App.NeuralAvailable;
    public string SuppressionLabel => translate("SuppressionLabel");
    public string ConventionalLabel => translate("SuppressionConventional");
    public string NeuralLabel => translate("SuppressionNeural");
    public string AutomaticLabel => translate("SuppressionAutomatic");
    public int SuppressionIndex
    {
        get => (int)Settings.Suppression;
        set
        {
            if (!CanSelectSuppression || value == SuppressionIndex || !Enum.IsDefined((SuppressionMode)value)) return;
            LoadProcessing(Settings with
            {
                Suppression = (SuppressionMode)value, NoiseReductionEnabled = true, VoiceIsolationEnabled = false,
                NoiseIntensity = Settings.NoiseReductionEnabled ? Settings.NoiseIntensity : 0.8
            });
        }
    }

    public string SuppressionHint => translate(snapshot.State == MicrophoneState.Capturing
        ? snapshot.Suppression switch
        {
            SuppressionStatus.Neural => "SuppressionNativeActive",
            SuppressionStatus.Dsp => "SuppressionDspActive",
            SuppressionStatus.Fallback => "SuppressionBackup",
            SuppressionStatus.Unsupported => "SuppressionUnsupported",
            _ => "SuppressionHint"
        } : "SuppressionHint");
    public string IsolationLabel => translate("MicrophoneIsolation");
    public string IsolationHint => translate("MicrophoneIsolationHint");
    public string IsolationLevel => string.Format(translate("MicrophoneIsolationLevel"), IsolationPercent);
    public bool IsolationEnabled
    {
        get => Settings.VoiceIsolationEnabled;
        set
        {
            if (value != IsolationEnabled)
                LoadProcessing(Settings with { VoiceIsolationEnabled = value, NoiseReductionEnabled = false });
        }
    }

    public double IsolationPercent
    {
        get => Settings.VoiceIsolationIntensity * 100;
        set
        {
            if (value != IsolationPercent)
                UpdateProcessing(Settings with { VoiceIsolationIntensity = value / 100 });
        }
    }

    public string Scope => translate(virtualSnapshot.Proprietary && snapshot.IsSimulation ? "VirtualDriverScope" : "MicrophoneScope");
    public string ProcessingStatus => translate(Settings.HasEffects ? "MicrophoneProcessingActive" : "MicrophoneBypass");
    public string Recovery => lostInput || snapshot.State == MicrophoneState.Error && ValidationEnabled
        ? translate("MicrophoneRecovery") : "";
    public string EffectsLabel => translate("MicrophoneEffects");
    public string ResetEffectsLabel => translate("MicrophoneResetEffects");
    public string OutputLabel => translate("MicrophoneOutputLevel");
    public double OutputPeak => Math.Min(1, snapshot.Processing.OutputPeak);
    public string OutputLevels => string.Format(translate("MicrophoneLevels"),
        Dbfs(snapshot.Processing.OutputRms), Dbfs(snapshot.Processing.OutputPeak));
    public string ActivityStatus => !snapshot.Processing.ActivityEvaluated ? "" : translate(snapshot.Processing.ActivityDetected
        ? "MicrophoneActivityDetected" : "MicrophoneActivityQuiet");
    public string Reduction => snapshot.Processing.GainReductionDb <= 0 ? "" :
        string.Format(translate("MicrophoneReduction"), snapshot.Processing.GainReductionDb);
    public string OutputSaturation => snapshot.Processing.OutputClipped ? translate("MicrophoneOutputClipped") : "";
    private bool developer;
    internal bool Developer
    {
        get => developer;
        set
        {
            if (developer == value) return;
            developer = value;
            if (lastInventory is not null) SetEndpoints(lastInventory);
        }
    }

    internal string? DiagnosticEndpointId => snapshot.IsSimulation ? null : Selected?.Id;
    private bool HasSignal => !snapshot.IsSimulation && snapshot.State == MicrophoneState.Capturing && snapshot.Peak > 0;
    public IReadOnlyList<Endpoint> Endpoints { get; private set; } = [];
    public Endpoint? Selected
    {
        get => selected;
        set
        {
            if (!CanSelect || selected == value)
                return;
            selected = value;
            Notify(nameof(Selected));
            Notify(nameof(Availability));
            Start.UpdateAvailability();
        }
    }

    public bool CanSelect => !closed && !snapshot.ResourcesInUse;
    public bool ShowActivity => snapshot.ResourcesInUse;
    public double Peak => Math.Min(1, snapshot.Peak);
    public string SelectorLabel => translate("MicrophoneSelector");
    public string StartLabel => translate("MicrophoneStart");
    public string StopLabel => translate("MicrophoneStop");
    public string LevelLabel => translate("MicrophoneLevel");
    public string DetailsLabel => translate("DuplicationProfessionalDetails");
    public string Status => snapshot.IsSimulation ? VirtualStatus : translate("MicrophoneState" + snapshot.State);
    public string Availability => translate(!inventoryAvailable ? "MicrophoneInventoryUnavailable" :
        selected is null ? "MicrophoneSelect" : "MicrophoneEndpoint" + selected.State);
    public string Guidance => engine?.Enabled == true || snapshot.Error == MicrophoneError.PowerNotificationsUnavailable
        ? "" : translate("MicrophoneValidationDisabled");
    public string Error => snapshot.Error == MicrophoneError.None ? "" : translate("MicrophoneError" + snapshot.Error);
    public string Saturation => snapshot.Clipped ? translate("MicrophoneClipped") : "";
    public bool HasFormat => snapshot.Format.HasValue;
    public string Format => snapshot.Format is { } format
        ? string.Format(translate("MicrophoneFormat"), format.SampleRate, format.Channels,
            format.Float ? "Float" : "PCM", format.Bits, format.ValidBits)
        : translate("MicrophoneFormatUnknown");
    public string Levels => string.Format(translate("MicrophoneLevels"), Dbfs(snapshot.Rms), Dbfs(snapshot.Peak));
    public string Details => string.Format(translate("MicrophoneDetails"), snapshot.Elapsed.TotalSeconds,
        snapshot.Received, snapshot.Dropped, snapshot.Discontinuities, snapshot.Occupied, snapshot.Capacity,
        snapshot.ProcessingMilliseconds, snapshot.Error, unchecked((uint)snapshot.Code)) + Environment.NewLine +
        string.Format(translate("MicrophoneTiming"), snapshot.WindowAudioMilliseconds, snapshot.MaxPacketMilliseconds,
            snapshot.Format is { } format ? 1000d * snapshot.Capacity / format.SampleRate : 0,
            snapshot.SanitizedSamples, snapshot.TimestampErrors, snapshot.Processing.GateReductionDb,
            snapshot.Processing.AutomaticGainDb) +
        (snapshot.Processing.IsolationActive ? Environment.NewLine + string.Format(translate("MicrophoneIsolationMetrics"),
            snapshot.Processing.Periodicity * 100, snapshot.Processing.IsolationReductionDb) : "");

    private static double Dbfs(double linear) => linear > 0 ? 20 * Math.Log10(linear) : double.NegativeInfinity;

    public void SetEndpoints(AudioDeviceSnapshot inventory)
    {
        lastInventory = inventory;
        inventoryAvailable = (inventory.Issues & AudioReadIssues.Unavailable) == 0;
        var complete = inventoryAvailable && (inventory.Issues & AudioReadIssues.PartialData) == 0;
        var id = selected?.Id;
        var items = inventory.Devices.Where(device => device.Direction == AudioDirection.Input &&
                !string.IsNullOrWhiteSpace(device.Id))
            .GroupBy(device => device.Id, StringComparer.OrdinalIgnoreCase)
            .Select(group => new Endpoint(group.Key, group.First().Name ?? translate("MicrophoneUnnamed"),
                group.Count() == 1 ? group.First().State : AudioDeviceState.Unknown))
            .Where(item => Developer || item.State is AudioDeviceState.Active or AudioDeviceState.Disabled or AudioDeviceState.Unknown)
            .Select(item => item with { Category = translate(item.State != AudioDeviceState.Active ? "MicInactive" :
                HasSignal && StringComparer.OrdinalIgnoreCase.Equals(id, item.Id) ? "MicSignal" : "MicActive") })
            .OrderBy(item => item.State != AudioDeviceState.Active)
            .ThenByDescending(item => HasSignal && item.Id == id).ToArray();
        var current = items.FirstOrDefault(item => StringComparer.OrdinalIgnoreCase.Equals(item.Id, id));
        if (id is not null && !snapshot.IsSimulation &&
            snapshot.State is (MicrophoneState.Preparing or MicrophoneState.Capturing))
        {
            if (current is null && !complete)
                current = selected;
            else if (current?.State != AudioDeviceState.Active)
            {
                lostInput = true;
                engine?.Stop();
                Refresh();
                Notify(nameof(Recovery));
            }
        }
        if (!Endpoints.SequenceEqual(items) || current != selected)
        {
            Endpoints = items;
            Notify(nameof(Endpoints));
            selected = current;
            Notify(nameof(Selected));
        }
        Notify(nameof(Availability));
        Start.UpdateAvailability();
    }

    public void UpdateLanguage()
    {
        if (lastInventory is not null)
            SetEndpoints(lastInventory);
        foreach (var effect in Effects)
            effect.Refresh();
        Notify(null);
    }

    public async Task CloseAsync()
    {
        closed = true;
        var close = engine?.CloseAsync() ?? Task.CompletedTask;
        Refresh();
        Start.UpdateAvailability();
        ResetEffects.UpdateAvailability();
        try { await close; }
        finally
        {
            timer.Stop();
            Refresh();
        }
    }

    private void StartCapture()
    {
        lostInput = false;
        Notify(nameof(Recovery));
        _ = engine?.Start(selected?.Id);
        Refresh();
    }

    internal void Refresh()
    {
        var previous = snapshot;
        var previousVirtual = virtualSnapshot;
        var signal = HasSignal;
        // A session can finish between reads. Read capture first so a last active
        // snapshot schedules another tick and releases the UI reservations.
        snapshot = engine?.Snapshot ?? default;
        virtualSnapshot = virtualControl?.VirtualSnapshot ?? default;
        if (previousVirtual.Active != virtualSnapshot.Active)
            Notify(nameof(VirtualActive));
        if (previousVirtual != virtualSnapshot)
        {
            Notify(nameof(VirtualStatus));
            Notify(nameof(VirtualMetrics));
            Notify(nameof(VirtualDetailsLabel));
            Notify(nameof(Scope));
            Notify(nameof(Status));
        }
        if (signal != HasSignal && lastInventory is not null)
            SetEndpoints(lastInventory);
        if (!closed && snapshot.ResourcesInUse)
            timer.Start();
        else
            timer.Stop();
        if (previous == snapshot)
            return;

        if (previous.State != snapshot.State)
        {
            Notify(nameof(Status));
            Notify(nameof(Recovery));
            Notify(nameof(CanSelect));
            UpdateSimulationAvailability();
            Notify(nameof(ShowActivity));
            Start.UpdateAvailability();
            Stop.UpdateAvailability();
            StopSimulation.UpdateAvailability();
        }
        if (previous.Error != snapshot.Error)
        {
            Notify(nameof(Error));
            Notify(nameof(Guidance));
            Notify(nameof(CanProcess));
            Notify(nameof(CanSelectEcho));
            Notify(nameof(CanSelectSuppression));
            Notify(nameof(ValidationEnabled));
            UpdateSimulationAvailability();
            Notify(nameof(Recovery));
            ResetEffects.UpdateAvailability();
        }
        if (previous.Format != snapshot.Format)
        {
            Notify(nameof(Format));
            Notify(nameof(HasFormat));
        }
        if (previous.Clipped != snapshot.Clipped)
            Notify(nameof(Saturation));
        Notify(nameof(Peak));
        Notify(nameof(Levels));
        Notify(nameof(Details));
        if (previous.Echo != snapshot.Echo || previous.State != snapshot.State) Notify(nameof(EchoHint));
        if (previous.Suppression != snapshot.Suppression || previous.State != snapshot.State)
            Notify(nameof(SuppressionHint));
        if (previous.Processing != snapshot.Processing)
        {
            Notify(nameof(OutputPeak));
            Notify(nameof(OutputLevels));
            Notify(nameof(ActivityStatus));
            Notify(nameof(Reduction));
            Notify(nameof(OutputSaturation));
        }
    }

    internal MicrophoneProcessingSettings Settings => processing?.ProcessingSettings ?? MicrophoneProcessingSettings.Default;

    private void ResetProcessing() => LoadProcessing(MicrophoneProcessingSettings.Default);

    internal void LoadProcessing(MicrophoneProcessingSettings settings)
    {
        if (!CanProcess)
            return;
        UpdateProcessing(settings);
        foreach (var effect in Effects)
            effect.Refresh();
    }

    private void UpdateProcessing(MicrophoneProcessingSettings settings)
    {
        if (!CanProcess)
            return;
        var previous = Settings;
        processing!.UpdateProcessing(settings);
        if (previous.EchoCancellation != Settings.EchoCancellation)
        {
            Notify(nameof(EchoEnabled));
            Notify(nameof(EchoHint));
        }
        if (previous.Suppression != Settings.Suppression)
            Notify(nameof(SuppressionIndex));
        if (previous.VoiceIsolationEnabled != IsolationEnabled)
            Notify(nameof(IsolationEnabled));
        if (previous.VoiceIsolationIntensity != Settings.VoiceIsolationIntensity)
        {
            Notify(nameof(IsolationPercent));
            Notify(nameof(IsolationLevel));
        }
        Notify(nameof(ProcessingStatus));
    }

    private IReadOnlyList<MicrophoneEffectOption> BuildEffects()
    {
        MicrophoneEffectOption Effect(string key, Func<MicrophoneProcessingSettings, bool> read,
            Func<MicrophoneProcessingSettings, bool, MicrophoneProcessingSettings> write, params MicrophoneParameter[] parameters)
            => new(() => translate(key), () => read(Settings), value => UpdateProcessing(write(Settings, value)), parameters);

        MicrophoneParameter Parameter(string key, string unit, double min, double max, double step,
            Func<MicrophoneProcessingSettings, double> read, Func<MicrophoneProcessingSettings, double, MicrophoneProcessingSettings> write)
            => new(() => translate(key), () => translate(unit), () => read(Settings),
                value => UpdateProcessing(write(Settings, value)), min, max, step);

        return
        [
            Effect("MicrophoneHighPass", s => s.HighPassEnabled, (s, v) => s with { HighPassEnabled = v },
                Parameter("MicrophoneCutoff", "MicrophoneHz", 50, 180, 5,
                    s => s.HighPassHz, (s, v) => s with { HighPassHz = v })),
            Effect("MicrophoneNoise", s => s.NoiseReductionEnabled, (s, v) => s with
                { NoiseReductionEnabled = v, VoiceIsolationEnabled = !v && s.VoiceIsolationEnabled },
                Parameter("MicrophoneIntensity", "MicrophonePercent", 0, 100, 5,
                    s => s.NoiseIntensity * 100, (s, v) => s with { NoiseIntensity = v / 100 })),
            new(() => translate("MicrophoneActivity"), () => Settings.ActivityEnabled,
                value => UpdateProcessing(Settings with { ActivityEnabled = value }),
                [Parameter("MicrophoneThreshold", "MicrophoneDbfs", -65, -20, 1,
                    s => s.ActivityThresholdDb, (s, v) => s with { ActivityThresholdDb = v })], parametersAlwaysVisible: true),
            Effect("MicrophoneGate", s => s.GateEnabled, (s, v) => s with { GateEnabled = v },
                Parameter("MicrophoneGateDepth", "MicrophoneAttenuation", 6, 36, 1,
                    s => s.GateDepthDb, (s, v) => s with { GateDepthDb = v }),
                Parameter("MicrophoneGateHold", "MicrophoneMs", 40, 500, 10,
                    s => s.GateHoldMs, (s, v) => s with { GateHoldMs = v })),
            Effect("MicrophoneManualGain", s => s.ManualGainEnabled, (s, v) => s with { ManualGainEnabled = v },
                Parameter("MicrophoneGain", "MicrophoneDb", -18, 18, 1,
                    s => s.ManualGainDb, (s, v) => s with { ManualGainDb = v })),
            Effect("MicrophoneAutoGain", s => s.AutoGainEnabled, (s, v) => s with { AutoGainEnabled = v },
                Parameter("MicrophoneTarget", "MicrophoneDbfs", -36, -12, 1,
                    s => s.AutoTargetDb, (s, v) => s with { AutoTargetDb = v })),
            Effect("MicrophoneCompressor", s => s.CompressorEnabled, (s, v) => s with { CompressorEnabled = v },
                Parameter("MicrophoneThreshold", "MicrophoneDbfs", -48, -6, 1,
                    s => s.CompressorThresholdDb, (s, v) => s with { CompressorThresholdDb = v }),
                Parameter("MicrophoneRatio", "MicrophoneRatioValue", 1, 10, 0.5,
                    s => s.CompressorRatio, (s, v) => s with { CompressorRatio = v }),
                Parameter("MicrophoneAttack", "MicrophoneMs", 2, 100, 1,
                    s => s.AttackMs, (s, v) => s with { AttackMs = v }),
                Parameter("MicrophoneRelease", "MicrophoneMs", 40, 1000, 5,
                    s => s.ReleaseMs, (s, v) => s with { ReleaseMs = v })),
            Effect("MicrophoneLimiter", s => s.LimiterEnabled, (s, v) => s with { LimiterEnabled = v },
                Parameter("MicrophoneCeiling", "MicrophoneDbfs", -12, -0.1, 0.1,
                    s => s.LimiterCeilingDb, (s, v) => s with { LimiterCeilingDb = v }))
        ];
    }

    private void Notify(string? property) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));

    public sealed record Endpoint(string Id, string Name, AudioDeviceState State)
    {
        public string Category { get; init; } = "";
    }
}
