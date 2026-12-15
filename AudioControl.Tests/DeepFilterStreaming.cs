using System.Diagnostics;
using System.IO;
using AudioControl.Core;
using AudioControl.Audio;

namespace AudioControl.Tests;

public sealed partial class MicrophoneVoiceIsolationTests
{
    [Fact]
    public void F12ModesAndCompatibility()
    {
        Assert.Equal(SuppressionMode.Conventional, Conventional.Suppression);
        var settings = Conventional with { Suppression = SuppressionMode.Automatic };
        Assert.Equal(settings, settings.Normalize());
        Assert.Equal(SuppressionMode.Conventional, (settings with { Suppression = (SuppressionMode)99 }).Normalize().Suppression);
        Assert.Equal(SuppressionMode.Conventional, (settings with { VoiceIsolationEnabled = true }).Normalize().Suppression);
        var unsupported = new MicrophoneProcessingChain(44100, 2, neuralAvailable: true);
        unsupported.Configure(settings);
        Assert.Equal(SuppressionStatus.Unsupported, unsupported.Suppression);
        var selector = new NoiseSelector();
        var random = new Random(992);
        var input = new float[480];
        void Feed(double voice, int frames)
        {
            for (int n = 0; n < frames; n++)
            {
                for (int i = 0; i < input.Length; i++)
                    input[i] = (float)(random.NextDouble() * 0.02 - 0.01 + voice);
                selector.Select(input, SuppressionMode.Automatic);
            }
        }
        Feed(0, 100);
        Assert.True(selector.Neural);
        Feed(0.017, 300);
        Assert.True(selector.Neural);
        Feed(0.04, 100);
        Assert.False(selector.Neural);
        Feed(0.017, 300);
        Assert.False(selector.Neural);
        Feed(0, 100);
        Assert.True(selector.Neural);
    }

    [Fact]
    public void F12ProfileAndAlignedModeChanges()
    {
        var input = new float[480];
        var dsp = new float[480];
        var rendered = new float[480];
        using var mixer = new BufferedMix();
        for (int n = 0; n < 60; n++)
        {
            var mode = n < 16 ? SuppressionMode.Neural : n < 30 ? SuppressionMode.Conventional :
                n < 45 ? SuppressionMode.Automatic : SuppressionMode.Neural;
            var settings = Conventional with { Suppression = mode };
            var json = System.Text.Json.JsonSerializer.Serialize(settings);
            Assert.Equal(settings, System.Text.Json.JsonSerializer.Deserialize<MicrophoneProcessingSettings>(json));
            Array.Fill(input, n / 100f);
            Array.Fill(dsp, n / 100f);
            if (n >= 4 && mode != SuppressionMode.Conventional)
                Assert.True(mixer.Replies.Offer(n - 1, input));
            mixer.Render(input, dsp, rendered, mode);
            var expected = Math.Max(0, n - BufferedMix.Delay) / 100f;
            // Pure DC contains no estimated noise. All paths must deliver the same timestamp.
            Assert.True(Array.TrueForAll(rendered, x => Math.Abs(x - expected) < 1e-6));
            if (mode == SuppressionMode.Conventional) Assert.Equal(-1, mixer.Requests.Peek());
            else Assert.Equal(n, mixer.Requests.Take(input));
        }
    }

    [Fact]
    public void F12ProgressiveCalibration()
    {
        var mix = new NoiseSelector();
        var input = new float[480];
        for (int i = 0; i < 50; i++) Assert.Equal(0, mix.Select(input, SuppressionMode.Neural).Native);
        var random = new Random(992);
        void Noise(double scale)
        {
            for (int i = 0; i < input.Length; i++)
                input[i] = (float)((random.NextDouble() * 2 - 1) * Math.Sqrt(3) * scale);
        }
        for (int i = 0; i < 250; i++)
        {
            Noise(0.01);
            var previous = mix.Wet;
            Assert.InRange(mix.Select(input, SuppressionMode.Neural).Native - previous, -0.25001, 0.05001);
        }
        Assert.Equal(1, mix.Wet);
        Array.Fill(input, 0.1f);
        for (int i = 0; i < 30; i++) mix.Select(input, SuppressionMode.Neural);
        Assert.Equal(0, mix.Wet);
        Assert.InRange(mix.Floor, 0.029, 0.04);
        for (int i = 0; i < 500; i++) { Noise(0.02); mix.Select(input, SuppressionMode.Neural); }
        Assert.InRange(mix.Floor, 0.17, 0.21);
        Assert.Equal(1, mix.Wet);
    }

