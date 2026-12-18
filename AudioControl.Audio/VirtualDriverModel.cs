using System.Buffers.Binary;
using static AudioControl.Audio.VirtualDriverProtocol;

namespace AudioControl.Audio;

// Capabilities issued by the test host. Reference identity models trusted authentication;
// neither these capabilities nor the monitor constitute a Windows security boundary.
internal sealed class VirtualDriverPeer;
internal sealed class VirtualDriverHandle;

internal readonly record struct VirtualDriverCapture(uint PacketNumber, ulong FirstSampleTime,
    int SuppliedFrames, int SilentFrames, ulong? OldestAdmission);

// One simulated adapter. All state changes, including publication and revocation, are
// serialized. Copies under the monitor are bounded to one packet. No asynchronous I/O.
internal sealed class VirtualDriverModel
{
    private sealed class Slot
    {
        public readonly byte[] Pcm = new byte[PacketBytes];
        public int Frames;
        public int Offset;
        public ulong Admission;
        public ulong Deadline;
        public bool Silent;

        public void Clear()
        {
            Array.Clear(Pcm);
            Frames = Offset = 0;
            Admission = Deadline = 0;
            Silent = false;
        }
    }

    private static long nextInstance;
    private readonly ulong instance = (ulong)Interlocked.Increment(ref nextInstance);
    private readonly object gate = new();
    private readonly VirtualDriverPeer authority, producerPeer, brokerPeer, consumerPeer;
    private readonly Slot[] slots = [new(), new()];
    private VirtualDriverHandle? producer, consumer;
    private bool available = true, running;
    private bool approved, used, armed;
    private CancellationToken lifetime;
    private ulong now = 1, runStart, pausedAt, readPackets, generation, handleGeneration, sequence, routeUntil, leaseUntil;
    private int head, count, queued;
    private ulong accepted, published, dropped, underrun, overrun, skipped;

    public VirtualDriverModel(VirtualDriverPeer authority, VirtualDriverPeer producer,
        VirtualDriverPeer broker, VirtualDriverPeer consumer)
    {
        if (new[] { authority, producer, broker, consumer }.Distinct().Count() != 4 ||
            authority is null || producer is null || broker is null || consumer is null)
            throw new ArgumentException("Distinct trusted identities required.");
        this.authority = authority;
        producerPeer = producer;
        brokerPeer = broker;
        consumerPeer = consumer;
    }

    public VirtualDriverHandle? OpenProducer(VirtualDriverPeer caller, VirtualDriverPeer broker)
    {
        lock (gate)
        {
            if (!available || caller != producerPeer || broker != brokerPeer || producer is not null)
                return null;
            used = false;
            handleGeneration = 0;
            return producer = new();
        }
    }

    public VirtualDriverHandle? OpenConsumer(VirtualDriverPeer caller)
    {
        lock (gate)
        {
            if (!available || caller != consumerPeer || consumer is not null)
                return null;
            runStart = now;
            readPackets = 0;
            running = true;
            return consumer = new();
        }
    }

    // Only the trusted host models a fresh explicit confirmation, after both sides open.
    public bool Approve(VirtualDriverPeer caller, VirtualDriverHandle writer, VirtualDriverHandle reader)
    {
        lock (gate)
        {
            if (caller != authority || !available || !running || producer != writer || consumer != reader ||
                writer is null || reader is null || used || approved)
                return false;
            approved = true;
            routeUntil = now + RouteLease;
            return true;
        }
    }

    public bool RefreshRoute(VirtualDriverPeer caller, VirtualDriverHandle writer)
    {
        lock (gate)
        {
            if (caller != authority || producer != writer || writer is null)
                return false;
            Observe();
            if (!armed)
                return false;
            routeUntil = now + RouteLease;
            return true;
        }
    }

    public void AdvanceTo(VirtualDriverPeer caller, ulong time)
    {
        lock (gate)
        {
            if (caller != authority)
                return;
            if (time < now || time > ulong.MaxValue - RouteLease)
            {
                available = false;
                Revoke();
                producer = consumer = null;
                running = false;
                return;
            }
            now = time;
            Observe();
        }
    }

    public void SetAvailable(VirtualDriverPeer caller, bool value)
    {
        lock (gate)
        {
            if (caller != authority || available == value)
                return;
            Revoke();
            producer = consumer = null;
            running = false;
            available = value;
        }
    }

