using System.Buffers.Binary;
using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;
using NAudio.CoreAudioApi;

namespace AudioControl.Tests;

public sealed class DuplicationPcmTests
{
    [Theory]
    [InlineData(true, 1)]
    [InlineData(false, 1)]
    [InlineData(true, 2)]
    public void CaptureReleasesSilentOrInvalidPacketsWithoutReadingANullPointer(bool silent, int frames)
    {
        var client = new NullPacket(silent, (uint)frames);
        DuplicationClockSample? clock = new(1, 48000, 2);
        var buffer = new byte[MonoFloat.FrameBytes];
        if (silent && frames == 1)
        {
            Assert.Equal(1, WindowsDuplicationBackend.ReadPacket(client, MonoFloat, buffer, ref clock,
                out var wasSilent, out var discontinuity));
            Assert.True(wasSilent && discontinuity);
            Assert.Null(clock);
        }
        else
        {
            var failure = Assert.Throws<DuplicationFailure>(() =>
                WindowsDuplicationBackend.ReadPacket(client, MonoFloat, buffer, ref clock, out _, out _));
            Assert.Equal(DuplicationError.CaptureFailed, failure.Error);
        }
        Assert.Equal((uint)frames, client.Released);
    }

    private sealed class NullPacket(bool silent, uint size) : WindowsDuplicationBackend.IAudioCaptureClient
    {
        public uint Released { get; private set; }

        public int GetNextPacketSize(out uint frames)
        {
            frames = size;
            return 0;
        }

        public int GetBuffer(out nint data, out uint frames, out AudioClientBufferFlags flags,
            out ulong devicePosition, out ulong counterPosition)
        {
            data = 0;
            frames = size;
            flags = AudioClientBufferFlags.TimestampError | AudioClientBufferFlags.DataDiscontinuity;
            if (silent)
                flags |= AudioClientBufferFlags.Silent;
            devicePosition = counterPosition = 1;
            return 0;
        }

        public int ReleaseBuffer(uint frames)
        {
            Released += frames;
            return 0;
        }
    }

    private static readonly DuplicationFormat MonoFloat = new(48000, 1, 32, 32, PcmEncoding.Float);
    private static readonly DuplicationFormat StereoFloat = MonoFloat with { Channels = 2 };

    [Theory]
    [InlineData(16, 16, PcmEncoding.Integer)]
    [InlineData(24, 24, PcmEncoding.Integer)]
    [InlineData(32, 24, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Float)]
    public void IntegerAndFloatSamplesUseCorrectSignedEncoding(int bits, int validBits, PcmEncoding encoding)
    {
        var format = StereoFloat with { Bits = bits, ValidBits = validBits, Encoding = encoding };
        Assert.True(format.Supported);
        Span<byte> data = stackalloc byte[4];
        foreach (var sample in new[] { -1f, -0.5f, 0, 0.5f })
        {
            DuplicationPcmBuffer.Encode(data, sample, format);
            Assert.Equal(sample, DuplicationPcmBuffer.Decode(data, format));
        }
        if (validBits < bits)
            Assert.Equal(0, data[0]);
    }

    [Theory]
    [InlineData(44100, 2, 24, 24, PcmEncoding.Integer, 1, 3, 0)]
    [InlineData(48000, 1, 32, 32, PcmEncoding.Float, 3, 4, 0)]
    [InlineData(48000, 2, 32, 24, PcmEncoding.Integer, 1, 3, 1)]
    [InlineData(44100, 2, 32, 32, PcmEncoding.Float, 3, 3, 1)]
    public void ReadsNegotiatedNativeLayout(int rate, int channels, int bits, int validBits, PcmEncoding encoding,
        int subFormat, int mask, int extensible)
    {
        var expected = new DuplicationFormat(rate, channels, bits, validBits, encoding);
        WithFormat(expected, subFormat, mask, extensible != 0, pointer =>
            Assert.Equal(expected, WindowsDuplicationBackend.ReadFormat(pointer)));
    }

    [Theory]
    [InlineData(96000, 2, 32, 32, 3, 3, 8)]
    [InlineData(48000, 6, 32, 32, 3, 63, 24)]
    [InlineData(48000, 2, 8, 8, 1, 3, 2)]
    [InlineData(48000, 2, 32, 20, 1, 3, 8)]
    [InlineData(48000, 2, 32, 32, 9, 3, 8)]
    [InlineData(48000, 2, 32, 32, 3, 12, 8)]
    [InlineData(48000, 2, 32, 32, 3, 3, 4)]
    public void RejectsUnknownAndInconsistentNativeLayouts(int rate, int channels, int bits, int validBits,
        int subFormat, int mask, int blockAlignment)
    {
        WithFormat(new(rate, channels, bits, validBits, PcmEncoding.Integer), subFormat, mask, true, pointer =>
        {
            Marshal.WriteInt16(pointer, 12, (short)blockAlignment);
            Assert.Equal(DuplicationError.UnsupportedFormat,
                Assert.Throws<DuplicationFailure>(() => WindowsDuplicationBackend.ReadFormat(pointer)).Error);
        });
    }

