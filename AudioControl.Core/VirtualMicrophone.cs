namespace AudioControl.Core;

public enum VirtualMicrophoneState { Idle, Preparing, Priming, Sending, Stopping, ReleasePending, Error }

public enum VirtualMicrophoneError { None, UnverifiedRoute, Busy, UnsupportedFormat, Capture, Output, TimedOut, Release }

public readonly record struct VirtualMicrophoneMetrics(double BufferedMs, double PaddingMs, double CorrectionPpm,
    double? DriftPpm, long DiscardedSourceFrames, long DiscardedOutputFrames, long SilentOutputFrames, double OldestMs);

public readonly record struct VirtualMicrophoneSnapshot(VirtualMicrophoneState State,
    VirtualMicrophoneError Error = VirtualMicrophoneError.None, VirtualMicrophoneMetrics Metrics = default)
{
    public bool Active => State is not (VirtualMicrophoneState.Idle or VirtualMicrophoneState.Error);
}

public interface IVirtualMicrophoneControl
{
    bool SimulationAvailable { get; }
    VirtualMicrophoneSnapshot VirtualSnapshot { get; }
    bool StartSimulation();
    void Stop();
}