    public void InvalidateRoute(VirtualDriverPeer caller, VirtualDriverHandle writer)
    {
        lock (gate)
            if (caller == authority && producer == writer && writer is not null)
                Revoke();
    }

    public void CloseProducer(VirtualDriverPeer caller, VirtualDriverPeer broker, VirtualDriverHandle handle)
    {
        lock (gate)
        {
            if (!OwnsProducer(caller, broker, handle))
                return;
            Revoke();
            producer = null;
        }
    }

    public void CloseConsumer(VirtualDriverPeer caller, VirtualDriverHandle handle)
    {
        lock (gate)
        {
            if (caller != consumerPeer || consumer != handle || handle is null)
                return;
            Revoke();
            consumer = null;
            running = false;
            readPackets = 0;
        }
    }

    public bool SetConsumerRunning(VirtualDriverPeer caller, VirtualDriverHandle handle, bool value)
    {
        lock (gate)
        {
            if (!available || caller != consumerPeer || consumer != handle || handle is null)
                return false;
            if (running == value)
                return true;
            if (value)
                runStart += now - pausedAt;
            else
            {
                pausedAt = now;
                Revoke();
            }
            running = value;
            return true;
        }
    }

    public VirtualDriverResult Exchange(VirtualDriverPeer caller, VirtualDriverPeer broker,
        VirtualDriverHandle handle, VirtualDriverOperation operation, ReadOnlySpan<byte> request,
        Span<byte> response, CancellationToken cancellation = default)
    {
        lock (gate)
        {
            if (response.Length == StatusBytes)
                response.Clear();
            if (!OwnsProducer(caller, broker, handle))
                return VirtualDriverResult.Denied;
            Observe();
            if (response.Length != StatusBytes || !TryRead(operation, request, out var message))
                return Reject(VirtualDriverResult.InvalidMessage);
            if (cancellation.IsCancellationRequested)
                return Reject(VirtualDriverResult.Cancelled);

            VirtualDriverResult result;
            switch (operation)
            {
                case VirtualDriverOperation.Query:
                    result = VirtualDriverResult.Ok;
                    break;
                case VirtualDriverOperation.Arm:
                    if (!approved || used || !running || !available || generation == ulong.MaxValue)
                        return Reject(VirtualDriverResult.InvalidState);
                    approved = false;
                    used = armed = true;
                    handleGeneration = ++generation;
                    sequence = 0;
                    lifetime = cancellation;
                    leaseUntil = now + ProducerLease;
                    result = VirtualDriverResult.Ok;
                    break;
                case VirtualDriverOperation.Submit:
                    result = Submit(message, request[HeaderBytes..], cancellation);
                    break;
                case VirtualDriverOperation.Revoke:
                    if (handleGeneration != message.Generation)
                        return Reject(VirtualDriverResult.InvalidState);
                    Revoke();
                    result = VirtualDriverResult.Ok;
                    break;
                default:
                    return Reject(VirtualDriverResult.InvalidMessage);
            }

            if (result == VirtualDriverResult.Ok)
                WriteStatus(response);
            return result;
        }
    }

    private VirtualDriverResult Submit(VirtualDriverMessage message, ReadOnlySpan<byte> pcm, CancellationToken token)
    {
        if (!armed)
            return VirtualDriverResult.InvalidState;
        if (message.Generation != generation || sequence == ulong.MaxValue || message.Sequence != sequence + 1 ||
            message.Admission > now)
            return Reject(VirtualDriverResult.InvalidMessage);
        if (now >= message.Deadline)
            return Reject(VirtualDriverResult.Expired);
        if (count == slots.Length)
        {
            overrun += (uint)message.Frames;
            return Reject(VirtualDriverResult.Full);
        }

        var slot = slots[(head + count) % slots.Length];
        slot.Clear();
        pcm.CopyTo(slot.Pcm);
        if (token.IsCancellationRequested || lifetime.IsCancellationRequested)
        {
            slot.Clear();
            return Reject(VirtualDriverResult.Cancelled);
        }
        slot.Frames = message.Frames;
        slot.Admission = message.Admission;
        slot.Deadline = message.Deadline;
        slot.Silent = message.Silent;
        count++;
        queued += message.Frames;
        accepted += (uint)message.Frames;
        sequence = message.Sequence;
        leaseUntil = now + ProducerLease;
        return VirtualDriverResult.Ok;
    }

