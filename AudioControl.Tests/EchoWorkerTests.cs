using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AudioControl.Audio;
using AudioControl.Core;
using NAudio.Wave;

namespace AudioControl.Tests;

public sealed partial class MicrophoneEchoReferenceTests
{
    [Fact]
    public void F13SettingsAndUnsupportedFormat()
    {
        var settings = new MicrophoneProcessingSettings { EchoCancellation = true, NoiseReductionEnabled = true,
            Suppression = SuppressionMode.Automatic };
        var profile = new AudioProfile(Guid.NewGuid(), "Voice",
            [new("speaker", AudioDirection.Output, 50, null, AudioDeviceRoles.Multimedia)]) { Microphone = settings };
        var loaded = JsonSerializer.Deserialize<AudioProfile>(JsonSerializer.Serialize(profile))!;
        Assert.True(AudioProfileService.IsCompatible(loaded));
        Assert.Equal(settings, loaded.Microphone!.Normalize());
        Assert.False(JsonSerializer.Deserialize<MicrophoneProcessingSettings>("{}")!.EchoCancellation);
        var signal = new MicrophoneSignal(new(44100, 1, 16, 16, false), 480, echoAvailable: true);
        signal.Measure(new byte[960], new(480, 960), settings);
        Assert.Equal(EchoStatus.Unsupported, signal.Publish(default, TimeSpan.Zero).Echo);
        signal.Clear();
    }

    [Fact]
    public async Task F13Realtime()
    {
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_F13_REALTIME") == "1")
            await RunNativeWorkers(synthetic: false);
    }

    [Fact]
    public async Task RC8CNativeF12F13SyntheticCoexistence()
    {
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_RC8C_NATIVE_WORKER") is { Length: > 0 } executable)
            await RunNativeWorkers(synthetic: true, executable);
    }

