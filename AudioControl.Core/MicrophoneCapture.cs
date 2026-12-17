namespace AudioControl.Core;

public enum EchoStatus { Off, Waiting, Hybrid, Nlms, Unsupported }

public enum MicrophoneState { Idle, Preparing, Capturing, Stopping, ReleasePending, Error }

public enum MicrophoneError
{
    None, Busy, Unavailable, Disabled, AccessDenied, UnsupportedFormat, FormatChanged,
    AudioServiceUnavailable, InitializationFailed, CaptureFailed, ReleaseFailed, TimedOut, PowerNotificationsUnavailable
}

public readonly record struct MicrophoneFormat(int SampleRate, int Channels, int Bits, int ValidBits, bool Float, uint ChannelMask = 0)
{
    public int FrameBytes => Channels * (Bits / 8);

    public bool Supported => SampleRate is >= 8000 and <= 192000 && Channels is 1 or 2 &&
        (Float ? Bits == 32 && ValidBits == 32 : Bits is 16 or 24 or 32 && ValidBits >= 2 && ValidBits <= Bits);
}

public readonly record struct MicrophoneSnapshot(
    MicrophoneState State = MicrophoneState.Idle, MicrophoneError Error = MicrophoneError.None,
    int Code = 0, MicrophoneFormat? Format = null, TimeSpan Elapsed = default,
    double Rms = 0, double Peak = 0, bool Clipped = false, long Received = 0, long Dropped = 0,
    long Discontinuities = 0, int Occupied = 0, int Capacity = 0, double ProcessingMilliseconds = 0)
{
    public bool IsSimulation { get; init; }
    public long SanitizedSamples { get; init; }
    public long TimestampErrors { get; init; }
    public double WindowAudioMilliseconds { get; init; }
    public double MaxPacketMilliseconds { get; init; }
    public EchoStatus Echo { get; init; }
    public SuppressionStatus Suppression { get; init; }
    public MicrophoneProcessingMetrics Processing { get; init; }
    public bool ResourcesInUse => State is MicrophoneState.Preparing or MicrophoneState.Capturing
        or MicrophoneState.Stopping or MicrophoneState.ReleasePending;
}

public interface IMicrophoneCapture
{
    bool Enabled { get; }
    MicrophoneSnapshot Snapshot { get; }
    bool Start(string? endpointId);
    void Stop();
    void SetSuspended(bool suspended);
    Task CloseAsync();
}
