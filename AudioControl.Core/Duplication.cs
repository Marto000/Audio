namespace AudioControl.Core;

public enum DuplicationState { Stopped, Preparing, Running, Stopping, Error }
public enum DuplicationError
{
    None, Disabled, InvalidEndpoints, SameEndpoint, Busy, UnsupportedEndpoint, UnsupportedFormat,
    SourceDisconnected, DestinationDisconnected, CaptureFailed, PlaybackFailed, InitializationFailed, Cancelled
}
public enum PcmEncoding { Integer, Float }

public readonly record struct DuplicationFormat(int SampleRate, int Channels, int Bits, int ValidBits, PcmEncoding Encoding)
{
    public int FrameBytes => Channels * (Bits / 8);

    public bool Supported => SampleRate is 44100 or 48000 && Channels is 1 or 2 &&
        (Encoding == PcmEncoding.Float
            ? Bits == 32 && ValidBits == 32
            : Encoding == PcmEncoding.Integer && Bits is 16 or 24 or 32 &&
              (ValidBits == Bits || Bits == 32 && ValidBits == 24));
}

public sealed record DuplicationRequest(string SourceId, string DestinationId);
public readonly record struct DuplicationResult(bool Started, DuplicationError Error = DuplicationError.None);
public readonly record struct DuplicationMetrics(
    int BufferedFrames, int CapacityFrames, long OverflowEvents, long UnderflowEvents,
    long DroppedFrames, long MissingFrames, TimeSpan RunningTime, int CaptureErrors, int PlaybackErrors);
public sealed record DuplicationSnapshot(DuplicationState State, DuplicationError Error = DuplicationError.None,
    DuplicationMetrics Metrics = default, DuplicationFormat? SourceFormat = null, DuplicationFormat? DestinationFormat = null);

public interface IAudioDuplication
{
    bool IsEnabled { get; }
    DuplicationSnapshot Snapshot { get; }
    Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default);
    Task StopAsync();
}
