using System.Windows;
using System.Windows.Controls;
using System.Windows.Threading;
using System.Windows.Media;
using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public Task DuplicationInterfaceSeparatesValidationFromPresentationAndKeepsStopAvailable() => OnDispatcher(async dispatcher =>
    {
        var engine = new InterfaceDuplication();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher, duplication: engine);
        var vm = shell.Duplication;
        var view = new DuplicationView { DataContext = vm };
        var window = new Window { DataContext = shell, Content = view };
        try
        {
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            var options = Assert.IsType<Expander>(view.FindName("SynchronizationOptions"));
            Assert.True(shell.Basic);
            Assert.True(shell.ShowDuplicationTool);
            Assert.False(shell.ShowAdvancedTools);
            Assert.Equal(Visibility.Collapsed, options.Visibility);
            shell.UseProfessional.Execute(null);
            Assert.Equal(Visibility.Visible, options.Visibility);
            shell.MaximumVolume = 6;
            Assert.Contains("6 %", vm.Guidance);
            vm.SetEndpoints(new([Output, Output with { Id = "copy" }]));
            vm.SourceId = Output.Id;
            vm.CandidateId = "copy";
            vm.Add.Execute(null);
            var row = Assert.Single(vm.Destinations);
            Assert.Equal(6d, row.VolumePercent);
            row.DelayMs = 151;
            vm.LatencyProfile = DuplicationLatencyProfile.Stable;
            shell.CompactMode.Execute(null);
            shell.UseBasic.Execute(null);
            Assert.Equal(Visibility.Collapsed, options.Visibility);
            Assert.Contains("Estable", vm.SynchronizationSummary);
            Assert.Contains("150 ms", row.DelaySummary);
            vm.Start.Execute(null);
            Assert.True(shell.ShowDuplicationActivity);
            Assert.False(shell.ShowAdvancedTools);
            shell.UltraMode.Execute(null);
            Assert.True(shell.Ultra && shell.ShowDuplicationActivity);
            Assert.True(vm.Stop.CanExecute(null));
            Assert.False(row.CanEditDelay);
            vm.Stop.Execute(null);
            Assert.False(shell.ShowDuplicationActivity);
            Assert.True(row.CanEditDelay);
            shell.FullMode.Execute(null);
            vm.ResetSynchronization.Execute(null);
            Assert.Equal(0d, row.DelayMs);
        }
        finally
        {
            window.Close();
            await Task.WhenAll(vm.CloseAsync(), shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    [Fact]
    public Task UltraStopButtonIsBoundAndFitsAtMinimumSize() => OnDispatcher(async dispatcher =>
    {
        var engine = new InterfaceDuplication();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher, duplication: engine);
        var window = new MainWindow { DataContext = shell };
        var vm = shell.Duplication;
        try
        {
            shell.OpenDuplication.Execute(null);
            Assert.True(shell.ShowDuplication);
            vm.SetEndpoints(new([Output, Output with { Id = "copy" }]));
            vm.SourceId = Output.Id;
            vm.CandidateId = "copy";
            vm.Add.Execute(null);
            vm.Start.Execute(null);
            shell.UltraMode.Execute(null);
            var root = Assert.IsAssignableFrom<FrameworkElement>(window.Content);
            var activity = Assert.IsType<ContentControl>(window.FindName("UltraDuplicationActivity"));
            foreach (var language in new[] { shell.UseEnglish, shell.UseSpanish })
            {
                language.Execute(null);
                await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
                root.Measure(new Size(330, 120));
                root.Arrange(new Rect(0, 0, 330, 120));
                root.UpdateLayout();
                Assert.Equal(Visibility.Visible, activity.Visibility);
                var stop = Assert.IsType<Button>(FindButton(activity));
                Assert.Same(vm.Stop, stop.Command);
                Assert.Equal(vm.StopLabel, stop.Content);
                Assert.True(stop.IsEnabled);
                var corner = stop.TranslatePoint(new Point(stop.ActualWidth, stop.ActualHeight), root);
                Assert.InRange(corner.X, 1, 330);
                Assert.InRange(corner.Y, 1, 120);
            }
            vm.Stop.Execute(null);
            Assert.Equal(Visibility.Collapsed, activity.Visibility);
        }
        finally
        {
            window.Close();
            await Task.WhenAll(vm.CloseAsync(), shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }

        static Button? FindButton(DependencyObject parent)
        {
            if (parent is Button button)
                return button;
            for (var i = 0; i < VisualTreeHelper.GetChildrenCount(parent); ++i)
                if (FindButton(VisualTreeHelper.GetChild(parent, i)) is { } child)
                    return child;
            return null;
        }
    });

    [Fact]
    public Task DuplicationInterfaceReportsFreshDigitalQueueOnlyWhenAvailable() => OnDispatcher(async dispatcher =>
    {
        var engine = new InterfaceDuplication();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), Rethrow, dispatcher, duplication: engine);
        var vm = shell.Duplication;
        try
        {
            shell.UseDeveloper.Execute(null);
            vm.SetEndpoints(new([Output, Output with { Id = "copy" }]));
            vm.SourceId = Output.Id;
            vm.CandidateId = "copy";
            vm.Add.Execute(null);
            var row = Assert.Single(vm.Destinations);
            row.DelayMs = 12;
            vm.Start.Execute(null);
            await shell.Diagnostics.ReadAsync();
            Assert.Contains("Retardo adicional · 12 ms", shell.Diagnostics.Text);
            Assert.Contains("Cola digital estimada No disponible", shell.Diagnostics.Text);
            Assert.DoesNotContain("No disponible ms", shell.Diagnostics.Text);
            var notifications = new List<string?>();
            row.PropertyChanged += (_, args) => notifications.Add(args.PropertyName);
            var running = Assert.Single(engine.Snapshot.Destinations);
            engine.Snapshot = engine.Snapshot with
            {
                Destinations = [running with { Synchronization = running.Synchronization with { Primed = true } }]
            };
            await shell.Diagnostics.ReadAsync();
            Assert.Contains($"Cola digital estimada {63d:F1} ms", shell.Diagnostics.Text);
            Assert.Contains(nameof(row.SynchronizationStatus), notifications);
            Assert.DoesNotContain(null, notifications);
            shell.UseEnglish.Execute(null);
            await shell.Diagnostics.ReadAsync();
            Assert.Contains($"Estimated digital queue {63d:F1} ms", shell.Diagnostics.Text);
            Assert.Contains("Additional delay · 12 ms", shell.Diagnostics.Text);
            Assert.Contains("Buffer-based", shell.Diagnostics.Text);
            shell.UseBasic.Execute(null);
            Assert.Empty(shell.Diagnostics.Text);
        }
        finally
        {
            await Task.WhenAll(vm.CloseAsync(), shell.AudioDevices.StopAsync(), shell.Mixer.StopAsync(), shell.Profiles.CloseAsync());
        }
    });

    private sealed class InterfaceDuplication : IAudioDuplication
    {
        public bool IsEnabled => true;
        public int MaxDestinations => 4;
        public DuplicationSnapshot Snapshot { get; set; } = new(DuplicationState.Stopped, []);

        public Task<DuplicationResult> StartAsync(DuplicationRequest request, CancellationToken token = default)
        {
            var sync = new DuplicationSynchronizationMetrics(default, DuplicationCompensationState.BufferOnly,
                15, null, 2, 55, 8, null, .02, false, 45 + request.Destinations[0].DelayMs);
            Snapshot = new(DuplicationState.Running, [new("copy", DuplicationState.Running, Synchronization: sync)]);
            return Task.FromResult(new DuplicationResult(true));
        }

        public Task StopAsync()
        {
            Snapshot = new(DuplicationState.Stopped, []);
            return Task.CompletedTask;
        }

        public Task StopDestinationAsync(string endpointId) => StopAsync();
    }
}
