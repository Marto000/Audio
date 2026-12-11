namespace AudioControl.Core;

public enum DuplicationState { Stopped, Preparing, Running, Stopping, Error, Partial, InterventionRequired }
public enum DuplicationError
{
    None, Disabled, InvalidEndpoints, SameEndpoint, DuplicateDestination, TooManyDestinations, Busy,
    UnsupportedEndpoint, UnsupportedFormat, SourceDisconnected, DestinationDisconnected, CaptureFailed,
    PlaybackFailed, InitializationFailed, NoActiveDestinations, Cancelled,
    ProcessUnsupported, ProcessIdentityChanged, ProcessActivationFailed, ProcessActivationTimeout, ProcessRouteConflict,
    InitializationTimeout, WorkerTimeout, AudioServiceUnavailable, FormatChanged, AccessDenied, SystemSuspended, Closed
}
public enum DuplicationStopReason { None, Requested, Cancelled, NoDestinations, Fault, Suspended, Closing }
public enum DuplicationComponent { Engine, Source, Destination }
public enum DuplicationOperation { Selection, Acquire, Open, Start, Read, Write, Validate, Release, Stop, Recovery }

public readonly record struct DuplicationFault(DuplicationError Error, DuplicationComponent Component,
    DuplicationOperation Operation, int? NativeCode = null);
public readonly record struct DuplicationDiagnostic(DuplicationState State, DuplicationFault Fault,
    DuplicationStopReason Reason, bool? Recovered = null);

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

public sealed record DuplicationDestination(string EndpointId, DuplicationVolume Volume, int DelayMs = 0);
public sealed record DuplicationRequest(string SourceId, IReadOnlyList<DuplicationDestination> Destinations,
    DuplicationVolume GeneralVolume, DuplicationLatencyProfile LatencyProfile = DuplicationLatencyProfile.Balanced,
    bool AutomaticCompensation = true, ProcessLoopbackIdentity? Application = null);
public readonly record struct DuplicationResult(bool Started, DuplicationError Error = DuplicationError.None);
public readonly record struct DuplicationMetrics(
    int BufferedFrames, int CapacityFrames, long OverflowEvents, long UnderflowEvents,
    long DroppedFrames, long MissingFrames, int PlaybackErrors);
public sealed record DuplicationDestinationSnapshot(string EndpointId, DuplicationState State,
    DuplicationError Error = DuplicationError.None, DuplicationFormat? Format = null, DuplicationMetrics Metrics = default,
    DuplicationSynchronizationMetrics Synchronization = default, DuplicationFault? Fault = null);
public sealed record DuplicationSnapshot(DuplicationState State, IReadOnlyList<DuplicationDestinationSnapshot> Destinations,
    DuplicationError Error = DuplicationError.None, DuplicationFormat? SourceFormat = null,
    TimeSpan RunningTime = default, int CaptureErrors = 0, DuplicationClockMetrics SourceClock = default,
    DuplicationStopReason StopReason = DuplicationStopReason.None, DuplicationFault? Fault = null,
    bool ResourcesInUse = false, bool CanRestart = true);

public interface IAudioDuplication
{
    bool IsEnabled { get; }
    int MaxDestinations { get; }
    bool SupportsApplicationCapture => false;
    DuplicationSnapshot Snapshot { get; }
    Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default);
    Task StopAsync();
    Task CloseAsync() => StopAsync();
    Task StopDestinationAsync(string endpointId);
}
