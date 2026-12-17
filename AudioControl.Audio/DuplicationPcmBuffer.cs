using System.Buffers.Binary;
using AudioControl.Core;

namespace AudioControl.Audio;

// Each lane stores unscaled samples in the destination channel layout.
internal sealed class DuplicationPcmBuffer
{
    private readonly DuplicationFormat source;
    private readonly DuplicationFormat destination;
    private const long PhaseScale = 1_000_000;
    private readonly float[] samples;
    private readonly ulong[]? admissions;
    private readonly long destinationPhase;
    private readonly double inverseDestinationPhase;
    private long step;
    private int head;
    private bool resumeAfterGap;
    private bool fadeAfterDiscard;
    private long phase;
    private ulong previousAdmission;
    private bool previous;
    private float left;
    private float right;

    public DuplicationPcmBuffer(DuplicationFormat source, DuplicationFormat destination, int capacityFrames, int delayMs = 0, bool trackAdmission = false)
    {
        if (!source.Supported || !destination.Supported || capacityFrames <= 0 ||
            delayMs is < 0 or > DuplicationSynchronizationLimits.MaximumDelayMs ||
            capacityFrames > destination.SampleRate * (DuplicationLatencySettings.BufferMs + delayMs) / 1000)
            throw new ArgumentOutOfRangeException(nameof(capacityFrames));

        this.source = source;
        this.destination = destination;
        Capacity = capacityFrames;
        destinationPhase = destination.SampleRate * PhaseScale;
        inverseDestinationPhase = 1d / destinationPhase;
        step = source.SampleRate * PhaseScale;
        samples = new float[capacityFrames * destination.Channels];
        admissions = trackAdmission ? new ulong[capacityFrames] : null;
    }

    public int Capacity { get; }
    public int Count { get; private set; }
    public long Dropped { get; private set; }
    public long Missing { get; private set; }
    public long Overflows { get; private set; }
    public long Underflows { get; private set; }

    public ulong OldestAdmission => admissions?[head] ?? 0;
    public ulong PreviousAdmission => previous ? previousAdmission : 0;

    public void ResetInterpolation()
    {
        left = right = 0;
        previousAdmission = 0;
        phase = 0;
        previous = false;
    }

    public void Clear()
    {
        Dropped += Count;
        Count = head = 0;
        resumeAfterGap = fadeAfterDiscard = false;
        ResetInterpolation();
        Array.Clear(samples);
        if (admissions is not null)
            Array.Clear(admissions);
    }

    public void SetCorrection(double ppm)
    {
        var correction = double.IsFinite(ppm) ? Math.Clamp(ppm, -DuplicationDriftController.LimitPpm, DuplicationDriftController.LimitPpm) : 0;
        step = (long)Math.Round(source.SampleRate * PhaseScale / (1 + correction * 1e-6));
    }

    public void Add(ReadOnlySpan<byte> pcm, int frames, bool silent, bool discontinuity, ulong admission = 0)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        if (!silent && frames > pcm.Length / source.FrameBytes)
            throw new ArgumentException("Incomplete capture frame.", nameof(pcm));

        if (discontinuity)
        {
            previous = false;
            fadeAfterDiscard = true;
            Dropped += Count;
            Count = 0;
            head = 0;
        }

