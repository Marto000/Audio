using System.Diagnostics;
using System.Runtime.InteropServices;
using AudioControl.Core;

namespace AudioControl.Audio;

// Each queue has one producer and one consumer. Never overwrite an unread frame.
internal sealed class FrameQueue
{
    public const int Capacity = 4;
    private readonly float[][] frames = Enumerable.Range(0, Capacity).Select(_ => new float[480]).ToArray();
    private readonly long[] ids = new long[Capacity];
    private long head, tail;

    public bool Offer(long id, ReadOnlySpan<float> samples)
    {
        if (tail - Volatile.Read(ref head) >= Capacity) return false;
        var slot = tail % Capacity;
        samples.CopyTo(frames[slot]);
        ids[slot] = id;
        Volatile.Write(ref tail, tail + 1);
        return true;
    }

    internal void Clear()
    {
        foreach (var frame in frames)
            Array.Clear(frame);
    }

    public long Peek() => head == Volatile.Read(ref tail) ? -1 : ids[head % Capacity];

    public long Take(Span<float> samples)
    {
        var id = Peek();
        if (id < 0) return -1;
        frames[head % Capacity].CopyTo(samples);
        Volatile.Write(ref head, head + 1);
        return id;
    }
}

internal sealed class BufferedMix : IDisposable
{
    // Three native hops plus three for transport, including one reserved fade-out frame.
    public const int Delay = 6;
    public readonly FrameQueue Requests = new(), Replies = new();
    public readonly AutoResetEvent Pending = new(false);
    public void Dispose()
    {
        Pending.Dispose();
        Requests.Clear();
        Replies.Clear();
        Array.Clear(dsp);
        Array.Clear(raw);
        Array.Clear(reply);
    }
    private readonly NoiseSelector calibration = new();
    private readonly float[] dsp = new float[480 * Delay], raw = new float[480 * Delay], reply = new float[480];
    private readonly NoiseMix[] gains = new NoiseMix[Delay];
    public bool NeuralSelected => calibration.Neural;
    private long sequence;
    private NoiseMix previousGain;
    public int Drops { get; private set; }
    public double Blend { get; private set; }
    public double MaxSwitchStep { get; private set; }

    public void Render(float[] input, float[] conventional, float[] result, SuppressionMode mode = SuppressionMode.Neural)
    {
        long expected = sequence - 3;
        if (mode != SuppressionMode.Conventional)
        {
            if (!Requests.Offer(sequence, input)) Drops++;
            else Pending.Set();
        }
        long stale;
        while ((stale = Replies.Peek()) >= 0 && stale < expected) Replies.Take(reply);
        bool ready = expected >= 0 && Replies.Peek() == expected;
        if (ready) Replies.Take(reply);
        // Only fade in if a subsequent frame is already guaranteed.
        double next = ready && Replies.Peek() == expected + 1 ? Math.Min(1, Blend + 0.25) : 0;
        int slot = (int)(sequence % Delay);
        var gain = gains[slot];
        gains[slot] = calibration.Select(input, mode);
        for (int i = 0; i < 480; i++)
        {
            int j = slot * 480 + i;
            double a = previousGain.Apply(reply[i], raw[j], dsp[j]);
            double b = gain.Apply(reply[i], raw[j], dsp[j]);
            double adaptive = a + (b - a) * (i + 1) / 480;
            double delta = adaptive - dsp[j];
            var weight = Blend + (next - Blend) * (i + 1) / 480;
            MaxSwitchStep = Math.Max(MaxSwitchStep, Math.Abs((next - Blend) * delta / 480));
            result[i] = (float)(dsp[j] + weight * delta);
            raw[j] = input[i];
            dsp[j] = conventional[i];
        }
        previousGain = gain;
        Blend = next;
        sequence++;
    }
}


internal sealed class NeuralStream : IDisposable
{
    private readonly BufferedMix mixer = new();
    private readonly float[] input = new float[480], dsp = new float[480], output = new float[480];
    private readonly CancellationTokenSource stop = new();
    private readonly Task worker;
    private int index;
    private int priming;
    private int fade;
    private volatile bool requested = true;