    [Fact]
    public void F12QueueAndSwitching()
    {
        using var mixer = new BufferedMix();
        var input = new float[480];
        var fallback = new float[480];
        var result = new float[480];
        // Known discontinuity of 0.5 between paths. Dropping replies must ramp to DSP.
        float previous = 0;
        double peak = 0;
        for (int n = 0; n < 20; n++)
        {
            Array.Fill(input, 0.25f);
            Array.Fill(fallback, -0.25f);
            if (n is >= 4 and <= 11) Assert.True(mixer.Replies.Offer(n - 1, input));
            mixer.Render(input, fallback, result);
            if (n < 6) Assert.All(result, x => Assert.Equal(0, x));
            if (n == 10) Assert.Equal(0.25f, result[^1]);
            if (n >= 14) Assert.All(result, x => Assert.Equal(-0.25f, x));
            if (n == 6) previous = -0.25f;
            foreach (var x in result)
            {
                peak = Math.Max(peak, Math.Abs(x - previous));
                previous = x;
            }
        }
        Assert.Equal(20 - FrameQueue.Capacity, mixer.Drops);
        Assert.InRange(peak, 0.001, 0.00105);
        for (int n = 0; n < FrameQueue.Capacity; n++) Assert.Equal(n, mixer.Requests.Take(result));
        Assert.Equal(-1, mixer.Requests.Take(result));
        for (int i = 0; i < FrameQueue.Capacity; i++) Assert.True(mixer.Replies.Offer(i, input));
        Assert.False(mixer.Replies.Offer(99, input));
        mixer.Render(input, fallback, result);
        Assert.Equal(-1, mixer.Replies.Peek());
        Assert.All(result, x => Assert.Equal(-0.25f, x));
        output.WriteLine($"Switch peak={peak:F6}");
    }

