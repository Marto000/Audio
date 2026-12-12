using AudioControl.Core;

namespace AudioControl.Audio;

internal readonly record struct DuplicationLatencySettings(int TargetMs, double Proportional, double Integral)
{
    public const int BufferMs = 200;

    public static DuplicationLatencySettings For(DuplicationLatencyProfile profile) => profile switch
    {
        DuplicationLatencyProfile.Low => new(25, 85, 2.0),
        DuplicationLatencyProfile.Stable => new(65, 50, 0.9),
        _ => new(45, 70, 1.5)
    };
}

internal sealed class DuplicationDriftController(DuplicationLatencySettings settings, bool enabled)
{
    public const double LimitPpm = 1250;
    private const double SlewPpmPerSecond = 200;
    private double integral;
    private double? previousDrift;
    private double filteredOccupancy = settings.TargetMs;

    public double CorrectionPpm { get; private set; }
    public DuplicationCompensationState State { get; private set; } =
        enabled ? DuplicationCompensationState.BufferOnly : DuplicationCompensationState.Disabled;

    public void Update(double occupancyWithoutDelayMs, double elapsedSeconds, double? relativeDriftPpm, bool primed)
    {
        if (!enabled || !primed || elapsedSeconds <= 0)
            return;

        var dt = Math.Min(elapsedSeconds, 0.5);
        filteredOccupancy += Math.Min(dt / 1.5, 1) * (occupancyWithoutDelayMs - filteredOccupancy);
        var error = settings.TargetMs - filteredOccupancy;
        var bias = relativeDriftPpm ?? 0;
        // Transfer the learned rate between clock feed-forward and buffer feedback.
        // A clock dropout must not discard the rate, or count it twice on reacquisition.
        if (previousDrift is double lost && !relativeDriftPpm.HasValue)
            integral = Math.Clamp(integral + lost, -LimitPpm, LimitPpm);
        else if (!previousDrift.HasValue && relativeDriftPpm.HasValue)
            integral -= Math.Clamp(integral, Math.Min(0, bias), Math.Max(0, bias));
        previousDrift = relativeDriftPpm;

        var proposedIntegral = Math.Clamp(integral + error * settings.Integral * dt, -LimitPpm, LimitPpm);
        var proportional = settings.Proportional * error;
        var proposed = bias + proportional + proposedIntegral;
        if ((proposed <= LimitPpm || error < 0) && (proposed >= -LimitPpm || error > 0))
            integral = proposedIntegral;

        var desired = bias + proportional + integral;
        var target = Math.Clamp(desired, -LimitPpm, LimitPpm);
        var step = SlewPpmPerSecond * dt;
        CorrectionPpm += Math.Clamp(target - CorrectionPpm, -step, step);
        State = Math.Abs(desired) >= LimitPpm - 0.5 ? DuplicationCompensationState.Limited :
            relativeDriftPpm.HasValue ? DuplicationCompensationState.ClockAndBuffer : DuplicationCompensationState.BufferOnly;
    }

    public void Reset()
    {
        integral = 0;
        previousDrift = null;
        CorrectionPpm = 0;
        filteredOccupancy = settings.TargetMs;
        State = enabled ? DuplicationCompensationState.BufferOnly : DuplicationCompensationState.Disabled;
    }
}
