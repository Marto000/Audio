using System.Runtime.CompilerServices;
using System.Buffers.Binary;
using System.Diagnostics;
using AudioControl.Core;

namespace AudioControl.Audio;

internal readonly record struct MicrophonePacket(int Frames, int Bytes, bool Silent = false,
    bool Discontinuity = false, int Occupied = 0, bool TimestampError = false,
    DuplicationClockSample? Clock = null);

internal sealed class MicrophoneSignal(MicrophoneFormat format, int capacity, bool neuralAvailable = false, bool echoAvailable = false,
    IProcessedAudioSink? sink = null, Action<Task>? retiring = null, Func<bool, EchoStream>? createEcho = null,
    Func<bool, NeuralStream>? createNeural = null, IDuplicationCapture? syntheticEcho = null)
{
    private readonly double scale = Math.ScaleB(1, 1 - format.ValidBits);
    private readonly MicrophoneProcessingChain chain = new(format.SampleRate, format.Channels, neuralAvailable: neuralAvailable,
        retiring: retiring, createNeural: createNeural);
    private readonly float[]? processed = sink is null ? null : new float[capacity * format.Channels];
    private Levels input;
    private Levels output;
    private long samples;
    private int occupied;
    private double processingMilliseconds;
    private double maxPacketMilliseconds;
    private long sanitizedSamples;
    private long timestampErrors;
    private bool activityEvaluated;
    private bool activityDetected;
    private double reductionGain = 1;

    public long Received { get; private set; }
    public long Dropped { get; private set; }
    public long Discontinuities { get; private set; }

    private EchoStream? echo;
    private bool echoRequested;

    public void Clear()
    {
        StopEcho();
        chain.Reset();
        if (processed is not null)
            Array.Clear(processed);
    }

    private void StopEcho()
    {
        if (echo is null)
            return;
        echo.Dispose();
        retiring?.Invoke(echo.Completion);
        echo = null;
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    public void Measure(ReadOnlySpan<byte> buffer, MicrophonePacket packet, MicrophoneProcessingSettings? settings = null)
    {
        if (packet.Frames <= 0)
            return;

        settings ??= MicrophoneProcessingSettings.Default;
        var start = Stopwatch.GetTimestamp();
        Received += packet.Frames;
        if (packet.TimestampError)
            timestampErrors++;
        if (packet.Discontinuity)
        {
            Discontinuities++;
            ResetHistory();
        }
        occupied = Math.Max(occupied, Math.Clamp(packet.Occupied, 0, capacity));

        if (packet.Frames > capacity || (!packet.Silent &&
            (packet.Bytes != packet.Frames * format.FrameBytes || packet.Bytes > buffer.Length)))
        {
            Dropped += packet.Frames;
            ResetHistory();
            return;
        }

        echoRequested = echoAvailable && settings.EchoCancellation;
        if (echoRequested && !packet.Silent && format.SampleRate == 48000 && format.Channels == 1)
        {
            var live = Received > packet.Frames;
            echo ??= createEcho?.Invoke(live) ?? new EchoStream(live);
            echo.Begin(packet, syntheticEcho);
        }
        else
            StopEcho();
        chain.Configure(settings, !packet.Silent);
        activityEvaluated = settings.HasActivity;
        if (echo is not null || settings.HasEffects || settings.HasActivity || chain.FadingOut)
            MeasureProcessed(buffer, packet, settings.HasEffects || chain.FadingOut);
        else if (!packet.Silent)
        {
            var stride = format.Bits / 8;
            var positiveFullScale = format.Float ? 1 : 1 - scale;
            Levels bypass = default;
            for (var offset = 0; offset < packet.Bytes; offset += stride)
            {
                var value = Decode(buffer.Slice(offset, stride));
                bypass.Add(value, positiveFullScale);
                if (processed is not null)
                    processed[offset / stride] = Limit(value);
            }
            input.Merge(bypass);
            output.Merge(bypass);
        }

        if (processed is not null)
        {
            var block = processed.AsSpan(0, packet.Frames * format.Channels);
            if (packet.Silent)
                block.Clear();
            try { sink!.Write(block, packet); }
            finally { block.Clear(); }
        }
        activityDetected = chain.ActivityDetected;
        samples += (long)packet.Frames * format.Channels;
        var duration = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        processingMilliseconds += duration;
        maxPacketMilliseconds = Math.Max(maxPacketMilliseconds, duration);
    }

    [MethodImpl(MethodImplOptions.AggressiveOptimization)]
    private void MeasureProcessed(ReadOnlySpan<byte> buffer, MicrophonePacket packet, bool effectsEnabled)
    {
        if (packet.Silent)
            chain.ClearSamples();
        Span<double> frame = stackalloc double[2];
        frame = frame[..format.Channels];
        var stride = format.Bits / 8;
        var offset = 0;
        var positiveFullScale = format.Float ? 1 : 1 - scale;
        var outputFullScale = effectsEnabled ? 1 : positiveFullScale;
        for (var index = 0; index < packet.Frames; index++)
        {
            for (var channel = 0; channel < frame.Length; channel++)
            {
                var value = packet.Silent ? 0 : Decode(buffer.Slice(offset, stride));
                offset += stride;
                frame[channel] = value;
                input.Add(value, positiveFullScale);
            }

            // Keep malformed finite Float32 peaks out of long-lived filter state.
            // Retain original metering and stereo balance, even outside nominal full scale.
            if (effectsEnabled && format.Float)
            {
                var magnitude = frame.Length == 1 ? Math.Abs(frame[0]) : Math.Max(Math.Abs(frame[0]), Math.Abs(frame[1]));
                if (magnitude > 4)
                {
                    for (var channel = 0; channel < frame.Length; channel++)
                        frame[channel] *= 4 / magnitude;
                }
            }
            if (echo is not null) frame[0] = echo.Process(frame[0], packet, index);
            chain.Process(frame);
            reductionGain = Math.Min(reductionGain, chain.ReductionGain);
            for (var channel = 0; channel < frame.Length; channel++)
            {
                output.Add(frame[channel], outputFullScale);
                if (processed is not null)
                    processed[index * frame.Length + channel] = Limit(frame[channel]);
            }
        }
        frame.Clear();
    }

    private static float Limit(double value) => double.IsFinite(value) ? (float)Math.Clamp(value, -1, 1) : 0;

    private void ResetHistory()
    {
        sink?.Invalidate();
        Clear();
        activityDetected = false;
    }

    private double Decode(ReadOnlySpan<byte> sample)
    {
        if (format.Float)
        {
            var value = BinaryPrimitives.ReadSingleLittleEndian(sample);
            if (float.IsFinite(value))
                return value;
            sanitizedSamples++;
            return 0;
        }

        int valueInContainer = format.Bits switch
        {
            16 => BinaryPrimitives.ReadInt16LittleEndian(sample),
            24 => (sample[0] | sample[1] << 8 | sample[2] << 16) << 8 >> 8,
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample)
        };
        var valid = valueInContainer >> (format.Bits - format.ValidBits);
        return valid * scale;
    }

    public MicrophoneSnapshot Publish(MicrophoneSnapshot snapshot, TimeSpan elapsed)
    {
        var result = snapshot with
        {
            Elapsed = elapsed, Rms = input.Rms(samples), Peak = input.Peak, Clipped = input.Clipped,
            Received = Received, Dropped = Dropped, Discontinuities = Discontinuities,
            Occupied = occupied, Capacity = capacity, ProcessingMilliseconds = processingMilliseconds,
            WindowAudioMilliseconds = samples * 1000d / (format.Channels * format.SampleRate),
            MaxPacketMilliseconds = maxPacketMilliseconds, SanitizedSamples = sanitizedSamples,
            TimestampErrors = timestampErrors,
            Echo = echo?.Status ?? (!echoRequested ? EchoStatus.Off :
                format.SampleRate == 48000 && format.Channels == 1 ? EchoStatus.Waiting : EchoStatus.Unsupported),
            Suppression = chain.Suppression,
            Processing = new(output.Rms(samples), output.Peak, output.Clipped, activityEvaluated,
                activityDetected, reductionGain < 1 ? -20 * Math.Log10(reductionGain) : 0)
            {
                IsolationActive = chain.IsolationActive,
                Periodicity = chain.Periodicity,
                IsolationReductionDb = chain.IsolationActive ? -20 * Math.Log10(chain.IsolationGain) : 0,
                AutomaticGainDb = 20 * Math.Log10(chain.AutomaticGain),
                GateReductionDb = chain.GateGain < 1 ? -20 * Math.Log10(chain.GateGain) : 0
            }
        };
        input = output = default;
        maxPacketMilliseconds = processingMilliseconds = 0;
        reductionGain = 1;
        samples = occupied = 0;
        return result;
    }

    private struct Levels
    {
        private double sumSquares;
        public double Peak { get; private set; }
        public bool Clipped { get; private set; }

        public void Add(double value, double positiveFullScale)
        {
            Clipped |= value <= -1 || value >= positiveFullScale;
            Peak = Math.Max(Peak, Math.Abs(value));
            sumSquares += value * value;
        }

        public void Merge(Levels values)
        {
            sumSquares += values.sumSquares;
            Peak = Math.Max(Peak, values.Peak);
            Clipped |= values.Clipped;
        }

        public readonly double Rms(long count) => count == 0 ? 0 : Math.Sqrt(sumSquares / count);
    }
}
