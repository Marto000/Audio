using System.Buffers.Binary;
using System.Diagnostics;
using System.IO;
using NAudio.Wave;
using NAudio.Wave.SampleProviders;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class MicrophoneVoiceIsolationTests
{
    // Synthetic voiced syllables with varying pitch, short gaps and two formants.
    private static void FillVowels(Span<float> samples)
    {
        ReadOnlySpan<(int F1, int F2)> vowels = [(800, 1150), (400, 2000), (300, 2400), (500, 900), (350, 750)];
        const int period = Rate / 3;
        double phase = 0;
        for (int i = 0; i < samples.Length; i++)
        {
            var (f1, f2) = vowels[i / period % vowels.Length];
            double t = (double)(i % period) / period;
            var pitch = 145 + 40 * Math.Sin(Math.Tau * i / Rate * 0.63) + 18 * t;
            phase += Math.Tau * pitch / Rate;
            var envelope = Math.Clamp(Math.Min(t * 14, (0.9 - t) * 7), 0, 1);
            double sum = 0;
            for (int h = 1; h <= 28; h++)
            {
                double f = pitch * h;
                var gain = 0.6 / h + 1 / (1 + Math.Pow((f - f1) / 85, 2)) +
                    0.55 / (1 + Math.Pow((f - f2) / 115, 2));
                sum += gain * Math.Sin(phase * h);
            }
            samples[i] = (float)(0.075 * sum * envelope);
        }
    }

    private static int EstimateLag(float[] reference, float[] result)
    {
        // Compare equal-length excerpts, leaving room for up to 50 ms of delay.
        double best = double.NegativeInfinity;
        int lag = 0;
        for (int offset = 0; offset <= Rate / 20; offset++)
        {
            double dot = 0, power = 0;
            for (int i = 2 * Rate; i < 9 * Rate; i += 41)
            {
                double y = result[i + offset];
                dot += reference[i] * y;
                power += y * y;
            }
            var score = dot / Math.Sqrt(power);
            if (score > best) (best, lag) = (score, offset);
        }
        return lag;
    }

    [Fact]
    public void F12ContinuousBenchmark()
    {
        var pcm = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_PCM");
        if (string.IsNullOrEmpty(pcm))
        {
            RunBenchmark("harmonics", null);
            RunBenchmark("vowels", null);
        }
        else
        {
            RunBenchmark("PCM-5dB", pcm, 5);
            RunBenchmark("PCM-15dB", pcm, 15);
        }
    }

    private void RunBenchmark(string scene, string? pcm, int? snr = null)
    {
        const int hop = 480;
        const int delay = 1440;
        int seconds = 8;
        if (pcm is not null && Path.GetExtension(pcm).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            using var info = new WaveFileReader(pcm);
            seconds = Math.Clamp((int)info.TotalTime.TotalSeconds, 8, 40);
        }
        bool progressive = pcm is not null && Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_MINIMAL") == "1";
        int length = Rate * (seconds + 2);
        var clean = new float[length];
        var noisy = new float[length + delay];
        var random = new Random(992);
        if (pcm is not null && Path.GetExtension(pcm).Equals(".wav", StringComparison.OrdinalIgnoreCase))
        {
            using var wav = new WaveFileReader(pcm);
            Assert.Equal(WaveFormatEncoding.Pcm, wav.WaveFormat.Encoding);
            Assert.Equal(1, wav.WaveFormat.Channels);
            Assert.Equal(16, wav.WaveFormat.BitsPerSample);
            Assert.InRange(wav.WaveFormat.SampleRate, 16000, Rate);
            ISampleProvider reader = wav.ToSampleProvider();
            if (wav.WaveFormat.SampleRate != Rate)
                reader = new WdlResamplingSampleProvider(reader, Rate);
            int next = 2 * Rate;
            while (next < length)
            {
                int count = reader.Read(clean, next, length - next);
                Assert.True(count > 0, "Provide at least eight seconds of speech.");
                next += count;
            }
        }
        else if (pcm is not null)
        {
            // Eight seconds of authorized mono S16LE, 48 kHz, without a container.
            using var stream = File.OpenRead(pcm);
            var bytes = new byte[8 * Rate * 2];
            stream.ReadExactly(bytes);
            for (int i = 0; i < bytes.Length / 2; i++)
                clean[2 * Rate + i] = BinaryPrimitives.ReadInt16LittleEndian(bytes.AsSpan(2 * i)) / 32768f;
        }
        else if (scene == "vowels")
            FillVowels(clean.AsSpan(2 * Rate));
        else
        {
            for (int i = 2 * Rate; i < length; i++)
                clean[i] = (float)(Harmonics((double)i / Rate, 180) * 0.6);
        }
        int speechStart = 2 * Rate, speechEnd = length;
        if (progressive)
        {
            // Start the stream at the first audible frame. Only the scorer sees the clean track.
            var threshold = clean.Max(Math.Abs) * 0.05;
            int first = Array.FindIndex(clean, x => Math.Abs(x) > threshold);
            Assert.True(first >= 0);
            first -= first % hop;
            speechStart = 0;
            speechEnd = length - first;
            Assert.True(speechEnd >= 5 * Rate);
            Array.Copy(clean, first, clean, 0, speechEnd);
            Array.Clear(clean, speechEnd, first);
        }
        for (int i = 0; i < length; i++)
            noisy[i] = (float)NoiseSample("variable", i, random);
        if (snr.HasValue)
        {
            double speechPower = 0, noisePower = 0;
            for (int i = speechStart; i < speechEnd; i++)
            {
                speechPower += clean[i] * clean[i];
                noisePower += noisy[i] * noisy[i];
            }
            Assert.True(speechPower > 0);
            var scale = Math.Sqrt(speechPower / noisePower / Math.Pow(10, snr.Value / 10d));
            for (int i = 0; i < length; i++) noisy[i] *= (float)scale;
        }
        for (int i = 0; i < length; i++) noisy[i] += clean[i];
        var peak = noisy.Max(Math.Abs);
        if (peak > 1)
        {
            for (int i = 0; i < length; i++)
            {
                clean[i] /= peak;
                noisy[i] /= peak;
            }
        }

        var sha = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_DLL_SHA256");
        if (string.IsNullOrEmpty(sha))
        {
            foreach (var settings in new[] { Conventional, Isolation })
            {
                var chain = new MicrophoneProcessingChain(Rate, 1);
                chain.Configure(settings);
                var frame = new double[1];
                Measure(settings.VoiceIsolationEnabled ? "Isolation" : "DSP", 0, (input, result) =>
                {
                    for (int i = 0; i < hop; i++)
                    {
                        frame[0] = input[i];
                        chain.Process(frame);
                        result[i] = (float)frame[0];
                    }
                });
            }
            return;
        }

        var root = Path.GetFullPath("../../../../artifacts/deepfilternet", AppContext.BaseDirectory);
        if (progressive && Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_AUTO") == "1")
        {
            var chain = new MicrophoneProcessingChain(Rate, 1);
            chain.Configure(Conventional);
            var selector = new NoiseSelector();
            var dry = new float[delay];
            var dsp = new float[delay];
            var packet = new double[1];
            var controls = Enumerable.Repeat(NoiseMix.Dry, delay / hop).ToArray();
            int cursor = 0, selected = 0, blocks = 0;
            var previous = NoiseMix.Dry;
            DeepFilterNative.Run(root, sha, 6, run => Measure("Automatic", delay, (input, result) =>
            {
                run(input, result);
                var index = cursor / hop;
                var next = controls[index];
                controls[index] = selector.Select(input, SuppressionMode.Automatic);
                if (blocks++ * hop < speechEnd && selector.Neural) selected++;
                for (int i = 0; i < hop; i++)
                {
                    var a = previous.Apply(result[i], dry[cursor], dsp[cursor]);
                    var b = next.Apply(result[i], dry[cursor], dsp[cursor]);
                    result[i] = (float)(a + (b - a) * (i + 1) / hop);
                    packet[0] = input[i];
                    chain.Process(packet);
                    dsp[cursor] = (float)packet[0];
                    dry[cursor] = input[i];
                    cursor = (cursor + 1) % delay;
                }
                previous = next;
            }));
            output.WriteLine($"Automatic {scene} neural={selected}/{speechEnd / hop}");
            return;
        }
        if (!progressive)
            foreach (var limit in new[] { 0, 3, 6, 12, 20, 100 })
                DeepFilterNative.Run(root, sha, limit, run => Measure($"DFN3-{limit}", limit == 0 ? 0 : delay, run));

        // Keep the 30 ms alignment even when bypassing. Native limit zero skips
        // synthesis immediately, so it cannot be switched in mid-stream.
        DeepFilterNative.Run(root, sha, 6, run =>
        {
            var calibration = new NoiseSelector();
            var gains = new double[delay / hop];
            var dry = new float[delay];
            int cursor = 0, blocks = 0, bypass = 0;
            double background = 0, power = 0, wet = 0;
            Measure("Adaptive", delay, (input, result) =>
            {
                run(input, result);
                double next;
                if (progressive)
                {
                    int slot = blocks % gains.Length;
                    next = gains[slot];
                    gains[slot] = calibration.Select(input, SuppressionMode.Neural).Native;
                }
                else
                {
                    double energy = 0;
                    foreach (float x in input) energy += x * x;
                    // The controlled trial starts with a one-second noise calibration.
                    if (blocks < 100) background += energy / 100;
                    power += 0.025 * (energy - power);
                    double ratio = power / Math.Max(background, 1e-12);
                    double target = blocks < 100 || background < 1e-10 ? 0 :
                        Math.Clamp((12 - ratio) / 8, 0, 1);
                    next = wet + Math.Clamp(target - wet, -0.25, 0.05);
                }
                if (blocks * hop >= speechStart && blocks * hop < speechEnd && next == 0 && wet == 0) bypass++;
                for (int i = 0; i < hop; i++)
                {
                    var mix = wet + (next - wet) * (i + 1) / hop;
                    result[i] = (float)(dry[cursor] + mix * (result[i] - dry[cursor]));
                    dry[cursor] = input[i];
                    cursor = (cursor + 1) % delay;
                }
                wet = next;
                blocks++;
            });
            output.WriteLine($"Adaptive {scene} bypass={bypass}/{(speechEnd-speechStart)/hop}");
        });

        void Measure(string name, int shift, Action<float[], float[]> run)
        {
            var input = new float[hop];
            var result = new float[hop];
            var enhanced = new float[length + shift];
            var times = new double[length / hop - 100];
            using var host = Process.GetCurrentProcess();
            var cpu = TimeSpan.Zero;
            for (int i = 0; i < enhanced.Length; i += hop)
            {
                if (i == Rate) cpu = host.TotalProcessorTime;
                Array.Copy(noisy, i, input, 0, hop);
                var start = Stopwatch.GetTimestamp();
                run(input, result);
                if (i >= Rate && i < length)
                    times[i / hop - 100] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                Array.Copy(result, 0, enhanced, i, hop);
                if (i == length - hop)
                {
                    host.Refresh();
                    cpu = host.TotalProcessorTime - cpu;
                }
            }

            Assert.True(Array.TrueForAll(enhanced, float.IsFinite));
            // Periodic tones produce ambiguous correlation peaks.
            int? lag = scene == "harmonics" ? null : EstimateLag(clean, enhanced);
            Array.Sort(times);
            double noise = 0, residual = 0, energy = 0, projection = 0, added = 0, error = 0;
            double onsetEnergy = 0, onsetProjection = 0;
            for (int i = progressive ? 0 : Rate; i < length; i++)
            {
                double y = enhanced[i + shift];
                if (i < speechStart || i >= speechEnd)
                {
                    // Exclude the transition into speech, including model lookahead.
                    if (progressive ? i < speechEnd + Rate / 2 : i >= speechStart - Rate / 10) continue;
                    noise += noisy[i] * noisy[i];
                    residual += y * y;
                    continue;
                }
                if (i < speechStart + Rate / 5)
                {
                    onsetEnergy += clean[i] * clean[i];
                    onsetProjection += clean[i] * y;
                }
                energy += clean[i] * clean[i];
                projection += clean[i] * y;
                added += Math.Pow(noisy[i] - clean[i], 2);
                error += Math.Pow(y - clean[i], 2);
            }
            Assert.True(energy > 0 && double.IsFinite(error + residual));
            var p95 = times[times.Length * 95 / 100 - 1];
            var p99 = times[times.Length * 99 / 100 - 1];
            var suppression = residual == 0 ? "silent" : FormattableString.Invariant($"{10 * Math.Log10(noise / residual):F2}dB");
            output.WriteLine(FormattableString.Invariant(
                $"{name} source={scene} lag={lag?.ToString() ?? "n/a"} shift={shift} suppression={suppression} improvement={10 * Math.Log10(added / error):F2}dB projection={projection / energy:P2} p95={p95:F4}ms p99={p99:F4}ms max={times[^1]:F4}ms CPU/{seconds + 1}s={cpu.TotalMilliseconds:F2}ms resident={host.WorkingSet64 / 1048576d:F2}MiB"));
            if (progressive && name is "Adaptive" or "Automatic")
            {
                output.WriteLine(FormattableString.Invariant($"First200ms projection={onsetProjection / onsetEnergy:P2}"));
                Assert.InRange(lag!.Value, shift - 8, shift + 8);
                Assert.True(onsetEnergy > 0 && projection / energy >= 0.90 && error < added);
                Assert.True(enhanced.AsSpan(shift, Rate / 5).SequenceEqual(noisy.AsSpan(0, Rate / 5)));
            }
            if (name == "DFN3-0") Assert.True(enhanced.AsSpan().SequenceEqual(noisy.AsSpan(0, length)));
            if (scene == "vowels") Assert.InRange(lag!.Value, shift - 8, shift + 8);
            if (shift != 0) Assert.True(p99 < 10, "Native p99 exceeds the hop budget.");
        }
    }
}
