using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

internal abstract class MixerControlRow : MixerMeterRow
{
    private readonly MixerViewModel owner;
    protected MixerViewModel Owner => owner;
    private readonly UiCommand toggleMute;
    private readonly UiCommand resetVolume;
    private string name = "";
    private int? draft;
    private int? pendingVolume;
    private long volumeRequest;
    private int pending;
    private long lastResult;
    private AudioSessionWriteStatus? status;
    private (int Succeeded, int Count) summary;
    private (int? Value, bool IsMixed) volume;
    private (bool? Value, bool IsMixed) mute;

    protected MixerControlRow(MixerViewModel owner, Func<string, string> translate) : base(translate)
    {
        this.owner = owner;
        toggleMute = new UiCommand(() => owner.RequestMute(this), () => CanWrite);
        resetVolume = new UiCommand(() => owner.RequestVolume(this, 100, immediate: true), () => CanVolume);
    }

    public IReadOnlyList<AudioSessionTarget> Targets { get; private set; } = [];
    internal IReadOnlyList<AudioSessionTarget>? DragTargets { get; set; }
    public bool CanWrite => owner.CanWrite && Targets.Count > 0;
    public bool CanVolume => CanWrite && !owner.Policy.Locked;
    public ICommand ToggleMute => toggleMute;
    public ICommand ResetVolume => resetVolume;
    public string ResetLabel => string.Format(Translate("MixerReset100"), owner.Policy.Limit(100));
    public string MuteLabel => Translate(mute switch
    {
        (true, _) => "AudioUnmuteButton",
        (null, false) => "MixerToggleMute",
        _ => "AudioMuteButton"
    });
    public string MuteAccessName => AccessName(MuteLabel);
    public string ResetAccessName => AccessName(ResetLabel);
    public string VolumeAccessName => AccessName(volume.IsMixed ? Volume : Translate("AudioVolumeControl"));
    public string Volume => string.Format(Translate("AudioVolume"), (draft ?? pendingVolume ?? volume.Value) is int value ?
        $"{value} %" : volume.IsMixed ? Translate("MixerMixed") : Translate("AudioNotAvailable"));
    public string Mute => string.Format(Translate("AudioMute"), mute.IsMixed ? Translate("MixerMixed") :
        mute.Value is bool value ? Translate(value ? "AudioMuted" : "AudioUnmuted") : Translate("AudioNotAvailable"));
    public bool HasSliderValue => (draft ?? pendingVolume ?? volume.Value).HasValue;
    public string Pending => draft.HasValue || pending > 0 ? Translate("MixerWritePending") : "";
    public string Error => status is { } failure ? Translate($"MixerWrite{failure}") :
        MixerViewModel.WriteSummary(Translate, summary.Succeeded, summary.Count);

    public int SliderValue
    {
        get => draft ?? pendingVolume ?? volume.Value ?? 50;
        set
        {
            if (!CanVolume || (HasSliderValue && value == SliderValue))
                return;
            if (HasSliderValue && owner.Policy.Limit(value) == SliderValue)
                Changed(nameof(SliderValue));
            else
                owner.RequestVolume(this, value);
        }
    }

    protected void UpdateControl(IReadOnlyList<AudioSessionTarget> targets, (int? Value, bool IsMixed) newVolume,
        (bool? Value, bool IsMixed) newMute, string controlName)
    {
        var wasAvailable = CanWrite;
        Targets = targets;
        volume = newVolume;
        mute = newMute;
        name = controlName;
        Changed(null);
        if (CanWrite != wasAvailable)
        {
            toggleMute.UpdateAvailability();
            resetVolume.UpdateAvailability();
        }
    }

    public void RefreshVolumePolicy()
    {
        Changed(nameof(CanVolume));
        Changed(nameof(ResetLabel));
        Changed(nameof(ResetAccessName));
        resetVolume.UpdateAvailability();
    }

    public void SetDraft(int? value)
    {
        draft = value;
        Changed(nameof(SliderValue));
        Changed(nameof(HasSliderValue));
        Changed(nameof(Volume));
        Changed(nameof(Pending));
    }

    public void BeginWrite(long number, int? percent)
    {
        pending++;
        if (percent.HasValue)
        {
            volumeRequest = number;
            pendingVolume = percent;
        }
        Changed(nameof(Pending));
    }

    public void EndWrite(long number)
    {
        pending--;
        if (number == volumeRequest)
        {
            pendingVolume = null;
            Changed(nameof(Volume));
            Changed(nameof(SliderValue));
            Changed(nameof(HasSliderValue));
        }
        Changed(nameof(Pending));
    }

    protected void ClearResult() => status = null;

    public void ShowSummary(long number, int succeeded, int count)
    {
        if (number < lastResult)
            return;

        lastResult = number;
        summary = (succeeded, count);
        Changed(nameof(Error));
    }

    public void ShowResult(long number, AudioSessionWriteStatus value)
    {
        if (number < lastResult)
            return;

        lastResult = number;
        status = value is AudioSessionWriteStatus.Applied or AudioSessionWriteStatus.Unchanged ? null : value;
        Changed(nameof(Error));
    }

    private string AccessName(string label) => string.Format(Translate("AudioControlName"), label, name);
}
