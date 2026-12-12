namespace AudioControl.Core;

public sealed record EndpointDiagnostics(int SampleRate = 0, int Channels = 0, int Bits = 0,
    int ValidBits = 0, string? Encoding = null, double? DefaultPeriodMs = null,
    double? MinimumPeriodMs = null, int? ErrorCode = null);
