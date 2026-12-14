using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using AudioControl.App;
using AudioControl.Core;
using static AudioControl.Tests.AudioEndpointViewModelTests;
using static AudioControl.Tests.AudioSessionGroupingTests;

namespace AudioControl.Tests;

public sealed class MixerControlViewModelTests
{
    [Fact]
    public Task OnlyVisibleMetersUpdateAndNavigationRestoresLastSample() => OnDispatcher(async dispatcher =>
    {
        var fake = new MixerService(Controllable("one"));
        var mixer = Start(fake, dispatcher);
        var endpoints = 0;
        mixer.PeaksChanged += values => endpoints = values.Count;
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            mixer.SetVisible(true, groups: false);
            fake.PublishMarker();
            await Until(() => endpoints == 1);
            var group = Assert.Single(mixer.Groups);
            Assert.False(group.HasPeak);
            mixer.SetVisible(true, devices: false);
            Assert.Equal(19, group.Peak);
            Assert.Equal(0, endpoints);
            mixer.SetVisible(false);
            Assert.False(group.HasPeak);
            Assert.Empty(mixer.Peaks);
            Assert.Empty(fake.Operations);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task PolicyCoversGroupResetAndPendingSessionWrite() => OnDispatcher(async dispatcher =>
    {
        var policy = new VolumePolicy(false, 52);
        var fake = new MixerService(Controllable("one"));
        var mixer = Start(fake, dispatcher, () => policy);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var group = Assert.Single(mixer.Groups);
            group.ResetVolume.Execute(null);
            await Until(() => group.SliderValue == 52 && group.Pending == "");
            var session = Assert.Single(group.Sessions);
            session.SliderValue = 38;
            policy = new(true, 52);
            mixer.RefreshVolumePolicy();
            Assert.False(group.ResetVolume.CanExecute(null));
            Assert.False(session.CanVolume);
            Assert.Equal(52, session.SliderValue);
            session.SliderValue = 42;
            mixer.CommitDraft();
            Assert.Equal(52, Assert.Single(fake.Operations).Percent);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task StaleMuteSnapshotCannotOverrideConfirmationAndSecondClickUnmutes() => OnDispatcher(async dispatcher =>
    {
        var session = Controllable("one");
        var fake = new MixerService(session);
        var mixer = Start(fake, dispatcher);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var row = Assert.Single(Assert.Single(mixer.Groups).Sessions);
            Assert.True(row.ToggleMute.CanExecute(null));
            Assert.Empty(fake.Operations);

            row.ToggleMute.Execute(null);
            await Until(() => row.MuteLabel == "AudioUnmuteButton");
            var lostConfirmation = false;
            row.PropertyChanged += (_, _) => lostConfirmation |= row.MuteLabel != "AudioUnmuteButton";
            mixer.SetVisible(true);
            fake.Publish(1, session);
            fake.PublishMarker();
            await Until(() => Assert.Single(mixer.Groups).Peak == 19);
            Assert.False(lostConfirmation);
            Assert.Equal("AudioUnmuteButton", row.MuteLabel);

            row.ToggleMute.Execute(null);
            await Until(() => row.MuteLabel == "AudioMuteButton");
            Assert.Equal(new[] { true, false }, fake.MuteWrites);
            Assert.Contains("23", row.Volume);
            Assert.True(row.ToggleMute.CanExecute(null));

            var external = fake.Current.Single() with { IsMuted = true, VolumePercent = 8 };
            fake.External(external);
            await Until(() => row.MuteLabel == "AudioUnmuteButton" && row.SliderValue == 8);
            Assert.Equal(2, fake.Operations.Count);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task GroupActionTargetsOnlySessionsVisibleUnderBothFilters() => OnDispatcher(async dispatcher =>
    {
        var first = Controllable("one");
        var inactive = Controllable("two") with { State = AudioStreamState.Inactive };
        var otherOutput = Controllable("three", "b") with { VolumePercent = 9, IsMuted = true };
        var fake = new MixerService(first, inactive, otherOutput);
        var mixer = Start(fake, dispatcher);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var group = Assert.Single(mixer.Groups);
            Assert.Contains("MixerMixed", group.Volume);
            Assert.Contains("MixerMixed", group.Mute);
            Assert.False(group.HasSliderValue);

            mixer.EndpointFilter = "a";
            mixer.StateFilter = AudioSessionFilter.Active;
            Assert.Contains("1", group.Scope);
            Assert.Same(group, Assert.Single(mixer.Groups));
            Assert.Equal(first.Key, Assert.Single(group.Sessions).Key);
            group.ResetVolume.Execute(null);
            await Until(() => group.SliderValue == 100 && group.Pending == "");
            Assert.Equal(first.ControlTarget, Assert.Single(Assert.Single(fake.Operations).Targets));
            Assert.Equal(new int?[] { 100, 23, 9 }, fake.Current.Select(session => session.VolumePercent));

            mixer.EndpointFilter = "";
            mixer.StateFilter = AudioSessionFilter.All;
            group.ResetVolume.Execute(null);
            Assert.Equal(3, fake.Operations[1].Targets.Length);
            Assert.All(fake.Current, item => Assert.Equal(100, item.VolumePercent));
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task QuickSliderKeepsLastValueAndCapturedSessionsAcrossAnArrivalAndAnInFlightWrite() => OnDispatcher(async dispatcher =>
    {
        var first = Controllable("one");
        var late = Controllable("two", "b");
        var fake = new MixerService(first);
        var mixer = Start(fake, dispatcher);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var group = Assert.Single(mixer.Groups);
            group.SliderValue = 15;
            group.SliderValue = 16;
            group.SliderValue = 17;
            Assert.Empty(fake.Operations);
            await Until(() => fake.Operations.Count == 1 && group.Pending == "");
            Assert.Equal(17, fake.Operations[0].Percent);

            group.SliderValue = 30;
            fake.External(fake.Current[0], late);
            await Until(() => group.Sessions.Count == 2);
            group.SliderValue = 41;
            mixer.CommitDraft();
            Assert.Equal(41, fake.Operations[1].Percent);
            Assert.Equal(first.ControlTarget, Assert.Single(fake.Operations[1].Targets));
            Assert.Equal(23, fake.Current[1].VolumePercent);

            var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            fake.BeforeNextResult = gate.Task;
            group.SliderValue = 56;
            mixer.CommitDraft();
            Assert.NotEmpty(group.Pending);
            group.SliderValue = 72;
            mixer.CommitDraft();
            gate.SetResult();
            await Until(() => group.Pending == "");
            Assert.Equal(72, group.SliderValue);
            Assert.All(fake.Current, item => Assert.Equal(72, item.VolumePercent));
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task SlowMixerCoalescesDuringDragAndPreservesTargetsAndExpandedSession() => OnDispatcher(async dispatcher =>
    {
        var first = Controllable("one");
        var fake = new MixerService(first);
        var mixer = Start(fake, dispatcher);
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var row = mixer.Groups[0];
            mixer.Personalization.Professional = true;
            row.IsExpanded = true;
            var view = new MixerView { DataContext = mixer };
            Layout(view);
            var session = Assert.Single(row.Sessions);
            Slider SessionSlider() => Assert.Single(Find<Slider>(view), s => s.DataContext == session);
            var before = SessionSlider();
            row.DragTargets = row.Targets;
            fake.BeforeNextResult = gate.Task;
            row.SliderValue = 28;
            await Until(() => fake.Operations.Count == 1);
            fake.External(fake.Current[0], Controllable("late", "b"));
            await Until(() => row.Sessions.Count == 2);
            Layout(view);
            Assert.Same(before, SessionSlider());
            Assert.True(row.IsExpanded);
            for (int i = 30; i <= 36; i++)
            {
                row.SliderValue = i;
                await Task.Delay(20);
            }
            row.DragTargets = null;
            Assert.Single(fake.Operations);
            gate.SetResult();
            await Until(() => row.Pending == "");
            Assert.Equal(new int?[] { 28, 36 }, fake.Operations.Select(operation => operation.Percent));
            Assert.All(fake.Operations, operation => Assert.Equal(first.ControlTarget, Assert.Single(operation.Targets)));
            Assert.Equal(23, fake.Current[1].VolumePercent);
        }
        finally
        {
            gate.TrySetResult();
            await mixer.StopAsync();
        }
    });

    [Fact]
    public Task GroupShowsPartialResultsAndKeepsHealthyControlsAvailable() => OnDispatcher(async dispatcher =>
    {
        var first = Controllable("one");
        var second = Controllable("two", "b");
        var fake = new MixerService(first, second) { RejectedTarget = second.ControlTarget };
        var mixer = Start(fake, dispatcher);
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var row = Assert.Single(mixer.Groups);
            row.ResetVolume.Execute(null);
            await Until(() => row.Error == "1 · 2");
            Assert.Equal(100, row.Sessions[0].SliderValue);
            Assert.Equal(23, row.Sessions[1].SliderValue);
            Assert.Equal("MixerWriteFailed", row.Sessions[1].Error);
            Assert.True(row.Sessions[1].ResetVolume.CanExecute(null));
            Assert.Contains("MixerMixed", row.Volume);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task WpfSliderAndButtonsStayBoundAndSnapshotsDoNotWrite() => OnDispatcher(async dispatcher =>
    {
        var initial = Controllable("one") with { IsMuted = true };
        var fake = new MixerService(initial);
        var mixer = Start(fake, dispatcher);
        mixer.Personalization.Professional = true;
        var view = new MixerView { DataContext = mixer };
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            var group = Assert.Single(mixer.Groups);
            group.IsExpanded = true;
            Layout(view);
            var controls = Find<Slider>(view).ToArray();
            Assert.Equal(2, controls.Length);
            var slider = controls[0];
            var track = Assert.IsType<Track>(slider.Template.FindName("PART_Track", slider));
            Assert.True(track.ValueFromPoint(new Point(track.ActualWidth * 0.75, 0)) > 23);
            Assert.True(slider.Focusable);
            Assert.Equal(23d, slider.Value);
            Assert.Empty(fake.Operations);

            slider.SetCurrentValue(RangeBase.ValueProperty, 11d);
            await Until(() => fake.Operations.Count == 1);
            Assert.Equal(11, fake.Operations[0].Percent);
            fake.External(fake.Current[0] with { VolumePercent = 43 });
            await Until(() => slider.Value == 43d);
            Assert.Single(fake.Operations);

            var mute = Assert.Single(Find<Button>(view), button => button.DataContext == group && button.Content as string == "AudioUnmuteButton");
            mute.Command.Execute(null);
            await Until(() => Equals(mute.Content, "AudioMuteButton"));
            Assert.False(Assert.Single(fake.MuteWrites));

            fake.External(fake.Current[0] with { ControlTarget = null, State = AudioStreamState.Expired });
            await Until(() => !slider.IsEnabled);
            Assert.False(mute.Command.CanExecute(null));
            Assert.False(group.ResetVolume.CanExecute(null));
            Assert.Equal(0d, track.Thumb.Opacity);
            Assert.Equal(2, fake.Operations.Count);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task RoutingTemplateKeepsWindowsAvailableAndFiltersCannotHideAnAmbiguousOwner() => OnDispatcher(async dispatcher =>
    {
        var session = Controllable("one") with
        {
            Key = new("a", "instance:one"), ProcessCreation = 17,
            Application = new(@"exe:C:\APPS\CHROME.EXE", "Chrome", default)
        };
        var fake = new MixerService(session);
        var requests = new List<RoutingRequest>();
        var routing = new RoutingProcessClient(true, (request, _) =>
        {
            requests.Add(request);
            return Task.FromResult(new RoutingResult(RoutingStatus.Ready,
                [new(ApplicationOutputRole.Console, "a", true), new(ApplicationOutputRole.Multimedia, "a", true)], ["a"], true));
        });
        var mixer = new MixerViewModel(fake, key => key, (_, error) => throw error, dispatcher, routing);
        var output = new AudioDevice("a", "Speakers", AudioDirection.Output, AudioDeviceState.Active, 0, 23, false);
        mixer.SetEndpoints(new([output, output with { Id = "b", Name = "Headset" }]));
        mixer.Start();
        var view = new MixerView { DataContext = mixer };
        try
        {
            await Until(() => mixer.Groups.Count == 1);
            Layout(view);
            var windows = Assert.Single(Find<Button>(view), value => value.Command == mixer.OpenWindowsMixer);
            Assert.True(windows.Focusable && windows.IsEnabled);
            Assert.Equal(Visibility.Visible, windows.Visibility);
            mixer.Personalization.Professional = true;
            Layout(view);
            var row = Assert.IsType<MixerRoutingRow>(mixer.Groups[0].Routing);
            var check = Assert.Single(Find<Button>(view), value => value.Command == row.Inspect);
            Assert.True(check.Focusable && check.IsEnabled);
            check.Command.Execute(null);
            await Until(() => row.CanSelect);
            Layout(view);
            var selector = Assert.Single(Find<ComboBox>(view), value => value.DataContext == row);
            Assert.Equal("RoutingOutput", System.Windows.Automation.AutomationProperties.GetName(selector));
            Assert.True(selector.Focusable && selector.IsEnabled);
            selector.SelectedValue = "b";
            await Until(() => row.CanApply);
            mixer.EndpointFilter = "a";
            fake.External(session, session with { Key = new("b", "instance:two"), InstanceId = "two", ProcessId = 79 });
            await Until(() => row.Status == "RoutingAmbiguous");
            Assert.Single(mixer.Groups[0].Sessions);
            row.Apply.Execute(null);
            Assert.Equal(RoutingRequestKind.Inspect, Assert.Single(requests).Kind);
            Assert.Empty(fake.Operations);
        }
        finally { await mixer.StopAsync(); }
    });

    private static MixerViewModel Start(MixerService fake, System.Windows.Threading.Dispatcher dispatcher,
        Func<VolumePolicy>? volumePolicy = null)
    {
        var mixer = new MixerViewModel(fake, key => key switch
        {
            "AudioVolume" or "AudioMute" or "MixerPid" or "MixerFilteredScope" => "{0}",
            "MixerIdentifiers" or "AudioControlName" or "MixerWriteSummary" => "{0} · {1}",
            _ => key
        }, (_, error) => throw new InvalidOperationException("Unexpected mixer error", error), dispatcher, volumePolicy: volumePolicy);
        mixer.Start();
        return mixer;
    }

    internal static AudioSession Controllable(string id, string endpoint = "a")
    {
        var session = Session(id, endpoint, volume: 23, muted: false);
        return session with { ControlTarget = new(session.Key, Guid.NewGuid()) };
    }

    private static async Task Until(Func<bool> condition)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(4));
        while (!condition())
            await Task.Delay(10, timeout.Token);
    }

    private static void Layout(FrameworkElement view)
    {
        view.Measure(new Size(650, 1400));
        view.Arrange(new Rect(0, 0, 650, 1400));
        view.UpdateLayout();
    }

    private static IEnumerable<T> Find<T>(DependencyObject root) where T : DependencyObject
    {
        if (root is T value)
            yield return value;
        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            foreach (var child in Find<T>(VisualTreeHelper.GetChild(root, index)))
                yield return child;
        }
    }

    internal sealed class MixerService(params AudioSession[] initial) : IAudioSessionMonitor, IAudioSessionControl
    {
        private readonly Channel<AudioMixerSnapshot> snapshots = Channel.CreateUnbounded<AudioMixerSnapshot>();
        private long revision = 1;
        public AudioSession[] Current { get; private set; } = initial;
        public List<(AudioSessionTarget[] Targets, int? Percent)> Operations { get; } = [];
        public List<bool> MuteWrites { get; } = [];
        public Task? BeforeNextResult { get; set; }
        public AudioSessionTarget? RejectedTarget { get; init; }
        private bool visible;

        public IAsyncEnumerable<AudioMixerSnapshot> WatchAsync(CancellationToken token)
        {
            Publish(revision, Current);
            return snapshots.Reader.ReadAllAsync(token);
        }
        public void SetEndpoints(IReadOnlyList<AudioSessionEndpoint> endpoints) { }
        public void SetMeteringEnabled(bool enabled) => visible = enabled;
        public void Refresh() => Publish(revision, Current);
        public void Publish(long version, params AudioSession[] values) =>
            snapshots.Writer.TryWrite(new(new(values) { Revision = version }, new Dictionary<AudioSessionKey, int>()));
        public void PublishMarker() =>
            snapshots.Writer.TryWrite(new(new(Current) { Revision = revision }, new Dictionary<AudioSessionKey, int>
            {
                [Current[0].Key] = visible ? 19 : 0
            }));
        public void External(params AudioSession[] values)
        {
            Current = values;
            Publish(++revision, Current);
        }

        public Task<AudioSessionOperation> SetVolumeAsync(IReadOnlyList<AudioSessionTarget> targets, int percent) =>
            Apply(targets, percent);
        public Task<AudioSessionOperation> ToggleMuteAsync(IReadOnlyList<AudioSessionTarget> targets) =>
            Apply(targets, null);

        private async Task<AudioSessionOperation> Apply(IReadOnlyList<AudioSessionTarget> targets, int? percent)
        {
            Operations.Add((targets.ToArray(), percent));
            var mute = Current.Any(session => session.ControlTarget is { } target && targets.Contains(target) && session.IsMuted != true);
            if (percent is null)
                MuteWrites.Add(mute);

            var results = new List<AudioSessionWriteResult>();
            Current = Current.Select(session =>
            {
                if (session.ControlTarget is not { } target || !targets.Contains(target))
                    return session;

                if (target == RejectedTarget)
                {
                    results.Add(new(target, AudioSessionWriteStatus.Failed, session.VolumePercent, session.IsMuted));
                    return session;
                }

                var modified = percent is int value ? session with { VolumePercent = value } : session with { IsMuted = mute };
                results.Add(new(target, AudioSessionWriteStatus.Applied, modified.VolumePercent, modified.IsMuted));
                return modified;
            }).ToArray();

            var result = new AudioSessionOperation(results, new(Current) { Revision = ++revision });
            if (BeforeNextResult is { } gate)
            {
                BeforeNextResult = null;
                await gate;
            }
            return result;
        }
    }
}
