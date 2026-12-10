using System.Buffers.Binary;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class DuplicationGainTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(10, 0.1)]
    [InlineData(50, 0.5)]
    [InlineData(100, 1)]
    [InlineData(-300, 0)]
    [InlineData(300, 1)]
    [InlineData(double.NaN, 0)]
    [InlineData(double.PositiveInfinity, 0)]
    [InlineData(double.NegativeInfinity, 0)]
    public void NormalizesVolumeAndPreservesItAcrossMute(double value, double expected)
    {
        var control = new DuplicationVolume(DuplicationVolume.SafeDestinationPercent);
        control.SetPercent(value);
        Assert.Equal((float)expected, control.Level.Gain);
        control.ToggleMute();
        Assert.True(control.Level.IsMuted);
        Assert.Equal(0f, control.Level.Gain);
        Assert.Equal((int)(expected * 100), control.Level.Percent);
        control.ToggleMute();
        Assert.Equal((float)expected, control.Level.Gain);
    }

    [Fact]
    public void ConcurrentWritesKeepBothFieldsAndTheFinalValue()
    {
        var control = new DuplicationVolume(10);
        Parallel.Invoke(
            () => { for (var i = 0; i < 10_000; i++) control.ToggleMute(); },
            () => { for (var i = 0; i < 10_000; i++) control.SetPercent(i % 101); },
            () =>
            {
                for (var i = 0; i < 10_000; i++)
                    Assert.InRange(control.Level.Percent, 0, 100);
            });

        Assert.Equal(new DuplicationLevel(0, false), control.Level);
        control.SetPercent(50);
        Assert.Equal(new DuplicationLevel(50, false), control.Level);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void RampsReachTheTargetInTenMillisecondsEvenWhenTheTargetIsReadAgain(int rate)
    {
        var frames = rate / 100;
        var ramp = new DuplicationGainRamp(rate, 0.1f);
        ramp.Retarget(1);
        for (var i = 1; i <= frames; i++)
        {
            ramp.Retarget(1);
            var expected = 0.1f + 0.9f * i / frames;
            Assert.InRange(Math.Abs(expected - ramp.Next()), 0f, 0.000001f);
        }
        Assert.Equal(1, ramp.Next());

        ramp.Retarget(0);
        ramp.Advance(frames - 1);
        Assert.Equal(0, ramp.Next());
        Assert.Equal(0, ramp.Next());
    }

    [Fact]
    public void RetargetingContinuesFromTheLastOutputFrame()
    {
        var ramp = new DuplicationGainRamp(48000, 0f);
        ramp.Retarget(1f);
        ramp.Advance(239);
        Assert.Equal(0.5f, ramp.Next(), 6);
        ramp.Retarget(0f);
        Assert.Equal(0.5f - 0.5f / 480, ramp.Next(), 6);
        ramp.Retarget(0.25f);
        Assert.InRange(ramp.Next(), 0.49f, 0.5f);
        ramp.Advance(479);
        Assert.Equal(0.25f, ramp.Next());

        ramp.Retarget(float.NaN);
        ramp.Advance(480);
        Assert.Equal(0f, ramp.Next());
        ramp.Retarget(float.PositiveInfinity);
        Assert.Equal(0f, ramp.Next());
        ramp.Retarget(50);
        ramp.Advance(480);
        Assert.Equal(1f, ramp.Next());
    }

    [Fact]
    public void BufferedFramesFollowTheLatestGainWithoutChangingTheOriginalOrAnotherCopy()
    {
        var format = new DuplicationFormat(48000, 2, 32, 32, PcmEncoding.Float);
        var source = new byte[960 * format.FrameBytes];
        for (var offset = 0; offset < source.Length; offset += format.FrameBytes)
        {
            BinaryPrimitives.WriteSingleLittleEndian(source.AsSpan(offset), 1f);
            BinaryPrimitives.WriteSingleLittleEndian(source.AsSpan(offset + sizeof(float)), -1f);
        }
        var original = source.ToArray();
        var first = new DuplicationPcmBuffer(format, format, 960);
        var second = new DuplicationPcmBuffer(format, format, 960);
        first.Add(source, 960, false, false);
        second.Add(source, 960, false, false);

        var reduced = new DuplicationGainRamp(48000, 1f);
        reduced.Retarget(0f);
        var constant = new DuplicationGainRamp(48000, 0.1f);
        var render = new byte[source.Length];
        first.Take(render, ref reduced);
        for (var frame = 0; frame < 480; frame++)
        {
            var bytes = render.AsSpan(frame * format.FrameBytes, format.FrameBytes);
            var expected = 1f - (frame + 1) / 480f;
            Assert.Equal(expected, BinaryPrimitives.ReadSingleLittleEndian(bytes), 6);
            Assert.Equal(-expected, BinaryPrimitives.ReadSingleLittleEndian(bytes[sizeof(float)..]), 6);
        }
        Assert.All(render[(480 * format.FrameBytes)..], sample => Assert.Equal(0, sample));

        second.Take(render, ref constant);
        Assert.Equal(0.1f, BinaryPrimitives.ReadSingleLittleEndian(render), 6);
        Assert.Equal(-0.1f, BinaryPrimitives.ReadSingleLittleEndian(render.AsSpan(sizeof(float))), 6);
        Assert.Equal(original, source);
    }

    [Theory]
    [InlineData(16, 16, PcmEncoding.Integer)]
    [InlineData(24, 24, PcmEncoding.Integer)]
    [InlineData(32, 24, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Integer)]
    [InlineData(32, 32, PcmEncoding.Float)]
    public void PcmAtUnityClampsAndInvalidValuesBecomeDigitalSilence(int bits, int validBits, PcmEncoding encoding)
    {
        var format = new DuplicationFormat(48000, 1, bits, validBits, encoding);
        Span<byte> data = stackalloc byte[format.FrameBytes];
        DuplicationPcmBuffer.Encode(data, float.MaxValue, format);
        Assert.InRange(DuplicationPcmBuffer.Decode(data, format), 0.9999f, 1f);
        DuplicationPcmBuffer.Encode(data, float.MinValue, format);
        Assert.Equal(-1f, DuplicationPcmBuffer.Decode(data, format));
        foreach (var value in new[] { float.NaN, float.PositiveInfinity, float.NegativeInfinity, -0f })
        {
            DuplicationPcmBuffer.Encode(data, value, format);
            Assert.All(data.ToArray(), sample => Assert.Equal(0, sample));
        }

        DuplicationPcmBuffer.Encode(data, -1f, format);
        var pipe = new DuplicationPcmBuffer(format, format, 1);
        pipe.Add(data, 1, false, false);
        var gain = new DuplicationGainRamp(48000, 0.5f);
        pipe.Take(data, ref gain);
        Assert.Equal(-0.5f, DuplicationPcmBuffer.Decode(data, format));
    }
}