        var droppedBefore = Dropped;
        var width = source.Bits / 8;
        for (var index = 0; index < frames; index++)
        {
            var offset = index * source.FrameBytes;
            var nextLeft = silent ? 0 : Decode(pcm.Slice(offset, width), source);
            var nextRight = silent || source.Channels == 1 ? nextLeft : Decode(pcm.Slice(offset + width, width), source);

            if (!previous || (step == destinationPhase && phase == destinationPhase))
            {
                Append(nextLeft, nextRight, admission);
                phase = step;
                previous = true;
            }
            else
            {
                // The new step affects the interval after the next output, without clearing the phase.
                while (phase <= destinationPhase)
                {
                    var fraction = (float)(phase * inverseDestinationPhase);
                    Append(left + (nextLeft - left) * fraction, right + (nextRight - right) * fraction, previousAdmission);
                    phase += step;
                }
                phase -= destinationPhase;
            }

            left = nextLeft;
            right = nextRight;
            previousAdmission = admission;
        }
        if (Dropped > droppedBefore)
        {
            Overflows++;
            fadeAfterDiscard = true;
        }
    }

    public bool RenderBlock(Span<byte> pcm, ref DuplicationGainRamp gain, int prefillFrames, bool primed)
    {
        var frames = pcm.Length / destination.FrameBytes;
        if (!primed && Count < Math.Max(prefillFrames, frames))
        {
            // Expected prefill is not a buffer underrun. Count only outstanding dropout silence.
            pcm.Clear();
            if (resumeAfterGap)
                Missing += frames;
            gain.Advance(frames);
            return false;
        }

        if (resumeAfterGap || fadeAfterDiscard)
            gain.FadeIn();
        fadeAfterDiscard = false;
        var fadeOut = Count < frames ? Math.Min(Count, destination.SampleRate / 500) : 0;
        resumeAfterGap = !Take(pcm, ref gain, fadeOut);
        return !resumeAfterGap;
    }

    public bool Take(Span<byte> pcm, ref DuplicationGainRamp gain) => Take(pcm, ref gain, 0);

    private bool Take(Span<byte> pcm, ref DuplicationGainRamp gain, int fadeOut)
    {
        if (pcm.Length % destination.FrameBytes != 0)
            throw new ArgumentException("Incomplete render frame.", nameof(pcm));

        var frames = pcm.Length / destination.FrameBytes;
        var copied = Math.Min(Count, frames);
        var width = destination.Bits / 8;
        for (var index = 0; index < copied; index++)
        {
            var offset = index * destination.FrameBytes;
            var sample = head * destination.Channels;
            var multiplier = gain.Next();
            if (index >= copied - fadeOut)
                multiplier *= (copied - index - 1) / (float)fadeOut;
            Encode(pcm.Slice(offset, width), samples[sample] * multiplier, destination);
            if (destination.Channels == 2)
                Encode(pcm.Slice(offset + width, width), samples[sample + 1] * multiplier, destination);
            if (++head == Capacity)
                head = 0;
        }

        Count -= copied;
        if (copied == frames)
            return true;

        pcm[(copied * destination.FrameBytes)..].Clear();
        Missing += frames - copied;
        Underflows++;
        gain.Advance(frames - copied);
        previous = false;
        return false;
    }

    private void Append(float newLeft, float newRight, ulong admission)
    {
        if (Count == Capacity)
        {
            if (++head == Capacity)
                head = 0;
            Count--;
            Dropped++;
        }

        var tail = head + Count;
        if (tail >= Capacity)
            tail -= Capacity;
        if (admissions is not null)
            admissions[tail] = admission;
        var index = tail * destination.Channels;
        if (destination.Channels == 1)
            samples[index] = (newLeft + newRight) * 0.5f;
        else
        {
            samples[index] = newLeft;
            samples[index + 1] = newRight;
        }
        Count++;
    }

    internal static float Decode(ReadOnlySpan<byte> sample, DuplicationFormat format)
    {
        if (format.Encoding == PcmEncoding.Float)
        {
            var value = BinaryPrimitives.ReadSingleLittleEndian(sample);
            return LimitSample(value);
        }

        var bits = format.Bits;
        var raw = bits switch
        {
            16 => BinaryPrimitives.ReadInt16LittleEndian(sample),
            24 => (sample[0] | sample[1] << 8 | (sbyte)sample[2] << 16),
            _ => BinaryPrimitives.ReadInt32LittleEndian(sample)
        };
        return (float)((raw >> (bits - format.ValidBits)) / (double)(1L << (format.ValidBits - 1)));
    }

    internal static void Encode(Span<byte> sample, float value, DuplicationFormat format)
    {
        value = LimitSample(value);
        if (format.Encoding == PcmEncoding.Float)
        {
            BinaryPrimitives.WriteSingleLittleEndian(sample, value == 0f ? 0f : value);
            return;
        }

        var scale = 1L << (format.ValidBits - 1);
        var raw = (int)(Math.Clamp((long)Math.Round(value * (double)scale), -scale, scale - 1) <<
            (format.Bits - format.ValidBits));
        if (format.Bits == 16)
            BinaryPrimitives.WriteInt16LittleEndian(sample, (short)raw);
        else if (format.Bits == 32)
            BinaryPrimitives.WriteInt32LittleEndian(sample, raw);
        else
        {
            sample[0] = (byte)raw;
            sample[1] = (byte)(raw >> 8);
            sample[2] = (byte)(raw >> 16);
        }
    }

    private static float LimitSample(float value) => float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
}
