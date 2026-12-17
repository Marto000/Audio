namespace AudioControl.Core;

public sealed record MicrophoneProcessingSettings
{
    public static MicrophoneProcessingSettings Default { get; } = new();

    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool EchoCancellation { get; init; }
    public bool HighPassEnabled { get; init; }
    public double HighPassHz { get; init; } = 80;
    public double GateDepthDb { get; init; } = 18;
    public double GateHoldMs { get; init; } = 140;
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public SuppressionMode Suppression { get; init; }
    public bool NoiseReductionEnabled { get; init; }
    public double NoiseIntensity { get; init; } = 0.6;
    public bool VoiceIsolationEnabled { get; init; }
    public double VoiceIsolationIntensity { get; init; } = 0.8;
    public bool ActivityEnabled { get; init; }
    public bool GateEnabled { get; init; }
    public double ActivityThresholdDb { get; init; } = -44;
    public bool ManualGainEnabled { get; init; }
    public double ManualGainDb { get; init; }
    public bool AutoGainEnabled { get; init; }
    public double AutoTargetDb { get; init; } = -24;
    public bool CompressorEnabled { get; init; }
    public double CompressorThresholdDb { get; init; } = -18;
    public double CompressorRatio { get; init; } = 3;
    public double AttackMs { get; init; } = 10;
    public double ReleaseMs { get; init; } = 150;
    public bool LimiterEnabled { get; init; }
    public double LimiterCeilingDb { get; init; } = -1;

    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasActivity => ActivityEnabled || GateEnabled;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasDynamics => ManualGainEnabled || AutoGainEnabled || CompressorEnabled || LimiterEnabled;
    [System.Text.Json.Serialization.JsonIgnore]
    public bool HasEffects => HighPassEnabled || NoiseReductionEnabled || VoiceIsolationEnabled || GateEnabled || HasDynamics;

    public MicrophoneProcessingSettings Normalize() => this with
    {
        HighPassHz = Clamp(HighPassHz, 50, 180, Default.HighPassHz),
        GateDepthDb = Clamp(GateDepthDb, 6, 36, Default.GateDepthDb),
        GateHoldMs = Clamp(GateHoldMs, 40, 500, Default.GateHoldMs),
        NoiseIntensity = Clamp(NoiseIntensity, 0, 1, Default.NoiseIntensity),
        VoiceIsolationIntensity = Clamp(VoiceIsolationIntensity, 0.1, 1, Default.VoiceIsolationIntensity),
        Suppression = !VoiceIsolationEnabled && NoiseReductionEnabled && Enum.IsDefined(Suppression)
            ? Suppression : SuppressionMode.Conventional,
        NoiseReductionEnabled = NoiseReductionEnabled && !VoiceIsolationEnabled,
        ActivityThresholdDb = Clamp(ActivityThresholdDb, -65, -20, Default.ActivityThresholdDb),
        ManualGainDb = Clamp(ManualGainDb, -18, 18, Default.ManualGainDb),
        AutoTargetDb = Clamp(AutoTargetDb, -36, -12, Default.AutoTargetDb),
        CompressorThresholdDb = Clamp(CompressorThresholdDb, -48, -6, Default.CompressorThresholdDb),
        CompressorRatio = Clamp(CompressorRatio, 1, 10, Default.CompressorRatio),
        AttackMs = Clamp(AttackMs, 2, 100, Default.AttackMs),
        ReleaseMs = Clamp(ReleaseMs, 40, 1000, Default.ReleaseMs),
        LimiterCeilingDb = Clamp(LimiterCeilingDb, -12, -0.1, Default.LimiterCeilingDb)
    };

    private static double Clamp(double value, double minimum, double maximum, double fallback) =>
        double.IsFinite(value) ? Math.Clamp(value, minimum, maximum) : fallback;
}

public readonly record struct MicrophoneProcessingMetrics(
    double OutputRms, double OutputPeak, bool OutputClipped,
    bool ActivityEvaluated, bool ActivityDetected, double GainReductionDb)
{
    public double GateReductionDb { get; init; }
    public bool IsolationActive { get; init; }
    public double Periodicity { get; init; }
    public double IsolationReductionDb { get; init; }
    public double AutomaticGainDb { get; init; }
}

public interface IMicrophoneProcessingControl
{
    MicrophoneProcessingSettings ProcessingSettings { get; }
    void UpdateProcessing(MicrophoneProcessingSettings settings);
}