    [Theory]
    [InlineData(44100, 48000)]
    [InlineData(48000, 44100)]
    public void ConvertsClockRatioAcrossUnevenPacketSizes(int sourceRate, int destinationRate)
    {
        var source = MonoFloat with { SampleRate = sourceRate };
        var destination = StereoFloat with { SampleRate = destinationRate };
        var pipe = new DuplicationPcmBuffer(source, destination, destinationRate / 5);
        var bytes = FloatBytes(Enumerable.Repeat(0.75f, sourceRate / 10).ToArray());
        var firstFrames = 257;
        pipe.Add(bytes.AsSpan(0, firstFrames * source.FrameBytes), firstFrames, false, false);
        pipe.Add(bytes.AsSpan(firstFrames * source.FrameBytes), sourceRate / 10 - firstFrames, false, false);
        var expected = (int)Math.Floor((sourceRate / 10 - 1) * (double)destinationRate / sourceRate) + 1;
        Assert.Equal(expected, pipe.Count);

        var result = new byte[expected * destination.FrameBytes];
        var gain = new DuplicationGainRamp(destination.SampleRate, 0.1f);
        pipe.Take(result, ref gain);
        foreach (var sample in ReadFloats(result))
            Assert.Equal(0.075f, sample, 6);
    }

    [Fact]
    public void InterpolatesAtFractionalPositionAndAveragesStereo()
    {
        var pipe = new DuplicationPcmBuffer(StereoFloat with { SampleRate = 44100 }, MonoFloat, 480);
        pipe.Add(FloatBytes(0, 0, 1, 0.5f, 0, 0), 3, false, false);
        var bytes = new byte[pipe.Count * MonoFloat.FrameBytes];
        var gain = new DuplicationGainRamp(MonoFloat.SampleRate, 0.1f);
        pipe.Take(bytes, ref gain);
        var samples = ReadFloats(bytes);
        Assert.Equal(0, samples[0]);
        Assert.Equal(0.075f * 44100 / 48000, samples[1], 6);
        Assert.Equal(0.075f * (1 - 40200f / 48000), samples[2], 6);
    }

    [Fact]
    public void SilenceIsZeroAndNonFiniteSamplesAreSafe()
    {
        var pipe = new DuplicationPcmBuffer(MonoFloat, MonoFloat, 10);
        pipe.Add(FloatBytes(float.NaN, float.PositiveInfinity, 2, -2), 4, false, false);
        pipe.Add([], 2, true, false);
        var bytes = new byte[8 * MonoFloat.FrameBytes];
        var gain = new DuplicationGainRamp(MonoFloat.SampleRate, 0.1f);
        pipe.Take(bytes, ref gain);
        Assert.Equal(new[] { 0, 0, 0.1f, -0.1f, 0, 0, 0, 0 }, ReadFloats(bytes));
        Assert.Equal(1, pipe.Underflows);
        Assert.Equal(2, pipe.Missing);
    }

