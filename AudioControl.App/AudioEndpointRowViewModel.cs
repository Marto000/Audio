using System.ComponentModel;
using System.Windows.Input;
using System.Windows.Threading;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed class AudioEndpointRowViewModel : INotifyPropertyChanged
{
    internal static readonly TimeSpan VolumeDelay = TimeSpan.FromMilliseconds(18);
    private readonly IAudioEndpointControl control;
    private readonly Func<string, string> translate;
    private readonly Action<string, Exception> report;
    private readonly CancellationTokenSource lifetime = new();
    private readonly DispatcherTimer timer;
    private readonly Func<VolumePolicy> volumePolicy;
    private AudioDevice device;
    private int? draft;
    private int revision;
    private long observed;
    private long muteObservation;
    private bool ready;
    private bool detached;
    private bool volumeUnsupported;
    private bool muteUnsupported;
    private bool muting;
    private AudioWriteStatus? error;
    private Task volumeTask = Task.CompletedTask;
    private Task muteTask = Task.CompletedTask;

    public AudioEndpointRowViewModel(AudioDevice device, AudioDeviceRow details, IAudioEndpointControl control,
        Func<string, string> translate, Action<string, Exception> report, Dispatcher dispatcher,
        DefaultAudioDevicesViewModel? defaults = null, Func<VolumePolicy>? volumePolicy = null)
    {
        this.device = device;
        Meter = new(translate);
        Details = details;
        this.control = control;
        this.volumePolicy = volumePolicy ?? VolumePolicy.Unrestricted;
        this.translate = translate;
        this.report = report;
        timer = new DispatcherTimer(DispatcherPriority.Input, dispatcher) { Interval = VolumeDelay };
        timer.Tick += (_, _) => CommitDraft();
        if (defaults is not null && device.Direction == AudioDirection.Output)
            MakeMainOutput = new UiCommand(() => defaults.RequestChange(device.Id, AudioDirection.Output,
                DefaultAudioDevicesViewModel.MainRoles));

        ToggleMute = new UiCommand(() =>
        {
            if (CanMute && !muting)
                muteTask = ChangeMuteAsync();
        });
    }

    public event PropertyChangedEventHandler? PropertyChanged;
    public AudioDeviceRow Details { get; private set; }
    public ItemEditor? Editor => Details.Editor;
    public string Name => Editor is { Alias.Length: > 0 } editor ? editor.Alias : Details.Name;
    public string OriginalName => Name == Details.Name ? "" : Details.Name;
    public MixerMeterRow Meter { get; }
    public void RefreshPresentation() => Changed();
    public ICommand ToggleMute { get; }
    public ICommand? MakeMainOutput { get; }
    public bool CanShowQuickOutput => MakeMainOutput is not null && !device.DefaultRoles.HasFlag(DefaultAudioDevicesViewModel.MainRoles);
    public bool CanVolume => !detached && !volumePolicy().Locked && device.State == AudioDeviceState.Active && !volumeUnsupported && device.VolumePercent.HasValue;
    public bool CanMute => !detached && device.State == AudioDeviceState.Active && !muteUnsupported && device.IsMuted.HasValue;
    internal bool Matches(AudioDevice snapshot) => device == snapshot;
    public bool HasPendingEdit => draft.HasValue || muting;
    public string VolumeLabel => string.Format(translate("AudioVolume"), draft is int pending ? $"{pending} %" :
        FormatPercent(device.VolumePercent));
    public string MuteLabel => device.IsMuted == true ? translate("AudioUnmuteButton") : translate("AudioMuteButton");
    public string MuteState => string.Format(translate("AudioMute"), device.IsMuted switch
    {
        true => translate("AudioMuted"),
        false => translate("AudioUnmuted"),
        null => translate("AudioNotAvailable")
    });
    public string VolumeAccessName => string.Format(translate("AudioControlName"), translate("AudioVolumeControl"), Name);
    public string MuteAccessName => string.Format(translate("AudioControlName"), MuteLabel, Name);
    public string Error => error is { } status ? translate($"AudioWrite{status}") : "";

    public int SliderValue
    {
        get => draft ?? device.VolumePercent ?? 0;
        set
        {
            if (!CanVolume || value is < 0 or > 100 || value == SliderValue)
                return;

            var limited = volumePolicy().Limit(value);
            if (limited == SliderValue)
            {
                Changed(nameof(SliderValue));
                return;
            }
            draft = limited;
            revision++;
            error = null;
            // Fixed window: further input replaces the pending value without postponing delivery.
            if (!ready && !timer.IsEnabled)
                timer.Start();
            Changed(nameof(SliderValue));
            Changed(nameof(VolumeLabel));
            Changed(nameof(Error));
        }
    }

    public void Update(AudioDevice update, AudioDeviceRow details)
    {
        if (device.VolumePercent != update.VolumePercent)
            observed++;
        if (device.IsMuted != update.IsMuted)
            muteObservation++;
        if (device == update && Details == details)
            return;

        device = update;
        Details = details;
        if (!CanVolume && draft.HasValue)
        {
            draft = null;
            ready = false;
            revision++;
            timer.Stop();
            error = AudioWriteStatus.Unsupported;
        }

        Changed();
    }

    public void RefreshVolumePolicy()
    {
        if (volumePolicy().Locked && (timer.IsEnabled || ready))
        {
            timer.Stop();
            draft = null;
            ready = false;
            revision++;
        }
        Changed();
    }

    public async Task FlushAsync()
    {
        if (timer.IsEnabled || ready)
            CommitDraft();
        await Task.WhenAll(volumeTask, muteTask);
    }

    public async Task DetachAsync()
    {
        detached = true;
        timer.Stop();
        lifetime.Cancel();
        try { await Task.WhenAll(volumeTask, muteTask); }
        finally { lifetime.Dispose(); }
    }

    private void CommitDraft()
    {
        timer.Stop();
        if (!CanVolume || !draft.HasValue)
            return;

        ready = true;
        if (volumeTask.IsCompleted)
            volumeTask = ApplyVolumeAsync();
    }

    private async Task ApplyVolumeAsync()
    {
        while (ready && CanVolume && draft is int requested)
        {
            ready = false;
            var submittedRevision = revision;
            var submittedObservation = observed;
            try
            {
                var result = await control.SetVolumeAsync(device.Id, volumePolicy().Limit(requested), lifetime.Token);
                if (detached || submittedRevision != revision)
                    continue;

                draft = null;
                error = GetError(result.Status);
                volumeUnsupported = result.Status == AudioWriteStatus.Unsupported;
                // A snapshot delivered during the write may already contain a newer Windows value.
                if (observed == submittedObservation && result.Value is int readback)
                    device = device with { VolumePercent = readback };

                Changed();
            }
            catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
            catch (Exception failure)
            {
                report("ui.audio.volume", failure);
                if (!detached && submittedRevision == revision)
                {
                    draft = null;
                    error = AudioWriteStatus.Failed;
                    Changed();
                }
            }
        }
    }

    private async Task ChangeMuteAsync()
    {
        var submittedObservation = muteObservation;
        muting = true;
        error = null;
        Changed();
        try
        {
            var result = await control.ToggleMuteAsync(device.Id, lifetime.Token);
            if (detached)
                return;

            error = GetError(result.Status);
            muteUnsupported = result.Status == AudioWriteStatus.Unsupported;
            if (muteObservation == submittedObservation && result.Value is bool readback)
                device = device with { IsMuted = readback };
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested) { }
        catch (Exception failure)
        {
            report("ui.audio.mute", failure);
            error = AudioWriteStatus.Failed;
        }
        finally
        {
            muting = false;
            if (!detached)
                Changed();
        }
    }

    private static AudioWriteStatus? GetError(AudioWriteStatus status) =>
        status is AudioWriteStatus.Applied or AudioWriteStatus.Unchanged ? null : status;

    private string FormatPercent(int? percent) => percent is int value ? $"{value} %" : translate("AudioNotAvailable");
    private void Changed(string? property = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(property));
}
