using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using AudioControl.Audio;

namespace AudioControl.Tests;

public sealed partial class MicrophoneVoiceIsolationTests
{
    [Fact]
    public void F12SessionLifetime()
    {
        var sha = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_DLL_SHA256");
        if (string.IsNullOrEmpty(sha)) return;
        var root = Path.GetFullPath("../../../../artifacts/deepfilternet", AppContext.BaseDirectory);
        Action<float[], float[]>? escaped = null;
        var frame = new float[480];
        DeepFilterNative.Run(root, sha, 6, process =>
        {
            escaped = process;
            Assert.Throws<ArgumentException>(() => process(frame, frame));
            Assert.Throws<ArgumentException>(() => process(frame, new float[479]));
        });
        Assert.NotNull(escaped);
        Assert.Throws<InvalidOperationException>(() => escaped(frame, new float[480]));
    }

    // Test-only protocol: one command byte plus 480 float32 samples, one frame in reply.
    // The parent always has a conventional frame aligned to the model's three-hop delay.
    [Fact]
    public async Task F12WorkerRecovery()
    {
        var sha = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_DLL_SHA256");
        var root = Path.GetFullPath("../../../../artifacts/deepfilternet", AppContext.BaseDirectory);
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Conventional);
        var dry = new double[1];
        var input = new float[480];
        var fallback = new float[480];
        var history = new float[1440];
        var packet = new byte[1921];
        packet[0] = 1;
        var response = new byte[1920];
        Process? child = null;
        int priming = 0, served = 0, failures = 0;
        var timings = new List<double>(160);
        var random = new Random(992);
        try
        {
            for (int block = 0; block < 160; block++)
            {
                if (!string.IsNullOrEmpty(sha) && block is 0 or 100)
                {
                    var start = new ProcessStartInfo(Path.Combine(root, "worker/DeepFilterNative.exe"))
                    {
                        UseShellExecute = false, CreateNoWindow = true,
                        RedirectStandardInput = true, RedirectStandardOutput = true,
                        ArgumentList = { root, sha }
                    };
                    child = Process.Start(start)!;
                    using var ready = new CancellationTokenSource(TimeSpan.FromSeconds(15));
                    await child.StandardOutput.BaseStream.ReadExactlyAsync(response.AsMemory(0, 1), ready.Token);
                    Assert.Equal(1, response[0]);
                    priming = 3;
                }
                if (block == 80 && child is not null)
                {
                    child.Kill();
                    Assert.True(child.WaitForExit(5000));
                }

                for (int i = 0; i < input.Length; i++)
                {
                    int n = block * 480 + i;
                    input[i] = (float)(Harmonics((double)n / Rate, 180) + NoiseSample("variable", n, random));
                    dry[0] = input[i];
                    chain.Process(dry);
                    fallback[i] = history[n % history.Length];
                    history[n % history.Length] = (float)dry[0];
                }

                bool native = false;
                if (child is not null)
                {
                    try
                    {
                        var startTime = Stopwatch.GetTimestamp();
                        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(2));
                        MemoryMarshal.AsBytes(input.AsSpan()).CopyTo(packet.AsSpan(1));
                        await child.StandardInput.BaseStream.WriteAsync(packet, timeout.Token);
                        await child.StandardOutput.BaseStream.ReadExactlyAsync(response, timeout.Token);
                        var elapsed = Stopwatch.GetElapsedTime(startTime);
                        if (priming > 0) priming--;
                        else { served++; native = true; timings.Add(elapsed.TotalMilliseconds); }
                    }
                    catch (Exception ex) when (ex is IOException or OperationCanceledException)
                    {
                        CloseWorker(child);
                        child = null;
                        failures++;
                    }
                }
                var selected = native ? MemoryMarshal.Cast<byte, float>(response).ToArray() : fallback;
                Assert.True(Array.TrueForAll(selected, float.IsFinite));
                if (block >= 10) Assert.Contains(selected, x => Math.Abs(x) > 0.00001);
                Assert.Equal(!string.IsNullOrEmpty(sha) && (block is >= 3 and < 80 or >= 103), native);
            }
            Assert.Equal(string.IsNullOrEmpty(sha) ? 0 : 1, failures);
            Assert.Equal(string.IsNullOrEmpty(sha) ? 0 : 134, served);
            if (timings.Count != 0)
            {
                timings.Sort();
                var p99 = timings[(int)Math.Ceiling(0.99 * timings.Count) - 1];
                output.WriteLine(FormattableString.Invariant($"IPC+inference p99={p99:F3}ms max={timings[^1]:F3}ms"));
            }
            output.WriteLine($"native={served} fallback={160 - served} failures={failures}");
        }
        finally { if (child is not null) CloseWorker(child); }
    }

    private static void CloseWorker(Process child)
    {
        using (child)
        {
            if (child.HasExited) return;
            child.StandardInput.Close();
            if (child.WaitForExit(2000)) return;
            child.Kill();
            Assert.True(child.WaitForExit(5000));
        }
    }
}