    public NeuralStream(bool liveSwitch, string? workerPath = null)
    {
        if (liveSwitch) priming = 480 * (BufferedMix.Delay + 1);
        else fade = 480;
        worker = Task.Run(() => Supervise(mixer, () => new ProcessStartInfo(
            workerPath ?? Path.Combine(AppContext.BaseDirectory, "AudioControl.App.exe"), "--f12-worker"),
            () => requested, stop.Token));
    }

    public SuppressionStatus Status => mixer.Blend == 0 ? SuppressionStatus.Fallback :
        mixer.NeuralSelected ? SuppressionStatus.Neural : SuppressionStatus.Dsp;

    public double Process(double raw, double conventional, SuppressionMode mode)
    {
        input[index] = (float)raw;
        dsp[index] = (float)conventional;
        var sample = output[index++];
        if (index == 480)
        {
            requested = mode != SuppressionMode.Conventional;
            mixer.Render(input, dsp, output, mode);
            index = 0;
        }
        // Crossfade only on live entry. At capture start the delay line is silent.
        if (priming > 0) { priming--; return conventional; }
        if (fade < 480) return conventional + (sample - conventional) * ++fade / 480;
        return sample;
    }

    internal Task Completion { get; private set; } = Task.CompletedTask;
    private bool disposed;

    public void Dispose()
    {
        if (disposed)
            return;
        disposed = true;
        requested = false;
        Completion = FinishAsync();
    }

    private async Task FinishAsync()
    {
        await stop.CancelAsync().ConfigureAwait(false);
        try { await worker.ConfigureAwait(false); }
        finally
        {
            mixer.Dispose();
            stop.Dispose();
            Array.Clear(input);
            Array.Clear(dsp);
            Array.Clear(output);
        }
    }

    internal static async Task Supervise(BufferedMix mixer, Func<ProcessStartInfo> launch,
        Func<bool> enabled, CancellationToken token, Action<long, Process>? beforeSend = null)
    {
        using var wake = token.Register(() => mixer.Pending.Set());
        var packet = new byte[1921];
        packet[0] = 1;
        var response = new byte[1920];
        var samples = new float[480];
        int failures = 0;
        while (!token.IsCancellationRequested)
        {
            if (!enabled()) { mixer.Pending.WaitOne(); continue; }
            var start = launch();
            start.UseShellExecute = false;
            start.CreateNoWindow = true;
            start.RedirectStandardInput = start.RedirectStandardOutput = true;
            try
            {
                using var child = System.Diagnostics.Process.Start(start)!;
                using var shutdown = token.Register(() => Terminate(child));
                try
                {
                    var reader = child.StandardOutput.BaseStream;
                    await reader.ReadExactlyAsync(response.AsMemory(0, 1)).AsTask().WaitAsync(TimeSpan.FromSeconds(5));
                    if (response[0] != 1) throw new InvalidDataException();
                    long previous = -2;
                    int consecutive = 0;
                    while (enabled() && !token.IsCancellationRequested)
                    {
                        long id = mixer.Requests.Take(samples);
                        if (id < 0) { mixer.Pending.WaitOne(100); continue; }
                        beforeSend?.Invoke(id, child);
                        consecutive = id == previous + 1 ? consecutive + 1 : 1;
                        previous = id;
                        MemoryMarshal.AsBytes(samples.AsSpan()).CopyTo(packet.AsSpan(1));
                        await child.StandardInput.BaseStream.WriteAsync(packet.AsMemory()).AsTask().WaitAsync(TimeSpan.FromMilliseconds(500));
                        await reader.ReadExactlyAsync(response.AsMemory()).AsTask().WaitAsync(TimeSpan.FromMilliseconds(500));
                        if (consecutive > 3) mixer.Replies.Offer(id, MemoryMarshal.Cast<byte, float>(response));
                        if (consecutive >= 100) failures = 0;
                    }
                }
                finally
                {
                    Terminate(child);
                    await child.WaitForExitAsync().WaitAsync(TimeSpan.FromSeconds(2));
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidOperationException or TimeoutException
                or System.ComponentModel.Win32Exception or InvalidDataException or UnauthorizedAccessException)
            {
                if (token.IsCancellationRequested || ++failures >= 3) return;
                await Task.Delay(150 * failures);
            }
        }
    }

    private static void Terminate(Process child)
    {
        try { if (!child.HasExited) child.Kill(); }
        catch (InvalidOperationException) { }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
