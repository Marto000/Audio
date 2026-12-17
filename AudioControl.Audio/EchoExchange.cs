namespace AudioControl.Audio;

// Single producer (synchronized reference) and single native worker. One exchange
// per endpoint epoch. Neither side waits or overwrites a frame owned by the other.
internal sealed class EchoExchange
{
    internal const int Hop = EchoPlaybackReference.Hop;
    internal const int Reserve = 2;
    private const int Capacity = FrameQueue.Capacity;
    private readonly float[][] requests = new float[Capacity][];
    private readonly long[] ids = new long[Capacity];
    private readonly int[] delays = new int[Capacity];
    private readonly FrameQueue replies = new();
    private readonly EchoSelector selector = new();
    private readonly float[] history = new float[Reserve * Hop], native = new float[Hop];
    private readonly int[] talk = new int[Reserve];
    private long sequence, head, tail;

    private readonly AutoResetEvent? pending;
    public EchoExchange(AutoResetEvent? pending = null)
    {
        this.pending = pending;
        for (int i = 0; i < Capacity; ++i) requests[i] = new float[2 * Hop];
    }

    public bool Active => selector.Active;
    public int Drops { get; private set; }
    public int Received { get; private set; }

    public void Render(ReadOnlySpan<float> reference, int delay, ReadOnlySpan<float> mic,
        ReadOnlySpan<float> nlms, int doubleTalk, Span<float> output)
    {
        if (mic.Length != Hop || nlms.Length != Hop || output.Length != Hop ||
            (!reference.IsEmpty && reference.Length != Hop)) throw new ArgumentException("Expected 10 ms.");
        if (!reference.IsEmpty)
        {
            if (tail - Volatile.Read(ref head) < Capacity)
            {
                int slot = (int)(tail % Capacity);
                reference.CopyTo(requests[slot]);
                mic.CopyTo(requests[slot].AsSpan(Hop));
                ids[slot] = sequence;
                delays[slot] = delay;
                Volatile.Write(ref tail, tail + 1);
                pending?.Set();
            }
            else Drops++;
        }

        long expected = sequence - Reserve;
        long id;
        while ((id = replies.Peek()) >= 0 && id < expected) replies.Take(native);
        bool ready = expected >= 0 && id == expected;
        if (ready) { replies.Take(native); Received++; }
        int index = (int)(sequence % Reserve);
        var delayed = history.AsSpan(index * Hop, Hop);
        selector.Select(delayed, ready ? native : default, talk[index], output);
        talk[index] = doubleTalk;
        nlms.CopyTo(delayed);
        sequence++;
    }

    // Worker recreates its AEC state after any gap in sequence numbers.
    public long Take(Span<float> render, Span<float> mic, out int delay)
    {
        delay = 0;
        if (head == Volatile.Read(ref tail)) return -1;
        int slot = (int)(head % Capacity);
        requests[slot].AsSpan(0, Hop).CopyTo(render);
        requests[slot].AsSpan(Hop).CopyTo(mic);
        delay = delays[slot];
        long id = ids[slot];
        Volatile.Write(ref head, head + 1);
        return id;
    }

    internal void Clear()
    {
        foreach (var request in requests)
            Array.Clear(request);
        Array.Clear(history);
        Array.Clear(native);
        replies.Clear();
    }

    public bool Reply(long id, ReadOnlySpan<float> output) =>
        id >= 0 && output.Length == Hop && replies.Offer(id, output);
}
