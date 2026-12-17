using System.Runtime.InteropServices;
using AudioControl.Audio;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed class VirtualMicrophoneSignalTests
{
    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    public void SinkReceivesTheSameSignalMeasuredAtTheOutput(int mode)
    {
        var format = new MicrophoneFormat(48000, 1, 32, 32, true);
        var sink = new Sink();
        var signal = new MicrophoneSignal(format, 480, sink: sink);
        var local = new MicrophoneSignal(format, 480);
        var settings = mode switch
        {
            1 => MicrophoneProcessingSettings.Default with { ManualGainEnabled = true, ManualGainDb = 6, GateEnabled = true },
            2 => MicrophoneProcessingSettings.Default with { VoiceIsolationEnabled = true },
            3 => MicrophoneProcessingSettings.Default with { NoiseReductionEnabled = true, Suppression = SuppressionMode.Automatic },
            _ => MicrophoneProcessingSettings.Default
        };
        var input = Enumerable.Range(0, 480).Select(i => i == 30 ? float.NaN : 0.1f * MathF.Sin(i * 0.13f)).ToArray();
        for (var block = 0; block < 16; block++)
        {
            var bytes = MemoryMarshal.AsBytes(input.AsSpan());
            var packet = new MicrophonePacket(input.Length, bytes.Length);
            signal.Measure(bytes, packet, settings);
            local.Measure(bytes, packet, settings);
            var expected = local.Publish(default, default);
            var actual = signal.Publish(default, default);
            Assert.Equal(expected.Processing, actual.Processing);
            Assert.Equal(expected.Suppression, actual.Suppression);
            Assert.Equal(expected.SanitizedSamples, actual.SanitizedSamples);
            Assert.Equal(actual.Processing.OutputRms, Math.Sqrt(sink.Samples.Average(s => (double)s * s)), 6);
            if (mode == 0)
                Assert.Equal(input.Select(x => float.IsFinite(x) ? x : 0), sink.Samples);
        }

        signal.Measure([], new(12, 0, Silent: true), settings);
        Assert.All(sink.Samples, s => Assert.Equal(0, s));
        signal.Measure([], new(4, 0), settings);
        Assert.Equal(1, sink.Invalidations);
        Assert.Equal(17, sink.Writes);
        signal.Measure(MemoryMarshal.AsBytes(input.AsSpan(0, 64)), new(64, 256, Discontinuity: true), settings);
        Assert.Equal(2, sink.Invalidations);
        Assert.Equal(64, sink.Samples.Length);
    }

    [Fact]
    public async Task F13WithoutPlaybackKeepsDelayedFallbackAndReleasesItsWorker()
    {
        var sink = new Sink();
        var tasks = new List<Task>();
        var format = new MicrophoneFormat(48000, 1, 32, 32, true);
        var signal = new MicrophoneSignal(format, 480, echoAvailable: true, sink: sink, retiring: tasks.Add,
            createEcho: live => new EchoStream(live, new EchoWorker(executable: "rc8c-no-native-worker.exe"), usePlayback: false));
        var frame = new float[480];
        var settings = MicrophoneProcessingSettings.Default with { EchoCancellation = true };
        var samples = new List<float>();
        try
        {
            for (var index = 0; index < 12; index++)
            {
                Array.Clear(frame);
                if (index == 3)
                    frame[10] = 0.4f;
                signal.Measure(MemoryMarshal.AsBytes(frame.AsSpan()), new(480, 1920), settings);
                samples.AddRange(sink.Samples);
            }
            Assert.Equal(EchoStatus.Waiting, signal.Publish(default, default).Echo);
            Assert.Equal(3 * 480 + 10 + EchoStream.Delay, samples.FindIndex(s => s != 0));
            Assert.Equal(0.4f, samples.Max(), 6);
        }
        finally
        {
            signal.Clear();
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    [Theory]
    [InlineData(SuppressionMode.Neural)]
    [InlineData(SuppressionMode.Automatic)]
    public async Task F12KeepsAlignedDspWhenTheWorkerCannotStart(SuppressionMode mode)
    {
        var sink = new Sink();
        var tasks = new List<Task>();
        var format = new MicrophoneFormat(48000, 1, 32, 32, true);
        var signal = new MicrophoneSignal(format, 480, neuralAvailable: true, sink: sink,
            retiring: tasks.Add, createNeural: live => new NeuralStream(live, "rc8c-no-native-worker.exe"));
        var conventional = new Sink();
        var baseline = new MicrophoneSignal(format, 480, sink: conventional);
        var settings = MicrophoneProcessingSettings.Default with { NoiseReductionEnabled = true, Suppression = mode };
        var frame = new float[480];
        var history = new List<float[]>();
        try
        {
            for (var index = 0; index < 17; index++)
            {
                for (var i = 0; i < frame.Length; i++)
                    frame[i] = 0.1f * MathF.Sin(index * 480 + i * 0.04f);
                var pcm = MemoryMarshal.AsBytes(frame.AsSpan());
                var packet = new MicrophonePacket(480, pcm.Length);
                baseline.Measure(pcm, packet, settings with { Suppression = SuppressionMode.Conventional });
                history.Add(conventional.Samples);
                signal.Measure(pcm, packet, settings);
                if (index >= BufferedMix.Delay + 2)
                    Assert.Equal(history[index - BufferedMix.Delay - 1], sink.Samples, new SampleEquality());
            }
            Assert.Equal(SuppressionStatus.Fallback, signal.Publish(default, default).Suppression);
        }
        finally
        {
            signal.Clear();
            baseline.Clear();
            await Task.WhenAll(tasks).WaitAsync(TimeSpan.FromSeconds(5));
        }
    }

    private sealed class SampleEquality : IEqualityComparer<float>
    {
        public bool Equals(float x, float y) => MathF.Abs(x - y) < 1e-6f;
        public int GetHashCode(float obj) => 0;
    }

    private sealed class Sink : IProcessedAudioSink
    {
        public float[] Samples = [];
        public int Writes;
        public int Invalidations;
        public void Invalidate() => Invalidations++;
        public void Write(ReadOnlySpan<float> samples, MicrophonePacket packet)
        {
            Writes++;
            Samples = samples.ToArray();
        }
    }
}
