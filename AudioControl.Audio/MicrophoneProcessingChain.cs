using AudioControl.Core;

namespace AudioControl.Audio;

// Owned by one capture worker. Samples are borrowed for one frame and never retained here.
internal sealed class MicrophoneProcessingChain(int sampleRate, int channels)
{
    private readonly MicrophoneNoiseReduction noise = new(sampleRate, channels);
    private readonly MicrophoneActivity activity = new(sampleRate);
    private readonly MicrophoneDynamics dynamics = new(sampleRate);
    private MicrophoneProcessingSettings settings = MicrophoneProcessingSettings.Default;

    public bool ActivityDetected => settings.HasActivity && activity.Active;
    public double ReductionGain => dynamics.ReductionGain;

    public void Configure(MicrophoneProcessingSettings next)
    {
        if (ReferenceEquals(settings, next))
            return;

        if (settings.HasEffects && !next.HasEffects)
            Reset();
        else if (settings.HasActivity && !next.HasActivity && activity.GateSettled)
            activity.Reset();
        activity.Configure(next.ActivityThresholdDb, next.GateEnabled);
        dynamics.Configure(next);
        settings = next;
    }

    public void Reset()
    {
        noise.Reset();
        activity.Reset();
        dynamics.Reset();
    }

    public void Process(Span<double> frame)
    {
        if (settings.NoiseReductionEnabled || !noise.IsBypassed)
            noise.Process(frame, settings.NoiseReductionEnabled ? settings.NoiseIntensity : 0, smoothBypass: true);
        if (settings.HasActivity || !activity.GateSettled)
            activity.Process(frame);
        if (settings.HasDynamics || !dynamics.DynamicsSettled)
            dynamics.Process(frame);
    }
}
