using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using AudioControl.Audio;
using AudioControl.Core;
using NAudio.Wave;

namespace AudioControl.Tests;

// Runs only in the disposable test host. No DLL search on PATH, microphone or playback device.
public sealed partial class MicrophoneEchoReferenceTests
{
    private delegate nint Create();
    private delegate void Free(nint handle);
    private delegate int ProcessNative(nint handle, [In] float[] render, [In] float[] capture,
        [Out] float[] result, int count, int delayMs);

    [Fact]
    public void F13NativeOffline()
    {
        var hash = Environment.GetEnvironmentVariable("AUDIOCONTROL_F13_SHA256");
        if (string.IsNullOrEmpty(hash)) return;
        Assert.True(Environment.Is64BitProcess);
        Assert.Equal("1", Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_MINIMAL"));
        var root = Path.GetFullPath("../../../../artifacts", AppContext.BaseDirectory);
        var path = Path.Combine(root, "f13-native/ac_aec3.dll");
        using var locked = File.OpenRead(path);
        Assert.Equal(hash, Convert.ToHexString(SHA256.HashData(locked)));
        var library = NativeLibrary.Load(path, GetType().Assembly, DllImportSearchPath.System32);
        try
        {
            T Export<T>(string name) where T : Delegate =>
                Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(library, name));
            var create = Export<Create>("ac_aec_create");
            var process = Export<ProcessNative>("ac_aec_process");
            var free = Export<Free>("ac_aec_free");
            foreach (var speaker in new[] { "1089", "121", "1221" })
            {
                var voice = new float[48000 * 4];
                using var wav = new WaveFileReader(Path.Combine(root, "deepfilternet/librispeech", speaker + ".wav"));
                Assert.Equal(48000, wav.WaveFormat.SampleRate);
                Assert.Equal(1, wav.WaveFormat.Channels);
                Assert.Equal(16, wav.WaveFormat.BitsPerSample);
                var reader = wav.ToSampleProvider();
                Assert.Equal(voice.Length, reader.Read(voice, 0, voice.Length));
                float scale = 0.65f / voice.Max(Math.Abs);
                for (int i = 0; i < voice.Length; i++) voice[i] *= scale;
                var state = create();
                Assert.NotEqual(0, state);
                try { Trial(speaker, voice, state, process); }
                finally { free(state); }
            }
        }
        finally { NativeLibrary.Free(library); }
    }

