using System.Collections.Concurrent;
using System.Diagnostics;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Threading;
using AudioControl.App;
using AudioControl.Audio;
using AudioControl.Core;
using Xunit.Abstractions;

namespace AudioControl.Tests;

public sealed class VolumePathTests(ITestOutputHelper output)
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public Task ContinuousDrag(bool sessions) => AudioEndpointViewModelTests.OnDispatcher(async dispatcher =>
    {
        var port = new TestPort();
        var controller = new AudioEndpointController(_ => port, () => { }, Guid.NewGuid(), Fail);
        var endpoint = new AudioEndpointRowViewModel(new("a", "Test", AudioDirection.Output,
            AudioDeviceState.Active, 0, 23, false), new("a", "Test", "", "", "", ""), controller, k => k, Fail, dispatcher);
        var monitor = new AudioSessionMonitor(_ => port, Fail);
        monitor.SetEndpoints([new("a", "Test")]);
        var mixer = new MixerViewModel(monitor, k => k, Fail, dispatcher);
        using var timeout = new CancellationTokenSource(5000);
        mixer.Start();
        try
        {
            while (mixer.Groups.Count == 0)
                await Task.Delay(5, timeout.Token);
            var slider = new Slider { Maximum = 100, DataContext = sessions ? mixer.Groups[0] : endpoint };
            slider.SetBinding(Slider.ValueProperty, new Binding("SliderValue") { Mode = BindingMode.TwoWay,
                UpdateSourceTrigger = UpdateSourceTrigger.PropertyChanged });
            await Dispatcher.Yield(DispatcherPriority.ApplicationIdle);
            Assert.Equal(23, slider.Value);
            var sent = new long[100];
            using var process = Process.GetCurrentProcess();
            var cpu = process.TotalProcessorTime;
            for (var value = 30; value <= 69; value++)
            {
                sent[value] = Stopwatch.GetTimestamp();
                slider.SetCurrentValue(Slider.ValueProperty, (double)value);
                await Task.Delay(10, timeout.Token);
            }
            while (port.Percent != 69)
                await Task.Delay(5, timeout.Token);
            var elapsed = Stopwatch.GetElapsedTime(sent[30]);
            var cost = process.TotalProcessorTime - cpu;
            var writes = port.Events.ToArray();
            var delay = writes.Select(w => Stopwatch.GetElapsedTime(sent[w.Value], w.Time).TotalMilliseconds).Order().ToArray();
            output.WriteLine($"sessions={sessions} n={writes.Length} first={Stopwatch.GetElapsedTime(sent[30], writes[0].Time).TotalMilliseconds:F1} ms " +
                $"median={delay[delay.Length / 2]:F1} p95={delay[(int)Math.Ceiling(delay.Length * .95) - 1]:F1} " +
                $"last={Stopwatch.GetElapsedTime(sent[69], writes[^1].Time).TotalMilliseconds:F1} elapsed={elapsed.TotalMilliseconds:F1} cpu={cost.TotalMilliseconds:F1} ms");
            Assert.All(writes, w => Assert.NotEqual(Environment.CurrentManagedThreadId, w.Thread));
            Assert.InRange(writes.Length, 2, 40);
            Assert.True(writes[0].Time < sent[69]);
            Assert.Equal(writes.Select(w => w.Value).Distinct().Order(), writes.Select(w => w.Value));
            Assert.Equal(69, writes[^1].Value);
        }
        finally
        {
            await mixer.StopAsync();
            await endpoint.DetachAsync();
        }
    });

    private static void Fail(string _, Exception error) => throw error;

    private sealed class TestPort : IAudioEndpointSession, IAudioSessionSource, ISessionVolume
    {
        private readonly AudioSession session = MixerControlViewModelTests.Controllable("drag");
        public readonly ConcurrentQueue<(int Value, long Time, int Thread)> Events = new();
        public volatile int Percent = 23;
        public bool IsActive() => true;
        public bool IsAvailable() => true;
        public int? ReadVolume() => Percent;
        float ISessionVolume.ReadVolume() => Percent / 100f;
        public void SetVolume(float value) => WriteVolume((int)Math.Round(value * 100), Guid.Empty);
        public void WriteVolume(int percent, Guid context)
        {
            Events.Enqueue((percent, Stopwatch.GetTimestamp(), Environment.CurrentManagedThreadId));
            Percent = percent;
        }
        public bool? ReadMute() => false;
        bool ISessionVolume.ReadMute() => false;
        public void WriteMute(bool value, Guid context) => throw new InvalidOperationException();
        public void SetMute(bool value) => throw new InvalidOperationException();
        public ISessionVolume? Resolve(AudioSessionTarget target) => session.ControlTarget == target ? this : null;
        public AudioSessionInventory Read(IReadOnlyList<AudioSessionEndpoint> endpoints, bool forceEnumeration) =>
            new([session with { VolumePercent = Percent }]);
        public IReadOnlyDictionary<AudioSessionKey, int> ReadPeaks() => new Dictionary<AudioSessionKey, int>();
        public void Dispose() { }
    }
}
