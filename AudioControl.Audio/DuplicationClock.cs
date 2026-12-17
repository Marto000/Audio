using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal readonly record struct DuplicationClockSample(ulong Position, ulong Frequency, ulong Timestamp100ns);

internal interface IDuplicationDeviceClock
{
    DuplicationClockSample? ReadClock() => null;
}

internal static class DuplicationTime
{
    public const ulong UnitsPerSecond = 10_000_000;
    private static readonly double UnitsPerTick = UnitsPerSecond / (double)Stopwatch.Frequency;
    public static ulong Now => (ulong)(Stopwatch.GetTimestamp() * UnitsPerTick);
}

// Fits elapsed device time against a common monotonic clock. Positions from different
// endpoints have independent origins and cannot be subtracted directly.
internal sealed class DuplicationClockEstimator(int sampleRate)
{
    private DuplicationClockSample anchor;
    private DuplicationClockSample last;
    private ulong lastProgress;
    private double? drift;
    private double jitter;
    private DuplicationClockState state;
    private const ulong StaleAfter = 12_500_000;
    private const ulong Window = 40_000_000;

    public void Observe(DuplicationClockSample? reading, ulong now)
    {
        if (reading is not { } sample)
            return;

        if (sample.Frequency == 0 || sample.Timestamp100ns == 0 ||
            Math.Abs((double)now - sample.Timestamp100ns) > 3 * DuplicationTime.UnitsPerSecond)
        {
            Reset(DuplicationClockState.Invalid);
            return;
        }

        if (last.Frequency == 0)
        {
            Begin(sample, now);
            return;
        }

        if (sample.Frequency != last.Frequency || sample.Position < last.Position ||
            sample.Timestamp100ns < last.Timestamp100ns ||
            (sample.Timestamp100ns == last.Timestamp100ns && sample.Position != last.Position))
        {
            Reset(DuplicationClockState.Invalid);
            return;
        }

        if (sample.Position == last.Position)
        {
            if (now - lastProgress > StaleAfter)
            {
                state = DuplicationClockState.Invalid;
                drift = null;
            }
            return;
        }

        if (now - lastProgress > StaleAfter)
        {
            Begin(sample, now);
            return;
        }

        var elapsed = (sample.Timestamp100ns - last.Timestamp100ns) / (double)DuplicationTime.UnitsPerSecond;
        var deviceElapsed = (sample.Position - last.Position) / (double)sample.Frequency;
        var residual = Math.Abs(deviceElapsed - elapsed * (1 + (drift ?? 0) * 1e-6)) * 1000;
        jitter = 0.9 * jitter + 0.1 * residual;
        if (residual > 50 || jitter > 12)
        {
            Reset(DuplicationClockState.Invalid);
            return;
        }

        last = sample;
        lastProgress = now;
        var span = sample.Timestamp100ns - anchor.Timestamp100ns;
        if (span < Window)
            return;

        var ratio = (sample.Position - anchor.Position) / (double)sample.Frequency *
            (DuplicationTime.UnitsPerSecond / (double)span);
        var estimate = (ratio - 1) * 1e6;
        anchor = sample;
        if (Math.Abs(estimate) > 10_000)
        {
            Reset(DuplicationClockState.Invalid);
            return;
        }

        drift = drift is double previous ? previous + 0.25 * (estimate - previous) : estimate;
        state = DuplicationClockState.Reliable;
    }

    public DuplicationClockMetrics Read(ulong now)
    {
        var current = state;
        if (last.Frequency != 0 && now - lastProgress > StaleAfter)
            current = DuplicationClockState.Invalid;
        var validDrift = current == DuplicationClockState.Reliable ? drift : null;
        return new(current, last.Position, last.Frequency, last.Timestamp100ns,
            validDrift is double ppm ? sampleRate * (1 + ppm * 1e-6) : null,
            validDrift, last.Frequency != 0 ? jitter : null);
    }

    internal static double? RelativeDrift(DuplicationClockMetrics source, DuplicationClockMetrics destination) =>
        source.DriftPpm is double sourcePpm && destination.DriftPpm is double destinationPpm
            ? ((1 + destinationPpm * 1e-6) / (1 + sourcePpm * 1e-6) - 1) * 1e6 : null;

    public void Reset(DuplicationClockState resetState = DuplicationClockState.Acquiring)
    {
        anchor = last = default;
        lastProgress = 0;
        drift = null;
        jitter = 0;
        state = resetState;
    }

    private void Begin(DuplicationClockSample sample, ulong now)
    {
        Reset();
        anchor = last = sample;
        lastProgress = now;
    }
}
