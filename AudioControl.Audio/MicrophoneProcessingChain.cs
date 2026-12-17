using System.Runtime.CompilerServices;
using AudioControl.Core;

namespace AudioControl.Audio;

// Owned by one capture worker. Samples are borrowed for one frame and never retained here.
internal sealed class MicrophoneProcessingChain(int sampleRate, int channels, IMicrophoneActivityEstimator? estimator = null, bool neuralAvailable = false,
    Action<Task>? retiring = null, Func<bool, NeuralStream>? createNeural = null)
{
    private readonly MicrophoneHighPass highPass = new(sampleRate);
    private readonly MicrophoneNoiseReduction noise = new(sampleRate, channels);
    private readonly MicrophoneActivity activity = new(sampleRate, estimator);
    private readonly MicrophoneDynamics dynamics = new(sampleRate);
    private bool effectsEnabled;
    private bool activityEnabled;
    private MicrophoneProcessingSettings settings = MicrophoneProcessingSettings.Default;

    public bool IsolationActive => noise.Isolating;
    public double Periodicity => noise.Periodicity;
    public double IsolationGain => noise.MidGain;
    public bool FadingOut => !effectsEnabled && !noise.IsBypassed;
    public bool ActivityDetected => settings.HasActivity && activity.Active;
    public double ReductionGain => dynamics.ReductionGain;
    public double GateGain => activity.GateGain;
    public double AutomaticGain => dynamics.AutomaticGain;

    private NeuralStream? neural;
    private bool running;
    public SuppressionStatus Suppression => settings.Suppression == SuppressionMode.Conventional
        ? SuppressionStatus.Off : !neuralAvailable || sampleRate != 48000 || channels != 1
        ? SuppressionStatus.Unsupported : neural?.Status ?? SuppressionStatus.Fallback;

    private void StopNeural()
    {
        if (neural is null)
            return;
        neural.Dispose();
        retiring?.Invoke(neural.Completion);
        neural = null;
    }

    public void Configure(MicrophoneProcessingSettings next, bool audible = true)
    {
        if (!audible || !next.NoiseReductionEnabled || next.VoiceIsolationEnabled)
            StopNeural();
        else if (neuralAvailable && sampleRate == 48000 && channels == 1 && next.Suppression != SuppressionMode.Conventional)
            neural ??= createNeural?.Invoke(running) ?? new NeuralStream(running);
        if (ReferenceEquals(settings, next))
            return;

        if (settings.HasEffects && !next.HasEffects)
        {
            highPass.Reset();
            if (!noise.Isolating)
                noise.Reset();
            activity.Reset();
            dynamics.Reset();
        }
        else if (settings.HasActivity && !next.HasActivity && activity.GateSettled)
            activity.Reset();
        noise.SetIsolation(next.VoiceIsolationEnabled);
        highPass.Configure(next.HighPassEnabled, next.HighPassHz);
        activity.Configure(next.ActivityThresholdDb, next.GateEnabled, next.GateDepthDb, next.GateHoldMs);
        dynamics.Configure(next);
        effectsEnabled = next.HasEffects;
        activityEnabled = next.HasActivity;
        settings = next;
    }

    public void Reset()
    {
        StopNeural();
        running = false;
        highPass.Reset();
        noise.Reset();
        activity.Reset();
        dynamics.Reset();
    }

    // WASAPI silence must not replay samples from the filter memories. Keep envelope timing.
    public void ClearSamples()
    {
        StopNeural();
        running = false;
        highPass.ClearSamples();
        noise.ClearSamples();
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Process(Span<double> frame)
    {
        running = true;
        if (settings.HighPassEnabled || !highPass.Bypassed)
            highPass.Process(frame);
        double raw = neural is null ? 0 : frame[0];
        if (noise.Isolating || settings.NoiseReductionEnabled || !noise.IsBypassed)
            noise.Process(frame, noise.Isolating ? settings.VoiceIsolationIntensity :
                settings.NoiseReductionEnabled ? settings.NoiseIntensity : 0, smoothBypass: true);
        if (neural is not null)
            frame[0] = neural.Process(raw, frame[0], settings.Suppression);
        if (activityEnabled || !activity.GateSettled)
            activity.Process(frame);
        if (effectsEnabled)
            dynamics.Process(frame, noise.AllowBoost && (!settings.GateEnabled || activity.Active));
    }
}

// One-pole, unity gain at Nyquist. The two integrators never mix channels.
internal sealed class MicrophoneHighPass(int sampleRate)
{
    private readonly double smoothing = 1 - Math.Exp(-1d / (sampleRate * 0.008));
    private double coefficient, target, mix, wet;
    private double left, right;

    public bool Bypassed => mix == 0;

    public void Configure(bool enabled, double cutoff)
    {
        var g = Math.Tan(Math.PI * cutoff / sampleRate);
        target = g / (1 + g);
        if (Bypassed)
            coefficient = target;
        wet = enabled ? 1 : 0;
    }

    public void ClearSamples() => left = right = 0;

    public void Reset()
    {
        ClearSamples();
        coefficient = target;
        mix = 0;
    }

    public void Process(Span<double> frame)
    {
        coefficient += smoothing * (target - coefficient);
        mix += smoothing * (wet - mix);
        if (wet == 0 && mix < 1e-6)
        {
            Reset();
            return;
        }
        frame[0] = Filter(frame[0], ref left);
        if (frame.Length == 2)
            frame[1] = Filter(frame[1], ref right);
    }

    private double Filter(double sample, ref double state)
    {
        var delta = coefficient * (sample - state);
        var low = state + delta;
        state = low + delta;
        if (Math.Abs(state) < 1e-16)
            state = 0;
        return sample - mix * low;
    }
}