    [Fact]
    public void OverflowDropsOldestFramesAndDiscontinuityRemovesStaleAudio()
    {
        var pipe = new DuplicationPcmBuffer(MonoFloat, MonoFloat, 3);
        pipe.Add(FloatBytes(1, 0.5f, -0.5f, -1), 4, false, false);
        Assert.Equal(3, pipe.Count);
        Assert.Equal(1, pipe.Overflows);
        Assert.Equal(1, pipe.Dropped);
        var output = new byte[MonoFloat.FrameBytes];
        var gain = new DuplicationGainRamp(MonoFloat.SampleRate, 0.1f);
        pipe.Take(output, ref gain);
        Assert.Equal(0.05f, ReadFloats(output)[0], 6);

        pipe.Add(FloatBytes(1), 1, false, true);
        Assert.Equal(3, pipe.Dropped);
        Assert.Equal(1, pipe.Overflows);
        Assert.Equal(1, pipe.Count);
        pipe.Take(output, ref gain);
        Assert.Equal(0.1f, ReadFloats(output)[0], 6);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void PrefillIsIntentionalAndStarvationFadesOutAndBackInOnce(int rate)
    {
        var format = StereoFloat with { SampleRate = rate };
        var block = rate / 100;
        var pipe = new DuplicationPcmBuffer(format, format, block * 3);
        var input = FloatBytes(Enumerable.Repeat(1f, 4 * block).ToArray());
        var output = new byte[block * format.FrameBytes];
        var gain = new DuplicationGainRamp(rate, 0.5f);

        pipe.Add(input, block / 2, false, false);
        Assert.False(pipe.RenderBlock(output, ref gain, block, false));
        Assert.Equal(0, pipe.Missing);
        Assert.Equal(0, pipe.Underflows);
        pipe.Add(input, block, false, false);
        Assert.True(pipe.RenderBlock(output, ref gain, block, false));
        Assert.False(pipe.RenderBlock(output, ref gain, block, true));
        var samples = ReadFloats(output);
        Assert.Equal(0.5f, samples[0]);
        Assert.InRange(samples[(block / 2 - 2) * 2], 0.001f, 0.01f);
        Assert.All(samples[((block / 2 - 1) * 2)..], sample => Assert.Equal(0, sample));
        Assert.False(pipe.RenderBlock(output, ref gain, block, false));
        Assert.Equal(1, pipe.Underflows);
        Assert.Equal(2 * block - block / 2, pipe.Missing);

        pipe.Add(input, block, false, false);
        Assert.True(pipe.RenderBlock(output, ref gain, block, false));
        var recovered = ReadFloats(output);
        for (var i = 0; i < block; i++)
        {
            Assert.Equal(0.5f * (i + 1) / block, recovered[i * 2], 6);
            Assert.Equal(recovered[i * 2], recovered[i * 2 + 1]);
        }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void DiscardingAudioRestartsTheRampWithoutBypassingMute(bool discontinuity)
    {
        var pipe = new DuplicationPcmBuffer(MonoFloat, MonoFloat, 480);
        var input = FloatBytes(Enumerable.Repeat(1f, 480).ToArray());
        var output = new byte[input.Length];
        var gain = new DuplicationGainRamp(48000, 0.8f);
        foreach (var target in new[] { 0.8f, 0f })
        {
            gain.Retarget(target);
            pipe.Add(input, 480, false, false);
            pipe.Add(input, 480, false, discontinuity);
            Assert.True(pipe.RenderBlock(output, ref gain, 480, false));
            var rendered = ReadFloats(output);
            Assert.Equal(target / 480, rendered[0], 6);
            Assert.Equal(target, rendered[^1]);
            Assert.All(rendered, sample => Assert.InRange(sample, 0f, target));
        }
    }

    [Fact]
    public void SustainedBackPressureKeepsCapacityAndAllocationsFixed()
    {
        var pipe = new DuplicationPcmBuffer(StereoFloat, StereoFloat, 9600);
        var input = new byte[480 * StereoFloat.FrameBytes];
        var output = new byte[240 * StereoFloat.FrameBytes];
        var gain = new DuplicationGainRamp(StereoFloat.SampleRate, 0.1f);
        pipe.Add(input, 480, false, false);
        pipe.Take(output, ref gain);
        var allocated = GC.GetAllocatedBytesForCurrentThread();
        // 300 seconds of input and 150 seconds of output under sustained pressure.
        for (var i = 0; i < 30_000; i++)
        {
            pipe.Add(input, 480, false, false);
            gain.Retarget(i % 2 == 0 ? 1f : 0f);
            pipe.Take(output, ref gain);
        }
        Assert.Equal(allocated, GC.GetAllocatedBytesForCurrentThread());
        Assert.Equal(9360, pipe.Count);
        Assert.True(pipe.Dropped > 7_000_000);
        Assert.Throws<ArgumentOutOfRangeException>(() => new DuplicationPcmBuffer(StereoFloat, StereoFloat, 9601));
    }

    private static void WithFormat(DuplicationFormat format, int subFormat, int mask, bool extensible, Action<nint> verify)
    {
        var pointer = Marshal.AllocCoTaskMem(40);
        try
        {
            Marshal.WriteInt16(pointer, extensible ? unchecked((short)0xfffe) : (short)subFormat);
            Marshal.WriteInt16(pointer, 2, (short)format.Channels);
            Marshal.WriteInt32(pointer, 4, format.SampleRate);
            Marshal.WriteInt32(pointer, 8, format.SampleRate * format.FrameBytes);
            Marshal.WriteInt16(pointer, 12, (short)format.FrameBytes);
            Marshal.WriteInt16(pointer, 14, (short)format.Bits);
            Marshal.WriteInt16(pointer, 16, extensible ? (short)22 : (short)0);
            Marshal.WriteInt16(pointer, 18, (short)format.ValidBits);
            Marshal.WriteInt32(pointer, 20, mask);
            Marshal.StructureToPtr(new Guid(subFormat, 0, 0x10, 0x80, 0, 0, 0xaa, 0, 0x38, 0x9b, 0x71), pointer + 24, false);
            verify(pointer);
        }
        finally { Marshal.FreeCoTaskMem(pointer); }
    }

    private static byte[] FloatBytes(params float[] values)
    {
        var bytes = new byte[values.Length * sizeof(float)];
        for (var i = 0; i < values.Length; i++)
            BinaryPrimitives.WriteSingleLittleEndian(bytes.AsSpan(i * sizeof(float)), values[i]);
        return bytes;
    }

    private static float[] ReadFloats(byte[] bytes) => Enumerable.Range(0, bytes.Length / sizeof(float))
        .Select(index => BinaryPrimitives.ReadSingleLittleEndian(bytes.AsSpan(index * sizeof(float)))).ToArray();
}
