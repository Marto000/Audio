using System.Runtime.InteropServices;
using AudioControl.Core;
using AudioControl.Audio;
using System.Diagnostics;

namespace AudioControl.Tests;

public sealed partial class MicrophoneEchoReferenceTests
{
    private sealed class Loopback : IDuplicationCapture
    {
        public DuplicationFormat Format => new(48000, 2, 32, 32, PcmEncoding.Float);
        public int Capacity => 480;
        public DuplicationClockSample? Clock;
        public float[] Stereo = new float[960];
        public bool Gap, Disconnected, Silent;
        public DuplicationClockSample? ReadClock() => Clock;
        public int Capture(byte[] buffer, out bool silent, out bool discontinuity)
        {
            if (Disconnected) throw new DuplicationFailure(DuplicationError.SourceDisconnected);
            silent = Silent;
            discontinuity = Gap;
            MemoryMarshal.AsBytes(Stereo.AsSpan()).CopyTo(buffer);
            return Capacity;
        }
        public void CheckEndpoint() { }
        public void Start() => throw new InvalidOperationException("No device access.");
        public void Dispose() { }
    }

    [Theory]
    [InlineData(1.0005, 0)]
    [InlineData(1.0005, 500)]
    [InlineData(0.9995, 0)]
    public void F13PairedPacketClocksTrackEcho(double ratio, int jitter100ns)
    {
        const int rate = 48000, hop = 480;
        var path = new EchoPlaybackReference();
        using var source = new Loopback();
        var reference = Noise(rate * 9);
        var input = new float[hop];
        var result = new float[hop];
        var near = new double[hop];
        var echo = new double[hop];
        var timings = new double[400];
        double original = 0, residual = 0, concurrent = 0, mixed = 0, power = 0, projection = 0;
        int frozen = 0, reacquired = -1, recovered = -1, consecutive = 0;
        long allocated = 0;
        for (int n = 0; n < 800; n++)
        {
            int frame = n * hop;
            int delay = n < 620 ? 2357 : 4183;
            bool talking = n is >= 510 and < 610;
            ulong renderTime = 90000000UL + (ulong)n * 100000;
            ulong captureTime = 90000000UL + (ulong)Math.Round(n * 100000 * ratio);
            captureTime = (ulong)((long)captureTime + (long)Math.Round(jitter100ns * Math.Sin(Math.PI * n / 2)));
            var now = Math.Max(renderTime, captureTime) + 110000;
            source.Clock = new(800000UL + (ulong)frame, rate, renderTime);
            var packet = new MicrophonePacket(hop, hop * 4, Clock: new(16000UL + (ulong)frame, rate, captureTime));
            for (int i = 0; i < hop; i++)
            {
                source.Stereo[2 * i] = 0.6f * reference[frame + i];
                source.Stereo[2 * i + 1] = 1.4f * reference[frame + i];
                echo[i] = EchoAt(reference, (frame + i) * ratio - delay, ratio);
                near[i] = talking ? NearAt(frame + i, rate) : 0;
                input[i] = (float)(echo[i] + near[i] + 0.0008 * Math.Sin((frame + i) * 0.17));
            }

            long bytes = GC.GetAllocatedBytesForCurrentThread();
            var before = Stopwatch.GetTimestamp();
            bool accepted = path.TryReadPlayback(source, now);
            var metrics = path.Process(1, packet, input, result, now);
            if (n >= 400) timings[n - 400] = Stopwatch.GetElapsedTime(before).TotalMilliseconds;
            if (n >= 400) allocated += GC.GetAllocatedBytesForCurrentThread() - bytes;
            if (n >= 620)
            {
                if (path.DelayFrames == delay && reacquired < 0) reacquired = n;
                double beforeChange = 0, afterChange = 0;
                for (int i = 0; i < hop; i++)
                {
                    beforeChange += echo[i] * echo[i];
                    afterChange += result[i] * result[i];
                }
                consecutive = afterChange * 100 < beforeChange ? consecutive + 1 : 0;
                if (consecutive >= 5 && recovered < 0) recovered = n;
            }
            Assert.True(accepted);
            if (n < 400) Assert.True(input.AsSpan().SequenceEqual(result));
            if (n == 500) Assert.Equal(delay, path.DelayFrames);
            if (talking) frozen += metrics.DoubleTalk;
            if (n is >= 470 and < 510 or >= 720 || talking)
            {
                for (int i = 0; i < hop; i++)
                {
                    if (talking)
                    {
                        concurrent += echo[i] * echo[i];
                        mixed += Math.Pow(result[i] - near[i], 2);
                        power += near[i] * near[i];
                        projection += near[i] * result[i];
                    }
                    else
                    {
                        original += echo[i] * echo[i];
                        residual += result[i] * result[i];
                    }
                }
            }
        }
        Array.Sort(timings);
        double erle = 10 * Math.Log10(original / residual);
        double doubleTalkErle = 10 * Math.Log10(concurrent / mixed);
        output.WriteLine(FormattableString.Invariant(
            $"F13 ratio={path.Ratio} jitter={jitter100ns} delay={path.DelayFrames} ERLE={erle:F2}dB mixed={doubleTalkErle:F2}dB voice={projection/power:P2} frozen={frozen} p99={timings[395]:F4}ms max={timings[^1]:F4}ms"));
        output.WriteLine($"F13 relock={(reacquired - 619) * 10}ms recovery={(recovered - 619) * 10}ms allocated={allocated}B");
        Assert.Equal(0, allocated);
        Assert.InRange(reacquired, 620, 656);
        Assert.InRange(recovered, reacquired, 690);
        Assert.Equal(ratio, path.Ratio!.Value, 7);
        Assert.Equal(4183, path.DelayFrames);
        Assert.True(erle > 25 && doubleTalkErle > 20);
        Assert.InRange(projection / power, 0.98, 1.02);
        Assert.True(frozen > rate * 0.9);
        Assert.True(timings[395] < 10);

        if (ratio < 1)
        {
            // New capture device with coincidentally contiguous positions.
            var time = 90000000UL + (ulong)Math.Round(800 * 100000 * ratio);
            var packet = new MicrophonePacket(hop, 1920, Clock: new(400000, rate, time));
            Assert.Equal(hop, path.Process(2, packet, input, result, time + 110000).Bypassed);
            Assert.Null(path.DelayFrames);
            Assert.True(input.AsSpan().SequenceEqual(result));
        }
        using var replacement = new Loopback { Clock = new(1184000, rate, 170000000) };
        Assert.True(path.TryReadPlayback(replacement, 170110000));
        Assert.Null(path.DelayFrames);
        Assert.Null(path.Ratio);
        var lost = new MicrophonePacket(hop, hop * 4, TimestampError: true);
        Assert.Equal(hop, path.Process(1, lost, input, result, 170110000).Bypassed);
        Assert.True(result.AsSpan().SequenceEqual(input));
    }

