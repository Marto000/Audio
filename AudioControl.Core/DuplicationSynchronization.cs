namespace AudioControl.Core;

public enum DuplicationLatencyProfile { Low, Balanced, Stable }

public static class DuplicationSynchronizationLimits
{
    public const int MaximumDelayMs = 150;
}
public enum DuplicationClockState { Unavailable, Acquiring, Reliable, Invalid }
public enum DuplicationCompensationState { Disabled, BufferOnly, ClockAndBuffer, Limited }

public readonly record struct DuplicationClockMetrics(DuplicationClockState State, ulong Position = 0,
    ulong Frequency = 0, ulong Timestamp100ns = 0, double? EffectiveSampleRate = null,
    double? DriftPpm = null, double? JitterMs = null);

public readonly record struct DuplicationSynchronizationMetrics(
    DuplicationClockMetrics Clock, DuplicationCompensationState State, double CorrectionPpm,
    double? RelativeDriftPpm, long Discontinuities,
    double BufferMs, double? NativePaddingMs, double? StreamMaximumMs, double ProcessingMs,
    bool Primed, double TargetBufferMs)
{
    public double? EstimatedQueuedPlaybackMs => Primed && NativePaddingMs is double padding
        ? BufferMs + padding : null;
}