    private async Task RunNativeWorkers(bool synthetic, string? executable = null)
    {
        var root = Path.GetFullPath("../../../../artifacts", AppContext.BaseDirectory);
        var exe = executable ?? Path.Combine(root, "f13-native/isolated/AudioControl.App.exe");
        Assert.True(Path.IsPathFullyQualified(exe));
        Assert.True(File.Exists(exe));
        const int blocks = 1340, hop = 480, rate = 48000, crash = 1070;
        const double ratio = 1.0005;
        var source = new Loopback();
        var queue = new EchoPlayback.Packets(source.Format, source.Capacity);
        var reference = Noise(14 * rate);
        var near = new float[blocks * hop];
        if (synthetic)
        {
            for (var i = 0; i < rate * 4; i++)
            {
                // A swept harmonic signal with a syllabic envelope has an unambiguous correlation peak.
                var t = i / (double)rate;
                var phase = 2 * Math.PI * (145 * t + 5.3 * t * t);
                var envelope = Math.Pow(0.5 + 0.5 * Math.Sin(2 * Math.PI * 4.3 * t), 2);
                near[600 * hop + i] = (float)(envelope *
                    (0.32 * Math.Sin(phase) + 0.16 * Math.Sin(2 * phase) + 0.08 * Math.Sin(3 * phase)));
            }
        }
        else
        {
            using var wav = new WaveFileReader(Path.Combine(root, "deepfilternet/librispeech/1221.wav"));
            Assert.Equal(rate * 4, wav.ToSampleProvider().Read(near, 600 * hop, rate * 4));
        }
        float scale = 0.65f / near.Max(Math.Abs);
        var echo = new float[near.Length];
        for (int i = 0; i < near.Length; i++)
        {
            near[i] *= scale;
            echo[i] = (float)EchoAt(reference, i * ratio - 2357, ratio);
        }
        var result = new float[near.Length];
        var times = new double[blocks];
        int preCrashDrops = 0, killed = 0, back = -1, active = 0, neural = 0, simultaneous = 0, backup = 0;
        var mode = synthetic ? SuppressionMode.Neural : SuppressionMode.Automatic;
        var worker = new EchoWorker(exe, (id, child) =>
        {
            if (id == crash) { child.Kill(); Interlocked.Increment(ref killed); }
        });
        var f12 = new NeuralStream(false, exe);
        using (var stream = new EchoStream(false, worker))
        using (f12)
        {
            var dsp = new MicrophoneProcessingChain(rate, 1);
            dsp.Configure(new() { NoiseReductionEnabled = true, NoiseIntensity = 0.8 });
            var frame = new double[1];
            var timer = Stopwatch.StartNew();
            for (int n = 0; n < blocks; n++)
            {
                while (timer.Elapsed.TotalMilliseconds < 10 * n)
                {
                    if (10 * n - timer.Elapsed.TotalMilliseconds > 2) Thread.Sleep(1);
                    else Thread.SpinWait(40);
                }
                int first = hop * n;
                ulong renderTime = 90000000UL + (ulong)n * 100000;
                ulong micTime = 90000000UL + (ulong)Math.Round(n * 100000 * ratio);
                ulong now = Math.Max(renderTime, micTime) + 110000;
                source.Clock = new(800000UL + (ulong)first, rate, renderTime);
                for (int i = 0; i < hop; i++)
                    source.Stereo[2 * i] = source.Stereo[2 * i + 1] = reference[first + i];
                Assert.True(queue.Read(source));
                long begin = Stopwatch.GetTimestamp();
                for (int part = 0; part < 2; part++)
                {
                    int offset = part * 240;
                    var packet = new MicrophonePacket(240, 960,
                        Clock: new(16000UL + (ulong)(first + offset), rate, micTime + (ulong)part * 50000));
                    stream.Begin(packet, queue, now);
                    for (int i = 0; i < 240; i++)
                    {
                        int j = first + offset + i;
                        double raw = stream.Process(near[j] + echo[j] + 0.0008 * Math.Sin(j * 0.17), packet, i, now);
                        frame[0] = raw;
                        dsp.Process(frame);
                        result[j] = (float)f12.Process(raw, frame[0], mode);
                    }
                }
                if (n == crash - 1) preCrashDrops = worker.Exchange.Drops;
                times[n] = Stopwatch.GetElapsedTime(begin).TotalMilliseconds;
                if (f12.Status != SuppressionStatus.Fallback) neural++;
                if (stream.Status == EchoStatus.Hybrid)
                {
                    if (f12.Status == SuppressionStatus.Neural) simultaneous++;
                    if (n < 600) active++;
                    if (n > crash && backup > 0 && back < 0) back = n;
                }
                else if (n > crash && stream.Status == EchoStatus.Nlms) backup++;
            }
        }
        await Task.WhenAll(worker.Released, f12.Completion).WaitAsync(TimeSpan.FromSeconds(5));
        int lag = EchoStream.Delay + (BufferedMix.Delay + 1) * hop;
        double best = double.NegativeInfinity;
        int measured = -1;
        for (int offset = 0; offset < 120 * 48; offset++)
        {
            double correlation = 0;
            for (int j = 600 * hop; j < 1000 * hop; j += 19)
                correlation += near[j] * result[j + offset];
            if (correlation > best) (best, measured) = (correlation, offset);
        }
        double power = 0, dot = 0, original = 0, residual = 0, alone = 0, remaining = 0;
        for (int j = 550 * hop; j < 1000 * hop; j++)
        {
            if (j < 600 * hop)
            {
                alone += echo[j] * echo[j];
                remaining += result[j + lag] * result[j + lag];
                continue;
            }
            power += near[j] * near[j];
            dot += near[j] * result[j + lag];
            original += echo[j] * echo[j];
            residual += Math.Pow(result[j + lag] - near[j], 2);
        }
        Array.Sort(times);
        double p99 = times[(int)(blocks * 0.99)], mixed = 10 * Math.Log10(original / residual);
        double erle = 10 * Math.Log10(alone / remaining);
        output.WriteLine(FormattableString.Invariant(
            $"Realtime p99={p99:F3} max={times[^1]:F3}ms over={times.Count(t => t >= 10)} lag={measured} preCrashDrops={preCrashDrops} ERLE={erle:F2} mixed={mixed:F2} voice={dot/power:P2} active={active} backup={backup} restart={(back-crash)*10}ms F12={neural} both={simultaneous} received={worker.Exchange.Received} drops={worker.Exchange.Drops} synthetic={synthetic}"));
        Assert.InRange(measured, lag - 2, lag + 2);
        if (synthetic)
            Assert.InRange(preCrashDrops, 0, 10);
        else
            Assert.Equal(0, preCrashDrops);
        Assert.Equal(1, killed);
        Assert.True(active > 25 && backup > 0 && neural > 1000);
        Assert.InRange(back - crash, 1, 200);
        Assert.True(p99 < 10 && erle > 25 && mixed > 20);
        if (synthetic)
            Assert.True(simultaneous > 100, "Both native workers must contribute during the same run.");
        Assert.InRange(dot / power, 0.9, 1.1);
        Assert.True(Array.TrueForAll(result, float.IsFinite));
        if (synthetic && DriverIntegrationTests.NativePath is { } transport)
        {
            // Relay the actual combined F12/F13 output after the real-time DSP measurement.
            var relayed = DriverIntegrationTests.RelayProcessed(transport, result);
            Assert.True(relayed.Nonzero > 0 && relayed.Accepted == relayed.Published && relayed.Dropped == 0);
            output.WriteLine("F12/F13 post-DSP native IPC (virtual clock): " + relayed);
        }
    }
}