    private void Trial(string speaker, float[] voice, nint state, ProcessNative process)
    {
        const int rate = 48000, hop = 480, blocks = 1240, start = 6 * rate;
        var ratio = speaker == "121" ? 0.9995 : 1.0005;
        var path = new EchoPlaybackReference();
        using var source = new Loopback();
        var reference = Noise(14 * rate);
        var render = new float[hop];
        var input = new float[hop];
        var result = new float[hop];
        var fallback = new float[hop];
        var signal = new float[blocks * hop];
        var echo = new float[signal.Length];
        var enhanced = new float[signal.Length];
        var chosen = new float[signal.Length];
        var exchange = new EchoExchange();
        var request = new float[hop];
        int relock = -1;
        var times = new List<double>(blocks);
        var native = new List<double>(blocks);
        voice.CopyTo(signal, start);
        Assert.Equal(-1, process(state, render, input, result, hop - 1, 0));
        Assert.Equal(-1, process(state, render, input, result, hop, 251));
        input[0] = float.NaN;
        Assert.Equal(-2, process(state, render, input, result, hop, 0));

        for (int n = 0; n < blocks; ++n)
        {
            int frame = n * hop;
            var delay = n < 1010 ? 2357 : 4183;
            ulong renderTime = 90000000UL + (ulong)n * 100000;
            ulong micTime = 90000000UL + (ulong)Math.Round(n * 100000 * ratio);
            var now = Math.Max(renderTime, micTime) + 110000;
            source.Clock = new(800000UL + (ulong)frame, rate, renderTime);
            var packet = new MicrophonePacket(hop, hop * 4, Clock: new(16000UL + (ulong)frame, rate, micTime));
            for (int i = 0; i < hop; ++i)
            {
                int j = frame + i;
                source.Stereo[2 * i] = source.Stereo[2 * i + 1] = reference[j];
                echo[j] = (float)EchoAt(reference, j * ratio - delay, ratio);
                input[i] = signal[j] + echo[j] + (float)(0.0008 * Math.Sin(j * 0.17));
            }

            var before = Stopwatch.GetTimestamp();
            Assert.True(path.TryReadPlayback(source, now));
            var metrics = path.Process(1, packet, input, fallback, now);
            if (n >= 1010 && relock == -1 && path.DelayFrames == delay) relock = n;
            exchange.Render(path.Playback, path.BufferDelayMs, input, fallback, metrics.DoubleTalk, chosen.AsSpan(frame, hop));
            long id = exchange.Take(render, request, out var bufferDelay);
            if (id < 0) { fallback.CopyTo(enhanced, frame); continue; }
            Assert.Equal(n, id);
            var call = Stopwatch.GetTimestamp();
            int status = process(state, render, request, result, hop, bufferDelay);
            native.Add(Stopwatch.GetElapsedTime(call).TotalMilliseconds);
            times.Add(Stopwatch.GetElapsedTime(before).TotalMilliseconds);
            Assert.Equal(0, status);
            Assert.True(exchange.Reply(id, result));
            result.CopyTo(enhanced, frame);
        }
        Assert.True(times.Count >= 770);
        Assert.Equal(4183, path.DelayFrames);
        Assert.InRange(relock, 1010, 1050);
        times.Sort();
        native.Sort();
        int lag = 0;
        double best = double.NegativeInfinity;
        for (int offset = 0; offset <= 2 * hop; offset++)
        {
            double dot = 0;
            for (int i = start; i < start + voice.Length; i += 13) dot += signal[i] * enhanced[i + offset];
            if (dot > best) (best, lag) = (dot, offset);
        }
        double Erle(int from, int to)
        {
            double power = 0, residual = 0;
            for (int i = from * hop; i < to * hop; i++)
            {
                power += echo[i] * echo[i];
                residual += Math.Pow(enhanced[i + lag] - signal[i], 2);
            }
            return 10 * Math.Log10(power / Math.Max(1e-20, residual));
        }
        double projection = 0, energy = 0;
        for (int i = start; i < start + voice.Length; ++i)
        {
            projection += enhanced[i + lag] * signal[i];
            energy += signal[i] * signal[i];
        }
        int recovery = -1;
        for (int n = 1010; n < 1230; n++)
            if (n >= relock && Erle(n, n + 5) > 20) { recovery = (n + 5 - 1010) * 10; break; }
        int p = (int)Math.Ceiling(times.Count * 0.99) - 1;
        output.WriteLine(FormattableString.Invariant(
            $"AEC3 {speaker} ratio={ratio} ERLE={Erle(550,600):F2}dB mixed={Erle(600,1000):F2}dB projection={projection/energy:P2} lag={lag} native={native[p]:F3}ms p99={times[p]:F3}ms post={Erle(1170,1230):F2}dB recovery={recovery}ms"));
        enhanced = chosen;
        Assert.Equal(times.Count - EchoExchange.Reserve, exchange.Received);
        Assert.Equal(0, exchange.Drops);
        lag = EchoSelector.Delay + EchoExchange.Reserve * hop;
        double Voice()
        {
            double dot = 0;
            for (int i = start; i < start + voice.Length; i++) dot += enhanced[i + lag] * signal[i];
            return dot / energy;
        }
        output.WriteLine(FormattableString.Invariant(
            $"Hybrid {speaker} ERLE={Erle(550,600):F2}dB mixed={Erle(600,1000):F2}dB voice={Voice():P2}"));
        Assert.True(Erle(550,600) > 25 && Erle(1170,1230) > 25);
        double mixed = Erle(600,1000), kept = Voice();
        var root = Path.GetFullPath("../../../../artifacts/deepfilternet", AppContext.BaseDirectory);
        var rawNeural = new float[chosen.Length];
        DeepFilterNative.Run(root, "FCC68A1AB2EF9E1F718C2E4CBBA368842957379997F3F9FC5C33A6B18C795E66", 6, run =>
        {
            for (int frame = 0; frame < chosen.Length; frame += hop)
            {
                Array.Copy(chosen, frame, input, 0, hop);
                run(input, result);
                result.CopyTo(rawNeural, frame);
            }
        });
        foreach (var mode in new[] { SuppressionMode.Neural, SuppressionMode.Automatic })
        {
            using var mixer = new BufferedMix();
            var chain = new MicrophoneProcessingChain(rate, 1);
            chain.Configure(new() { NoiseReductionEnabled = true, NoiseIntensity = 0.8 });
            enhanced = new float[chosen.Length];
            var sample = new double[1];
            for (int n = 0; n < blocks; n++)
            {
                int frame = n * hop;
                Array.Copy(chosen, frame, input, 0, hop);
                for (int i = 0; i < hop; i++)
                {
                    sample[0] = input[i];
                    chain.Process(sample);
                    fallback[i] = (float)sample[0];
                }
                if (n >= 4) Assert.True(mixer.Replies.Offer(n - 1, rawNeural.AsSpan(frame - hop, hop)));
                mixer.Render(input, fallback, result, mode);
                Assert.Equal(n, mixer.Requests.Take(input));
                result.CopyTo(enhanced, frame);
            }
            lag = EchoSelector.Delay + (EchoExchange.Reserve + BufferedMix.Delay) * hop;
            Assert.True(Array.TrueForAll(enhanced, float.IsFinite));
            Assert.InRange(Voice(), 0.90, 1.10);
            Assert.True(Erle(600,1000) > 20);
            output.WriteLine(FormattableString.Invariant(
                $"F12-{mode} {speaker} ERLE={Erle(550,600):F2}dB mixed={Erle(600,1000):F2}dB voice={Voice():P2}"));
        }
        Assert.InRange(kept, 0.98, 1.02);
        Assert.True(mixed > 20);
        Assert.InRange(recovery, 0, 700);
        Assert.True(times[p] < 10);
    }
}