    [Fact]
    public async Task F12PackagedProcessingChain()
    {
        if (Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_PACKAGED") != "1") return;
        Assert.True(AudioControl.App.App.ValidationDistribution && AudioControl.App.App.NeuralAvailable);
        var chain = new MicrophoneProcessingChain(Rate, 1, neuralAvailable: true);
        var frame = new double[1];
        var random = new Random(992);
        var clock = Stopwatch.StartNew();
        var seen = new HashSet<SuppressionMode>();
        try
        {
            for (int n = 0; n < 360; n++)
            {
                var wait = 10 * n - (int)clock.ElapsedMilliseconds;
                if (wait > 0) await Task.Delay(wait);
                var mode = n < 180 ? SuppressionMode.Neural : n < 320 ? SuppressionMode.Automatic : SuppressionMode.Conventional;
                chain.Configure(Conventional with { Suppression = mode });
                for (int i = 0; i < 480; i++)
                {
                    frame[0] = NoiseSample("variable", n * 480 + i, random);
                    chain.Process(frame);
                    if (!double.IsFinite(frame[0])) Assert.Fail("Non-finite output");
                }
                if (chain.Suppression == SuppressionStatus.Neural) seen.Add(mode);
            }
            Assert.Contains(SuppressionMode.Neural, seen);
            Assert.Contains(SuppressionMode.Automatic, seen);
            Assert.Equal(SuppressionStatus.Off, chain.Suppression);
            chain.ClearSamples();
            frame[0] = 0;
            chain.Process(frame);
            Assert.Equal(0, frame[0]);
        }
        finally { chain.Reset(); }
    }

    [Fact]
    public async Task F12BufferedRecovery()
    {
        var sha = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_DLL_SHA256");
        if (string.IsNullOrEmpty(sha)) return;
        var root = Path.GetFullPath("../../../../artifacts/deepfilternet", AppContext.BaseDirectory);
        using var mixer = new BufferedMix();
        var chain = new MicrophoneProcessingChain(Rate, 1);
        chain.Configure(Conventional);
        var input = new float[480];
        var fallback = new float[480];
        var expected = new float[480 * BufferedMix.Delay];
        var frame = new double[1];
        var result = new float[480];
        using var stop = new CancellationTokenSource();
        var random = new Random(992);
        // Compare equal positions against both adjacent hops, before and after restart.
        var source = new float[400 * 480];
        var correlation = new double[2, 3];
        int failures = 0, served = 0, backed = 0, resumes = 0;
        bool active = false;
        var app = Environment.GetEnvironmentVariable("AUDIOCONTROL_F12_TEST_APP");
        var worker = Task.Run(() => NeuralStream.Supervise(mixer,
            () => string.IsNullOrEmpty(app)
                ? new ProcessStartInfo(Path.Combine(root, "worker/DeepFilterNative.exe")) { ArgumentList = { root, sha } }
                : new ProcessStartInfo(app, "--f12-worker"),
            () => true, stop.Token, (id, child) =>
            {
                if (id < 170 || failures != 0) return;
                failures++;
                child.Kill();
                child.WaitForExit(2000);
            }));
        var times = new double[400];
        try
        {
            // The test clock paces capture. Render never waits on the worker or on IPC.
            var clock = Stopwatch.StartNew();
            for (int n = 0; n < times.Length; n++)
            {
                var remaining = n * 10 - (int)clock.ElapsedMilliseconds;
                if (remaining > 0) await Task.Delay(remaining);
                for (int i = 0; i < 480; i++)
                {
                    var t = n * 480 + i;
                    input[i] = (float)(0.2 * Harmonics((double)t / Rate, 180) + NoiseSample("variable", t, random));
                    frame[0] = input[i];
                    chain.Process(frame);
                    fallback[i] = (float)frame[0];
                }
                input.CopyTo(source, n * 480);
                var before = mixer.Blend;
                var start = Stopwatch.GetTimestamp();
                mixer.Render(input, fallback, result, SuppressionMode.Automatic);
                times[n] = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
                var offset = n % BufferedMix.Delay * 480;
                if (before == 0 && mixer.Blend == 0)
                {
                    Assert.True(result.AsSpan().SequenceEqual(expected.AsSpan(offset, 480)));
                    backed++;
                    active = false;
                }
                if (mixer.Blend == 1)
                {
                    if (!active) resumes++;
                    active = true;
                    served++;
                    if (before == 1 && n >= BufferedMix.Delay + 1)
                    {
                        for (int k = 0; k < 3; k++)
                        {
                            int pos = (n - BufferedMix.Delay + k - 1) * 480;
                            for (int i = 0; i < 480; i++)
                                correlation[n < 170 ? 0 : 1, k] += result[i] * source[pos + i];
                        }
                    }
                }
                fallback.CopyTo(expected, offset);
                Assert.True(Array.TrueForAll(result, float.IsFinite));
            }
        }
        finally
        {
            stop.Cancel();
            mixer.Pending.Set();
            await worker.WaitAsync(TimeSpan.FromSeconds(4));
        }
        Array.Sort(times);
        output.WriteLine(FormattableString.Invariant(
            $"Buffered native={served} dsp={backed} resumes={resumes} faults={failures} drops={mixer.Drops} switch={mixer.MaxSwitchStep:F6} renderP99={times[395]:F4}ms max={times[^1]:F4}ms"));
        for (int part = 0; part < 2; part++)
            Assert.True(correlation[part, 1] > Math.Max(correlation[part, 0], correlation[part, 2]));
        Assert.Equal(1, failures);
        Assert.True(resumes >= 2 && served > 100 && backed > BufferedMix.Delay && mixer.Drops > 0);
        Assert.True(times[395] < 10 && mixer.MaxSwitchStep < 0.001);

    }
}
