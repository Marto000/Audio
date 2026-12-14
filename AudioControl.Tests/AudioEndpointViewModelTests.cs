using System.Threading.Channels;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using AudioControl.App;
using AudioControl.Core;

namespace AudioControl.Tests;

public sealed partial class AudioEndpointViewModelTests
{
    [Fact]
    public Task PolicyCancelsDraftAndPreservesRealExternalReadback() => OnDispatcher(async dispatcher =>
    {
        var policy = new VolumePolicy(false, 40);
        var control = new FakeControl();
        var row = new AudioEndpointRowViewModel(Output, Details, control, key => key, Rethrow, dispatcher,
            volumePolicy: () => policy);
        try
        {
            Assert.Equal(60, row.SliderValue);
            row.SliderValue = 91;
            policy = new(false, 35);
            await row.FlushAsync();
            Assert.Equal(35, row.SliderValue);
            row.SliderValue = 20;
            policy = new(true, 35);
            row.RefreshVolumePolicy();
            Assert.False(row.CanVolume);
            Assert.True(row.CanMute);
            row.Update(Output with { VolumePercent = 88 }, Details);
            row.SliderValue = 10;
            await row.FlushAsync();
            Assert.Equal(88, row.SliderValue);
            Assert.Equal(35, Assert.Single(control.Writes));
        }
        finally { await row.DetachAsync(); }
    });

    private static readonly AudioDevice Output = new("render", "Speakers", AudioDirection.Output,
        AudioDeviceState.Active, AudioDeviceRoles.Multimedia, 60, false);
    private static readonly AudioDeviceRow Details = new("render", "Speakers", "Active", "Default", "60 %", "Off");

    [Fact]
    public Task RealWpfBindingsDoNotWriteOnInitialOrExternalSnapshot() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl();
        var monitor = new FakeMonitor();
        var view = new AudioDevicesViewModel(monitor, control, key => key, Rethrow, dispatcher);
        view.Start();

