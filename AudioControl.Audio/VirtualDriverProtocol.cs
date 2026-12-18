using System.Buffers.Binary;

namespace AudioControl.Audio;

// The operation is supplied separately, like an IOCTL code. All wire values are little endian.
internal enum VirtualDriverOperation { Query = 0x800, Arm, Submit, Revoke, RefreshRoute }
internal enum VirtualDriverResult { Ok, Denied, InvalidMessage, InvalidState, Expired, Full, Cancelled, NotReady }

internal readonly record struct VirtualDriverMessage(ulong Generation, ulong Sequence, ulong Admission,
    ulong Deadline, int Frames = 0, bool Silent = false);

internal static class VirtualDriverProtocol
{
    public const ushort Version = 1;
    public const int HeaderBytes = 48;
    public const int FramesPerPacket = 480;
    public const int FrameBytes = 2;
    public const int PacketBytes = FramesPerPacket * FrameBytes;
    public const int MaximumBytes = HeaderBytes + PacketBytes;
    public const int StatusBytes = 112;
    public const ulong Period = 100_000; // 10 ms in 100 ns units
    public const ulong MaximumAge = 10 * Period;
    public const ulong ProducerLease = 5 * Period;
    public const ulong RouteLease = 50 * Period;

    public static bool TryRead(VirtualDriverOperation operation, ReadOnlySpan<byte> bytes,
        out VirtualDriverMessage message)
    {
        message = default;
        if (bytes.Length is < HeaderBytes or > MaximumBytes ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes) != Version ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[2..]) != HeaderBytes)
            return false;

        var flags = BinaryPrimitives.ReadUInt32LittleEndian(bytes[4..]);
        var generation = BinaryPrimitives.ReadUInt64LittleEndian(bytes[8..]);
        var sequence = BinaryPrimitives.ReadUInt64LittleEndian(bytes[16..]);
        var admission = BinaryPrimitives.ReadUInt64LittleEndian(bytes[24..]);
        var deadline = BinaryPrimitives.ReadUInt64LittleEndian(bytes[32..]);
        var frames = BinaryPrimitives.ReadUInt32LittleEndian(bytes[40..]);
        var payload = BinaryPrimitives.ReadUInt32LittleEndian(bytes[44..]);
        if (operation == VirtualDriverOperation.Submit)
        {
            if (flags > 1 || generation == 0 || sequence == 0 || frames is 0 or > FramesPerPacket ||
                deadline <= admission || deadline - admission > MaximumAge ||
                payload != (flags == 1 ? 0u : frames * FrameBytes) || bytes.Length != HeaderBytes + payload)
                return false;
        }
        else
        {
            if (operation is not (VirtualDriverOperation.Query or VirtualDriverOperation.Arm or VirtualDriverOperation.Revoke or VirtualDriverOperation.RefreshRoute) ||
                bytes.Length != HeaderBytes || flags != 0 || sequence != 0 || admission != 0 ||
                deadline != 0 || frames != 0 || payload != 0 ||
                (operation is VirtualDriverOperation.Revoke or VirtualDriverOperation.RefreshRoute ? generation == 0 : generation != 0))
                return false;
        }
        message = new(generation, sequence, admission, deadline, (int)frames, flags == 1);
        return true;
    }

    public static int Write(Span<byte> bytes, VirtualDriverMessage message, ReadOnlySpan<byte> pcm = default)
    {
        if (pcm.Length > PacketBytes || bytes.Length < HeaderBytes + pcm.Length)
            throw new ArgumentException("Message buffer size.");
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, Version);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[2..], HeaderBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], message.Silent ? 1u : 0u);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], message.Generation);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], message.Sequence);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[24..], message.Admission);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[32..], message.Deadline);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[40..], checked((uint)message.Frames));
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[44..], (uint)pcm.Length);
        pcm.CopyTo(bytes[HeaderBytes..]);
        return HeaderBytes + pcm.Length;
    }
}