    // The consumer endpoint has no control IOCTLs. Public render is an unrelated sink.
    public static bool DiscardRender(ReadOnlySpan<byte> pcm) =>
        pcm.Length is > 0 and <= FramesPerPacket * 4 && pcm.Length % 4 == 0;

    public VirtualDriverResult ReadCapture(VirtualDriverPeer caller, VirtualDriverHandle handle,
        Span<byte> pcm, out VirtualDriverCapture packet)
    {
        lock (gate)
        {
            packet = default;
            if (pcm.Length != PacketBytes)
                return VirtualDriverResult.InvalidMessage;
            pcm.Clear();
            if (!available || caller != consumerPeer || consumer != handle || handle is null)
                return VirtualDriverResult.Denied;
            if (!running)
                return VirtualDriverResult.NotReady;
            Observe();
            var due = (now - runStart) / Period;
            if (due <= readPackets)
                return VirtualDriverResult.NotReady;
            if (due - readPackets > 1)
            {
                skipped += (due - readPackets - 1) * FramesPerPacket;
                Purge();
            }
            readPackets = due;
            var copied = 0;
            var silent = 0;
            ulong? oldest = null;
            while (armed && count > 0 && copied < FramesPerPacket)
            {
                var slot = slots[head];
                var frames = Math.Min(FramesPerPacket - copied, slot.Frames - slot.Offset);
                if (slot.Silent)
                    silent += frames;
                else
                    slot.Pcm.AsSpan(slot.Offset * FrameBytes, frames * FrameBytes).CopyTo(pcm[(copied * FrameBytes)..]);
                oldest = oldest is null ? slot.Admission : Math.Min(oldest.Value, slot.Admission);
                slot.Offset += frames;
                copied += frames;
                queued -= frames;
                if (slot.Offset == slot.Frames)
                {
                    slot.Clear();
                    head = (head + 1) % slots.Length;
                    count--;
                }
            }

            // Cancellation may arrive during the bounded copy, without acquiring the monitor.
            if (armed && lifetime.IsCancellationRequested)
            {
                dropped += (uint)copied;
                copied = silent = 0;
                oldest = null;
                pcm.Clear();
                Revoke();
            }
            published += (uint)copied;
            underrun += (uint)(FramesPerPacket - copied);
            packet = new(unchecked((uint)(due - 1)), runStart + (due - 1) * Period,
                copied, silent + FramesPerPacket - copied, oldest);
            return VirtualDriverResult.Ok;
        }
    }

    private bool OwnsProducer(VirtualDriverPeer caller, VirtualDriverPeer broker, VirtualDriverHandle handle) =>
        available && caller == producerPeer && broker == brokerPeer && producer == handle && handle is not null;

    private void Observe()
    {
        if ((approved || armed) && now >= routeUntil ||
            armed && (now >= leaseUntil || lifetime.IsCancellationRequested))
        {
            Revoke();
            return;
        }
        for (var i = 0; i < count; i++)
            if (now >= slots[(head + i) % slots.Length].Deadline)
            {
                Revoke();
                return;
            }
    }

    private VirtualDriverResult Reject(VirtualDriverResult result)
    {
        Revoke();
        return result;
    }

    private void Purge()
    {
        dropped += (uint)queued;
        foreach (var slot in slots)
            slot.Clear();
        head = count = queued = 0;
    }

    private void Revoke()
    {
        // Any invalidation consumes the attempt, even before ARM.
        used = producer is not null;
        approved = armed = false;
        lifetime = default;
        routeUntil = leaseUntil = 0;
        Purge();
    }

    private void WriteStatus(Span<byte> bytes)
    {
        var elapsed = consumer is null ? 0 : (running ? now : pausedAt) - runStart;
        var position = elapsed / 10_000_000 * 48_000 + elapsed % 10_000_000 * 48_000 / 10_000_000;
        BinaryPrimitives.WriteUInt16LittleEndian(bytes, VirtualDriverProtocol.Version);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes[2..], StatusBytes);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[4..], (running ? 1u : 0u) | (armed ? 2u : 0u));
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[8..], instance);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[16..], handleGeneration);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[24..], armed ? (uint)((slots.Length - count) * FramesPerPacket) : 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes[28..], (uint)queued);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[32..], position);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[40..], now);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[48..], accepted);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[56..], published);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[64..], dropped);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[72..], underrun);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[80..], overrun);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[88..], skipped);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[96..], routeUntil);
        BinaryPrimitives.WriteUInt64LittleEndian(bytes[104..], leaseUntil);
    }
}