        var initial = WaitForFeaturedAsync(view);
        monitor.Publish(Output);
        var row = await initial;
        try
        {
            var viewResources = new DevicesView();
            var card = Assert.IsType<DataTemplate>(viewResources.FindResource("ActiveDeviceCard"));
            var primary = Assert.IsAssignableFrom<FrameworkElement>(card.LoadContent());
            var duplicate = Assert.IsAssignableFrom<FrameworkElement>(card.LoadContent());
            primary.DataContext = row;
            duplicate.DataContext = row;
            var slider = Assert.IsType<Slider>(FindControl<Slider>(primary));
            var mirrored = Assert.IsType<Slider>(FindControl<Slider>(duplicate));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.Equal(60, slider.Value);
            await row.FlushAsync();
            Assert.Empty(control.Writes);
            Assert.Equal(0, control.MuteWrites);

            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            row.PropertyChanged += (_, _) =>
            {
                if (row.SliderValue == 35)
                    changed.TrySetResult();
            };
            monitor.Publish(Output with { VolumePercent = 35, IsMuted = true });
            await changed.Task;
            Assert.Equal(35, slider.Value);
            Assert.Equal(35, mirrored.Value);
            await row.FlushAsync();
            Assert.Empty(control.Writes);
            Assert.Equal(0, control.MuteWrites);
            Assert.Equal(1, monitor.Observations);

            slider.SetCurrentValue(Slider.ValueProperty, 38d);
            slider.SetCurrentValue(Slider.ValueProperty, 39d);
            await row.FlushAsync();
            Assert.Equal(39, Assert.Single(control.Writes));
            Assert.Equal(39, mirrored.Value);
        }
        finally { await view.StopAsync(); }
    });

    [Fact]
    public Task RapidSelectionDuringWriteAppliesOnlyFirstAndLastValue() => OnDispatcher(async dispatcher =>
    {
        var started = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl
        {
            BeforeResult = async (value, token) =>
            {
                if (value == 20)
                {
                    started.TrySetResult();
                    await release.Task.WaitAsync(token);
                }
            }
        };
        var row = CreateRow(control, dispatcher);
        try
        {
            row.SliderValue = 20;
            await started.Task;
            row.SliderValue = 21;
            row.SliderValue = 22;
            row.SliderValue = 23;
            var flushing = row.FlushAsync();
            release.TrySetResult();
            await flushing;
            Assert.Equal(new[] { 20, 23 }, control.Writes);
            Assert.Equal(23, row.SliderValue);
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task DetachAbandonsADraftBeforeItCanWrite() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl();
        var row = CreateRow(control, dispatcher);
        row.SliderValue = 20;
        await row.DetachAsync();

        Assert.False(row.CanVolume);
        Assert.Empty(control.Writes);
    });

    [Fact]
    public Task NewObservationWinsOverAQueuedWriteResult() => OnDispatcher(async dispatcher =>
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl { BeforeResult = (_, token) => release.Task.WaitAsync(token) };
        var row = CreateRow(control, dispatcher);
        try
        {
            row.SliderValue = 20;
            var flushing = row.FlushAsync();
            row.Update(Output with { VolumePercent = 35 }, Details);
            release.TrySetResult();
            await flushing;

            Assert.Equal(35, row.SliderValue);
            Assert.Equal(20, Assert.Single(control.Writes));
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task UnsupportedVolumeDisablesOnlyThatOperation() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl { VolumeResult = AudioWriteStatus.Unsupported };
        var row = CreateRow(control, dispatcher);
        try
        {
            row.SliderValue = 30;
            await row.FlushAsync();
            Assert.False(row.CanVolume);
            Assert.True(row.CanMute);
            Assert.Equal("AudioWriteUnsupported", row.Error);

            row.SliderValue = 40;
            await row.FlushAsync();
            Assert.Equal(30, Assert.Single(control.Writes));
        }
        finally { await row.DetachAsync(); }
    });

    [Theory]
    [InlineData(AudioDirection.Output)]
    [InlineData(AudioDirection.Input)]
    public Task MuteReadbackSurvivesEarlierSnapshotAndButtonCanUnmute(AudioDirection direction) => OnDispatcher(async dispatcher =>
    {
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl { BeforeMuteResult = (_, token) => complete.Task.WaitAsync(token) };
        var device = Output with { Direction = direction };
        var row = new AudioEndpointRowViewModel(device, Details, control, key => key, Rethrow, dispatcher);
        try
        {
            var viewResources = new DevicesView();
            var card = Assert.IsType<DataTemplate>(viewResources.FindResource("ActiveDeviceCard"));
            var root = Assert.IsAssignableFrom<FrameworkElement>(card.LoadContent());
            root.DataContext = row;
            var button = Assert.IsType<Button>(FindControl<Button>(root));
            await dispatcher.InvokeAsync(() => { }, DispatcherPriority.ApplicationIdle);
            Assert.True(button.IsEnabled);
            button.Command.Execute(null);
            Assert.True(button.IsEnabled);
            button.Command.Execute(null); // The pending operation guards against reentry without moving focus.
            Assert.Single(control.MuteRequests);
            row.Update(device with { DefaultRoles = AudioDeviceRoles.None }, Details);
            complete.SetResult();
            await row.FlushAsync();
            Assert.True(button.IsEnabled);
            Assert.Equal("AudioUnmuteButton", button.Content);
            Assert.True(button.Command.CanExecute(null));
            button.Command.Execute(null);
            await row.FlushAsync();
            Assert.Equal(new[] { true, false }, control.MuteRequests);
            Assert.Equal(60, row.SliderValue);
            Assert.Equal("AudioMuteButton", button.Content);
        }
        finally { await row.DetachAsync(); }
    });

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public Task CanUnmuteWhenInitiallyMutedOrAfterAnExternalChange(bool initiallyMuted) => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl { EffectiveMute = true };
        var row = new AudioEndpointRowViewModel(Output with { IsMuted = initiallyMuted }, Details,
            control, key => key, Rethrow, dispatcher);
        try
        {
            if (!initiallyMuted)
                row.Update(Output with { IsMuted = true }, Details);

            Assert.Equal("AudioUnmuteButton", row.MuteLabel);
            Assert.Empty(control.MuteRequests);
            row.ToggleMute.Execute(null);
            await row.FlushAsync();
            Assert.Equal("AudioMuteButton", row.MuteLabel);
            Assert.False(Assert.Single(control.MuteRequests));
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task ExternalMuteChangeDuringWriteWinsOverOlderReadback() => OnDispatcher(async dispatcher =>
    {
        var complete = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl { BeforeMuteResult = (_, token) => complete.Task.WaitAsync(token) };
        var row = CreateRow(control, dispatcher);
        try
        {
            row.ToggleMute.Execute(null);
            row.ToggleMute.Execute(null);
            Assert.True(Assert.Single(control.MuteRequests));
            row.Update(Output with { IsMuted = true }, Details);
            row.Update(Output, Details);
            complete.SetResult();
            await row.FlushAsync();
            Assert.Equal("AudioMuteButton", row.MuteLabel);

            // The controller can still reconcile a click when the observed state has gone stale.
            row.ToggleMute.Execute(null);
            await row.FlushAsync();
            Assert.Equal(new[] { true, false }, control.MuteRequests);
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task FailedUnmuteShowsErrorAndAllowsRetry() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeControl { EffectiveMute = true, MuteResult = AudioWriteStatus.AccessDenied };
        var row = new AudioEndpointRowViewModel(Output with { IsMuted = true }, Details,
            control, key => key, Rethrow, dispatcher);
        try
        {
            row.ToggleMute.Execute(null);
            await row.FlushAsync();
            Assert.Equal("AudioWriteAccessDenied", row.Error);
            Assert.Equal("AudioUnmuteButton", row.MuteLabel);
            Assert.True(row.CanMute);

            control.MuteResult = AudioWriteStatus.Applied;
            row.ToggleMute.Execute(null);
            await row.FlushAsync();
            Assert.Equal(new[] { false, false }, control.MuteRequests);
            Assert.Equal("AudioMuteButton", row.MuteLabel);
        }
        finally { await row.DetachAsync(); }
    });

    [Fact]
    public Task DetachCancelsPendingUnmute() => OnDispatcher(async dispatcher =>
    {
        var pending = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var control = new FakeControl { EffectiveMute = true, BeforeMuteResult = (_, token) => pending.Task.WaitAsync(token) };
        var row = new AudioEndpointRowViewModel(Output with { IsMuted = true }, Details,
            control, key => key, Rethrow, dispatcher);
        row.ToggleMute.Execute(null);
        await row.DetachAsync();

        Assert.False(row.CanMute);
        Assert.True(control.EffectiveMute);
        row.ToggleMute.Execute(null);
        Assert.False(Assert.Single(control.MuteRequests));
    });

    [Fact]
    public Task DefaultSelectorsReflectMonitorChangesAndDoNotWriteOnStartup() => OnDispatcher(async dispatcher =>
    {
        var control = new FakeDefaults();
        var monitor = new FakeMonitor();
        var defaults = new DefaultAudioDevicesViewModel(control, monitor.Refresh, () => { }, DefaultTranslation, Rethrow);
        var view = new AudioDevicesViewModel(monitor, new FakeControl(), DefaultTranslation, Rethrow, dispatcher, defaults);
        view.Start();

        var initial = WaitForFeaturedAsync(view);
        var first = Output with { DefaultRoles = DefaultAudioDevicesViewModel.MainRoles };
        var other = Output with { Id = "other", Name = "Other", DefaultRoles = AudioDeviceRoles.None };
        var unplugged = other with { Id = "inactive", Name = "Inactive", State = AudioDeviceState.Disconnected };
        monitor.Publish(first, other, unplugged);
        await initial;
        try
        {
            var selector = defaults.MainSelectors[0];
            Assert.EndsWith("Speakers", selector.Header);
            Assert.Equal(2, selector.Choices.Count);
            Assert.Empty(control.Writes);

            var changed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            selector.PropertyChanged += (_, _) =>
            {
                if (selector.Header.EndsWith("Other", StringComparison.Ordinal))
                    changed.TrySetResult();
            };
            monitor.Publish(first with { DefaultRoles = AudioDeviceRoles.None },
                other with { DefaultRoles = DefaultAudioDevicesViewModel.MainRoles }, unplugged);
            await changed.Task;

            Assert.Empty(control.Writes);
            Assert.True(Assert.Single(selector.Choices, choice => choice.Name == "Other").IsCurrent);
            var prior = Assert.Single(view.Sections[0].Active, row => row.Details.Id == first.Id);
            Assert.True(prior.CanShowQuickOutput);
            prior.MakeMainOutput!.Execute(null);
            Assert.Equal((first.Id, AudioDirection.Output, DefaultAudioDevicesViewModel.MainRoles), Assert.Single(control.Writes));
            Assert.EndsWith("Other", selector.Header);
        }
        finally { await view.StopAsync(); }
    });

    [Fact]
    public Task UnavailablePolicyKeepsOfficialFallbackUsable() => OnDispatcher(async _ =>
    {
        var control = new FakeDefaults { Support = DefaultDeviceSupport.Unsupported };
        var launched = new TaskCompletionSource<System.Diagnostics.ProcessStartInfo>(TaskCreationOptions.RunContinuationsAsynchronously);
        var defaults = new DefaultAudioDevicesViewModel(control, () => { },
            () => WindowsSoundSettings.Open(info => launched.SetResult(info)), DefaultTranslation, Rethrow);

        defaults.Update(new([Output]));
        defaults.Probe();
        Assert.False(defaults.CanChange);
        Assert.Equal("DefaultUnsupported", defaults.Status);
        defaults.RequestChange(Output.Id, Output.Direction, AudioDeviceRoles.Console);
        Assert.Empty(control.Writes);

        defaults.OpenSettings.Execute(null);
        var settings = await launched.Task;
        Assert.Equal("ms-settings:sound", settings.FileName);
        Assert.True(settings.UseShellExecute);
        await defaults.StopAsync();
    });

    [Fact]
    public Task PartialResultShowsRoleFailureWithoutOptimisticSelection() => OnDispatcher(async _ =>
    {
        var control = new FakeDefaults
        {
            Result = new([
                new(AudioDeviceRoles.Console, DefaultRoleStatus.Applied, "other", Verified: true),
                new(AudioDeviceRoles.Multimedia, DefaultRoleStatus.AccessDenied, Output.Id, Verified: true)
            ], DefaultDeviceSupport.Available)
        };
        var defaults = new DefaultAudioDevicesViewModel(control, () => { }, () => { }, DefaultTranslation, Rethrow);
        var first = Output with { DefaultRoles = DefaultAudioDevicesViewModel.MainRoles };
        var other = Output with { Id = "other", Name = "Other", DefaultRoles = AudioDeviceRoles.None };
        defaults.Update(new([first, other]));
        defaults.Probe();

        Assert.Single(defaults.MainSelectors[0].Choices, choice => choice.Name == "Other").Choose.Execute(null);

        Assert.Contains("DefaultPartial", defaults.Result);
        Assert.Contains("DefaultRoleAccessDenied", defaults.Result);
        Assert.EndsWith("Speakers", defaults.MainSelectors[0].Header);
        defaults.Update(new([first with { DefaultRoles = AudioDeviceRoles.Multimedia },
            other with { DefaultRoles = AudioDeviceRoles.Console }]));
        Assert.EndsWith("Other / Speakers", defaults.MainSelectors[0].Header);
        await defaults.StopAsync();
    });

    private static string DefaultTranslation(string key) => key switch
    {
        "DefaultRoleResult" or "DefaultSplit" => "{0} / {1}",
        "DefaultResultEffective" => "{0} · {1}",
        _ => key
    };

    [Fact]
    public Task MixerSearchAndFiltersKeepOnlyMatchingSessions() => OnDispatcher(async dispatcher =>
    {
        var monitor = new FakeSessionMonitor();
        var mixer = new MixerViewModel(monitor, MixerTranslation, Rethrow, dispatcher);
        var ready = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        mixer.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(MixerViewModel.Groups) && mixer.Groups.Count == 2)
                ready.TrySetResult();
        };
        var first = AudioSessionGroupingTests.Session("one");
        var second = AudioSessionGroupingTests.Session("two", "b", state: AudioStreamState.Inactive);
        var other = AudioSessionGroupingTests.Session("three", "b", key: "another", name: "Other", volume: null, muted: null);
        mixer.SetEndpoints(new([
            Output with { Id = "a", Name = "Speakers" },
            Output with { Id = "b", Name = "Headphones" },
            Output with { Id = "unplugged", State = AudioDeviceState.Disconnected },
            Output with { Id = "mic", Direction = AudioDirection.Input }
        ]));
        mixer.Start();
        try
        {
            monitor.Publish(new(new([first, second, other]), new Dictionary<AudioSessionKey, int>()));
            await ready.Task;
            Assert.Equal(3, mixer.EndpointOptions.Count);
            Assert.All(mixer.EndpointOptions, option => Assert.Equal(option.Name, option.ToString()));
            Assert.All(mixer.StateOptions, option => Assert.Equal(option.Name, option.ToString()));
            var editor = mixer.Personalization.Application(new("app:sample", null, false))!;
            editor.Alias = "Cinema";
            mixer.Personalization.Search = "cinema";
            Assert.Equal("Player", Assert.Single(mixer.Groups).OriginalName);
            mixer.Personalization.Search = "";
            mixer.Search = "player";
            Assert.Equal(2, Assert.Single(mixer.Groups).Sessions.Count);
            mixer.StateFilter = AudioSessionFilter.Inactive;
            var group = Assert.Single(mixer.Groups);
            Assert.Equal("b", Assert.Single(group.Sessions).Key.EndpointId);
            mixer.EndpointFilter = "a";
            Assert.Empty(mixer.Groups);
            Assert.Equal("MixerEmpty", mixer.Empty);
            mixer.Refresh.Execute(null);
            Assert.Equal(1, monitor.Refreshes);
        }
        finally { await mixer.StopAsync(); }
    });

    [Fact]
    public Task MixerMetersFollowNavigationAndWindowVisibilityWithoutAudioWrites() => OnDispatcher(async dispatcher =>
    {
        var monitor = new FakeSessionMonitor();
        var endpointControl = new FakeControl();
        var defaults = new FakeDefaults();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), endpointControl,
            defaults, monitor, Rethrow, dispatcher);
        shell.Mixer.Start();
        try
        {
            shell.SetWindowVisible(true);
            Assert.True(Assert.Single(monitor.MeterChanges)); // The output card now displays activity on Home.
            shell.OpenMixer.Execute(null);
            shell.SetWindowVisible(false);
            shell.SetWindowVisible(true);
            shell.OpenSettings.Execute(null);
            Assert.Equal(new[] { true, false, true, false }, monitor.MeterChanges);
            Assert.Empty(endpointControl.Writes);
            Assert.Equal(0, endpointControl.MuteWrites);
            Assert.Empty(defaults.Writes);
            Assert.Equal(1, monitor.Observations);
        }
        finally { await shell.Mixer.StopAsync(); }
    });

    [Fact]
    public Task DesktopOptionsWriteStartupOnlyWhenAskedAndKeepStateAfterFailure() => OnDispatcher(async dispatcher =>
    {
        var startup = new FakeStartup();
        var reports = new List<string>();
        var shell = new ShellViewModel(new FakePreferences(), _ => { }, new FakeMonitor(), new FakeControl(),
            new FakeDefaults(), new FakeSessionMonitor(), (operation, _) => reports.Add(operation), dispatcher);
        var hidden = false;
        shell.AttachDesktop(startup, () => hidden = true);
        Assert.Empty(startup.Writes);
        shell.OpenProfiles.Execute(null);
        Assert.True(shell.ShowProfiles);
        shell.HideToTray.Execute(null);
        Assert.True(hidden);

        shell.ToggleStartup.Execute(null);
        startup.Fail = true;
        shell.ToggleStartup.Execute(null);
        Assert.True(startup.Enabled);
        Assert.Equal(["startup.write"], reports);
        startup.Fail = false;
        shell.ToggleStartup.Execute(null);
        Assert.False(startup.Enabled);
        Assert.Equal([true, false], startup.Writes);
        await shell.Profiles.CloseAsync();
    });

    private sealed class FakeStartup : IStartupRegistration
    {
        public bool Enabled { get; private set; }
        public bool Fail { get; set; }
        public List<bool> Writes { get; } = [];
        public bool IsEnabled() => Enabled;

        public void SetEnabled(bool enabled)
        {
            if (Fail)
                throw new UnauthorizedAccessException();
            Writes.Add(enabled);
            Enabled = enabled;
        }
    }

    private static string MixerTranslation(string key) => key switch
    {
        "AudioVolume" or "AudioMute" or "MixerPid" or "MixerPeak" => "{0}",
        "MixerIdentifiers" => "{0} / {1}",
        _ => key
    };

    private static void Rethrow(string _, Exception error) => throw new InvalidOperationException("Unexpected test failure", error);

    private static AudioEndpointRowViewModel CreateRow(FakeControl control, Dispatcher dispatcher) =>
        new(Output, Details, control, key => key, Rethrow, dispatcher);

    private static async Task<AudioEndpointRowViewModel> WaitForFeaturedAsync(AudioDevicesViewModel view)
    {
        var ready = new TaskCompletionSource<AudioEndpointRowViewModel>(TaskCreationOptions.RunContinuationsAsynchronously);
        void OnChange(object? sender, System.ComponentModel.PropertyChangedEventArgs args)
        {
            if (view.Featured is { } row)
                ready.TrySetResult(row);
        }
        view.PropertyChanged += OnChange;
        try { return await ready.Task; }
        finally { view.PropertyChanged -= OnChange; }
    }

    private static T? FindControl<T>(DependencyObject root) where T : Control
    {
        if (root is T control)
            return control;

        for (var index = 0; index < VisualTreeHelper.GetChildrenCount(root); index++)
        {
            if (FindControl<T>(VisualTreeHelper.GetChild(root, index)) is { } child)
                return child;
        }

        return null;
    }

    // WPF resource loading uses process-wide caches. Match the application's single UI thread.
    private static readonly SemaphoreSlim UiThread = new(1, 1);

    internal static async Task OnDispatcher(Func<Dispatcher, Task> test)
    {
        await UiThread.WaitAsync();
        try { await RunOnUiThread(test); }
        finally { UiThread.Release(); }
    }

    private static async Task RunOnUiThread(Func<Dispatcher, Task> test)
    {
        var done = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            var dispatcher = Dispatcher.CurrentDispatcher;
            dispatcher.InvokeAsync(async () =>
            {
                try { await test(dispatcher); done.TrySetResult(); }
                catch (Exception error) { done.TrySetException(error); }
                finally { dispatcher.InvokeShutdown(); }
            });
            Dispatcher.Run();
        }) { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        await done.Task.WaitAsync(TimeSpan.FromSeconds(10));
    }

    private sealed class FakeControl : IAudioEndpointControl
    {
        public List<int> Writes { get; } = [];
        public List<bool> MuteRequests { get; } = [];
        public int MuteWrites => MuteRequests.Count;
        public Func<bool, CancellationToken, Task>? BeforeMuteResult { get; init; }
        public Func<int, CancellationToken, Task>? BeforeResult { get; init; }
        public AudioWriteStatus VolumeResult { get; init; } = AudioWriteStatus.Applied;

        public async Task<AudioWriteResult<int>> SetVolumeAsync(string id, int percent, CancellationToken token)
        {
            Writes.Add(percent);
            if (BeforeResult is not null)
                await BeforeResult(percent, token);
            return new(VolumeResult, VolumeResult == AudioWriteStatus.Applied ? percent : null);
        }

        public bool EffectiveMute { get; set; }
        public AudioWriteStatus MuteResult { get; set; } = AudioWriteStatus.Applied;

        public async Task<AudioWriteResult<bool>> ToggleMuteAsync(string id, CancellationToken token)
        {
            var muted = !EffectiveMute;
            MuteRequests.Add(muted);
            if (BeforeMuteResult is not null)
                await BeforeMuteResult(muted, token);
            if (MuteResult != AudioWriteStatus.Applied)
                return new(MuteResult);

            EffectiveMute = muted;
            return new(AudioWriteStatus.Applied, muted);
        }
    }

    private sealed class FakeDefaults : IDefaultAudioDeviceControl
    {
        public DefaultDeviceSupport Support { get; init; } = DefaultDeviceSupport.Available;
        public DefaultDeviceChangeResult? Result { get; init; }
        public List<(string, AudioDirection, AudioDeviceRoles)> Writes { get; } = [];

        public Task<DefaultDeviceSupport> ProbeAsync(CancellationToken token) => Task.FromResult(Support);

        public Task<DefaultDeviceChangeResult> SetDefaultAsync(string id, AudioDirection direction, AudioDeviceRoles roles,
            CancellationToken token)
        {
            Writes.Add((id, direction, roles));
            return Task.FromResult(Result ?? new DefaultDeviceChangeResult([], Support));
        }
    }

    private sealed class FakePreferences : IPreferencesStore
    {
        public UserPreferences Current { get; set; } = new();
        public UserPreferences Load() => Current;
        public void Save(UserPreferences preferences) => Current = preferences;
    }

    private sealed class FakeSessionMonitor : IAudioSessionMonitor
    {
        private readonly Channel<AudioMixerSnapshot> updates = Channel.CreateUnbounded<AudioMixerSnapshot>();
        public int Refreshes { get; private set; }
        public int Observations { get; private set; }
        public List<bool> MeterChanges { get; } = [];

        public void Publish(AudioMixerSnapshot value) => updates.Writer.TryWrite(value);
        public void Refresh() => Refreshes++;
        public void SetEndpoints(IReadOnlyList<AudioSessionEndpoint> endpoints) { }
        public void SetMeteringEnabled(bool enabled) => MeterChanges.Add(enabled);
        public IAsyncEnumerable<AudioMixerSnapshot> WatchAsync(CancellationToken token)
        {
            Observations++;
            return updates.Reader.ReadAllAsync(token);
        }
    }

    private sealed class FakeMonitor : IAudioDeviceMonitor
    {
        private readonly Channel<AudioDeviceSnapshot> updates = Channel.CreateUnbounded<AudioDeviceSnapshot>();
        public int Observations { get; private set; }
        public void Publish(params AudioDevice[] devices) => updates.Writer.TryWrite(new(devices));
        public void Refresh() { }
        public IAsyncEnumerable<AudioDeviceSnapshot> WatchAsync(CancellationToken token)
        {
            Observations++;
            return updates.Reader.ReadAllAsync(token);
        }
    }
}
