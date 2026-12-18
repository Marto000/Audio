namespace AudioControl.Core;

public enum VirtualMicrophoneState { Idle, Preparing, Priming, Sending, Stopping, ReleasePending, Error }

public enum VirtualMicrophoneError { None, UnverifiedRoute, Busy, UnsupportedFormat, Capture, Output, TimedOut, Release, Authorization, BrokerUnavailable, Protocol }

public readonly record struct VirtualMicrophoneMetrics(double BufferedMs, double PaddingMs, double CorrectionPpm,
    double? DriftPpm, long DiscardedSourceFrames, long DiscardedOutputFrames, long SilentOutputFrames, double OldestMs);

public readonly record struct VirtualDriverMetrics(ulong Accepted, ulong Published, ulong Dropped, ulong Deficit,
    ulong Rejected, ulong Skipped, int Credits, int Queued);

public readonly record struct VirtualMicrophoneSnapshot(VirtualMicrophoneState State,
    VirtualMicrophoneError Error = VirtualMicrophoneError.None, VirtualMicrophoneMetrics Metrics = default,
    bool Proprietary = false, VirtualDriverMetrics? DriverMetrics = null)
{
    public bool Active => State is not (VirtualMicrophoneState.Idle or VirtualMicrophoneState.Error);
}

public interface IVirtualMicrophoneControl
{
    bool SimulationAvailable { get; }
    bool DriverAvailable => false;
    VirtualMicrophoneSnapshot VirtualSnapshot { get; }
    bool StartSimulation();
    bool StartDriver() => false;
    void Stop();
}
