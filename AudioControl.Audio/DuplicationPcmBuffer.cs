using System.Buffers.Binary;
using AudioControl.Core;

namespace AudioControl.Audio;

// Each lane stores unscaled samples in the destination channel layout.
internal sealed class DuplicationPcmBuffer
{
    private readonly DuplicationFormat source;
    private readonly DuplicationFormat destination;
    private readonly float[] samples;
    private int head;
    private long phase;
    private bool previous;
    private float left;
    private float right;

    public DuplicationPcmBuffer(DuplicationFormat source, DuplicationFormat destination, int capacityFrames)
    {
        if (!source.Supported || !destination.Supported || capacityFrames <= 0 ||
            capacityFrames > destination.SampleRate / 5)
            throw new ArgumentOutOfRangeException(nameof(capacityFrames));

        this.source = source;
        this.destination = destination;
        Capacity = capacityFrames;
        samples = new float[capacityFrames * destination.Channels];
    }

    public int Capacity { get; }
    public int Count { get; private set; }
    public long Dropped { get; private set; }
    public long Missing { get; private set; }
    public long Overflows { get; private set; }
    public long Underflows { get; private set; }

    public void Add(ReadOnlySpan<byte> pcm, int frames, bool silent, bool discontinuity)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(frames);
        if (!silent && frames > pcm.Length / source.FrameBytes)
            throw new ArgumentException("Incomplete capture frame.", nameof(pcm));

        if (discontinuity)
        {
            previous = false;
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

            if (!previous)
            {
                Append(nextLeft, nextRight);
                phase = source.SampleRate;
                previous = true;
            }
            else
            {
                // Integer phase keeps the nominal conversion ratio across packet boundaries.
                while (phase <= destination.SampleRate)
                {
                    var fraction = (float)phase / destination.SampleRate;
                    Append(left + (nextLeft - left) * fraction, right + (nextRight - right) * fraction);
                    phase += source.SampleRate;
                }
                phase -= destination.SampleRate;
            }

            left = nextLeft;
            right = nextRight;
        }
        if (Dropped > droppedBefore)
            Overflows++;
    }

    public bool Take(Span<byte> pcm, ref DuplicationGainRamp gain)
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
            Encode(pcm.Slice(offset, width), samples[sample] * multiplier, destination);
            if (destination.Channels == 2)
                Encode(pcm.Slice(offset + width, width), samples[sample + 1] * multiplier, destination);
            head = (head + 1) % Capacity;
        }

        Count -= copied;
        if (copied == frames)
            return true;

        WriteSilence(pcm[(copied * destination.FrameBytes)..]);
        gain.Advance(frames - copied);
        previous = false;
        return false;
    }

    public void WriteSilence(Span<byte> pcm)
    {
        pcm.Clear();
        Missing += pcm.Length / destination.FrameBytes;
        Underflows++;
    }

    private void Append(float newLeft, float newRight)
    {
        if (Count == Capacity)
        {
            head = (head + 1) % Capacity;
            Count--;
            Dropped++;
        }

        var index = ((head + Count) % Capacity) * destination.Channels;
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