    [Fact]
    public void F13AmbiguousToneNeverLocks()
    {
        var path = new EchoPlaybackReference();
        using var source = new Loopback();
        var input = new float[480];
        var result = new float[480];
        for (int i = 0; i < 480; i++)
        {
            input[i] = (float)(0.2 * Math.Sin(i * Math.Tau / 48));
            source.Stereo[2 * i] = source.Stereo[2 * i + 1] = input[i];
        }
        for (ulong n = 0; n < 450; n++)
        {
            var clock = new DuplicationClockSample(480 * n, 48000, 100000 * (n + 1));
            source.Clock = clock;
            Assert.True(path.TryReadPlayback(source, clock.Timestamp100ns + 100000));
            var metrics = path.Process(1, new(480, 1920, Clock: clock), input, result, clock.Timestamp100ns + 100000);
            Assert.Equal(480, metrics.Bypassed);
            Assert.True(input.AsSpan().SequenceEqual(result));
        }
        Assert.NotNull(path.Ratio);
        Assert.Null(path.DelayFrames);
    }

    [Fact]
    public void F13OverloadNeverWaitsOrReplaysStaleReplies()
    {
        var queue = new EchoExchange();
        var input = new float[480];
        var output = new float[480];
        var render = new float[480];
        var mic = new float[480];
        var invalid = new float[480];
        Array.Fill(invalid, float.NaN);
        for (int n = 0; n < 180; n++)
        {
            Array.Fill(input, (n + 1) / 200f);
            queue.Render(input, 20, input, input, 0, output);
            if (n == 80)
            {
                for (int i = 0; i < FrameQueue.Capacity; i++)
                {
                    Assert.Equal(i, queue.Take(render, mic, out int delay));
                    Assert.Equal(20, delay);
                    Assert.True(queue.Reply(i, invalid));
                }
                Assert.False(queue.Reply(4, invalid));
            }
            if (n > 80)
            {
                long id = queue.Take(render, mic, out _);
                Assert.Equal(n, id);
                Assert.True(queue.Reply(id, n == 160 ? invalid : render));
            }
            // After reserve + 432 samples the delayed NLMS and the simulated native
            // signal are both finite. Missing replies never hold up the capture side.
            Assert.True(Array.TrueForAll(output, float.IsFinite));
            if (n >= 3 && (n <= 130 || n == 162))
                Assert.Equal((n - 2) / 200f, output[0]);
        }
        Assert.Equal(81 - FrameQueue.Capacity, queue.Drops);
        Assert.Equal(97, queue.Received);
        Assert.Equal(-1, queue.Take(render, mic, out _));
    }

    [Fact]
    public void F13MissingClockGapAndDeviceLossBypass()
    {
        var path = new EchoPlaybackReference();
        using var stream = new Loopback();
        Assert.False(path.TryReadPlayback(stream, 900000));
        stream.Clock = new(0, 48000, 900000);
        stream.Silent = true;
        Assert.True(path.TryReadPlayback(stream, 1000000));
        stream.Gap = true;
        Assert.False(path.TryReadPlayback(stream, 1000000));
        stream.Gap = false;
        Assert.False(path.TryReadPlayback(stream, 2000000));
        stream.Disconnected = true;
        Assert.False(path.TryReadPlayback(stream, 1000000));
        var input = new float[480];
        input[0] = float.NaN;
        input[1] = 0.4f;
        path.Process(1, new(480, 1920), input, input, 1000000);
        Assert.Equal(0, input[0]);
        Assert.Equal(0.4f, input[1]);
        path.Process(1, new(480, 0, Silent: true), input, input, 1000000);
        Assert.All(input, x => Assert.Equal(0, x));
    }
}
