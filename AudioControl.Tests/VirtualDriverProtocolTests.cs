using System.Buffers.Binary;
using AudioControl.Audio;
using static AudioControl.Audio.VirtualDriverProtocol;
using static AudioControl.Audio.VirtualDriverOperation;

namespace AudioControl.Tests;

public sealed class VirtualDriverProtocolTests
{
    [Fact]
    public void HeaderMatchesFixedLittleEndianVector()
    {
        var wire = new byte[MaximumBytes];
        var message = new VirtualDriverMessage(0x0807060504030201, 0x1817161514131211,
            0x2827262524232221, 0x2827262524232241, 2);
        var length = Write(wire, message, [0x01, 0x80, 0xff, 0x7f]);
        Assert.Equal("0100300000000000010203040506070811121314151617182122232425262728412223242526272802000000040000000180FF7F",
            Convert.ToHexString(wire.AsSpan(0, length)));
        Assert.True(TryRead(Submit, wire.AsSpan(0, length), out var decoded));
        Assert.Equal(message, decoded);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(480, false)]
    [InlineData(1, true)]
    [InlineData(480, true)]
    public void ExactLengthsAndSilence(int frames, bool silent)
    {
        var bytes = new byte[MaximumBytes + 1];
        var message = new VirtualDriverMessage(7, 1, 1, 1 + MaximumAge, frames, silent);
        var length = Write(bytes, message, new byte[silent ? 0 : frames * FrameBytes]);
        Assert.True(TryRead(Submit, bytes.AsSpan(0, length), out var decoded));
        Assert.Equal(message, decoded);
        Assert.False(TryRead(Submit, bytes.AsSpan(0, length - 1), out _));
        Assert.False(TryRead(Submit, bytes.AsSpan(0, length + 1), out _));
    }

    [Theory]
    [InlineData(0, 0)] // version
    [InlineData(2, 47)] // header size
    [InlineData(4, 2)] // reserved flag
    [InlineData(8, 0)] // generation
    [InlineData(16, 0)] // sequence
    [InlineData(24, 200)] // future relative to deadline
    [InlineData(32, 0)] // deadline
    [InlineData(40, 0)] // empty
    [InlineData(40, 481)] // oversized
    [InlineData(40, uint.MaxValue)] // multiplication overflow
    [InlineData(44, uint.MaxValue)] // payload overflow
    [InlineData(44, 1)] // odd/truncated
    public void RejectsInvalidFields(int offset, uint value)
    {
        var wire = new byte[HeaderBytes + 2];
        Write(wire, new(1, 1, 10, 100, 1), [1, 2]);
        if (offset is 0 or 2)
            BinaryPrimitives.WriteUInt16LittleEndian(wire.AsSpan(offset), (ushort)value);
        else
            BinaryPrimitives.WriteUInt32LittleEndian(wire.AsSpan(offset), value);
        Assert.False(TryRead(Submit, wire, out _));
    }

    [Fact]
    public void ControlsRequireCanonicalHeaderAndKnownOperation()
    {
        var wire = new byte[HeaderBytes];
        Write(wire, default);
        Assert.True(TryRead(Query, wire, out _));
        Assert.True(TryRead(Arm, wire, out _));
        Assert.False(TryRead(Revoke, wire, out _));
        Assert.False(TryRead(Submit, wire, out _));
        Assert.False(TryRead((VirtualDriverOperation)0x804, wire, out _));
        Write(wire, new(42, 0, 0, 0));
        Assert.True(TryRead(Revoke, wire, out _));
        Assert.False(TryRead(Query, wire, out _));
        Assert.False(TryRead(Arm, wire, out _));
        for (var i = 4; i < HeaderBytes; i++)
        {
            Write(wire, default);
            wire[i] = 1;
            Assert.False(TryRead(Query, wire, out _));
        }
    }

    [Fact]
    public void RejectsEveryTruncationAndExcessiveAge()
    {
        var wire = new byte[MaximumBytes];
        Write(wire, new(1, 1, 1, 1 + MaximumAge, FramesPerPacket), new byte[PacketBytes]);
        for (var length = 0; length < wire.Length; length++)
            Assert.False(TryRead(Submit, wire.AsSpan(0, length), out _));
        BinaryPrimitives.WriteUInt64LittleEndian(wire.AsSpan(32), MaximumAge + 2);
        Assert.False(TryRead(Submit, wire, out _));
        BinaryPrimitives.WriteUInt64LittleEndian(wire.AsSpan(24), ulong.MaxValue);
        Assert.False(TryRead(Submit, wire, out _));
    }

    [Fact]
    public void DeterministicMalformedCorpusNeverThrowsOrAcceptsUnknownVersion()
    {
        var random = new Random(842);
        var bytes = new byte[MaximumBytes * 2];
        for (var i = 0; i < 10_000; i++)
        {
            random.NextBytes(bytes);
            bytes[0] = 0xff;
            var length = random.Next(bytes.Length + 1);
            Assert.False(TryRead((VirtualDriverOperation)(0x800 + i % 5), bytes.AsSpan(0, length), out _));
        }
    }
}
