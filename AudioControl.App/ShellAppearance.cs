using System.Windows.Input;
using AudioControl.Core;

namespace AudioControl.App;

internal sealed partial class ShellViewModel
{
    public PersonalizationViewModel Personalization { get; }
    public ICommand FullMode { get; }
    public ICommand CompactMode { get; }
    public ICommand UltraMode { get; }
    public ICommand ToggleSidebar { get; }
    public ICommand ResetAppearance { get; }
    public ICommand UseAutomatic { get; }
    public event Action<double, double>? ResizeRequested;
    public WindowPlacement? Placement => preferences.Placement;
    public bool Ultra => preferences.Format == WindowFormat.Ultra;
    public bool Compact => preferences.Format == WindowFormat.Compact;
    public double MinimumWidth => Ultra ? 350 : SidebarExpanded ? 580 : 460;
    public double MinimumHeight => Ultra ? 160 : 300;
    public bool NormalContent => !Ultra && !Compact;
    public bool SidebarExpanded => !preferences.SidebarCollapsed;
    public bool Searching => !Personalization.Browsing;
    public bool ShowDescription => !Compact && !Searching;
    public bool Developer => preferences.Developer;
    public bool Basic => !Professional;
    public bool ProfessionalOnly => Professional && !Developer;
    public string DeveloperLabel => Translate("DeveloperLabel");
    public string ModeLabel => Translate("ModeLabel");
    public string ModeName => Developer ? DeveloperLabel : Professional ? ProfessionalLabel : BasicLabel;
    public string FormatName => Ultra ? UltraLabel : Compact ? CompactLabel : FullLabel;
    public bool Professional
    {
        get => preferences.Professional || Developer;
        set { if (value != Professional || Developer) SelectMode(value, false); }
    }
    public ICommand UseBasic { get; }
    public ICommand UseProfessional { get; }
    public ICommand UseDeveloper { get; }

    private void SelectMode(bool professional, bool developer)
    {
        if (Save(preferences with { Professional = professional, Developer = developer }) &&
            !developer && currentScreen == Screen.Diagnostics)
            Navigate(Screen.Settings);
    }

    public bool AlwaysOnTop
    {
        get => preferences.AlwaysOnTop;
        set { if (value != AlwaysOnTop) Save(preferences with { AlwaysOnTop = value }); }
    }
    public bool VolumeLocked
    {
        get => preferences.VolumeLocked;
        set { if (value != VolumeLocked) Save(preferences with { VolumeLocked = value }); }
    }
    public int MaximumVolume
    {
        get => preferences.MaximumVolume;
        set { if (CanEditLimit && value is >= 0 and <= 100 && value != MaximumVolume) Save(preferences with { MaximumVolume = value }); }
    }

    public string Automatic => Translate("ShellAutomatic");
    public string FullLabel => Translate("ShellFullLabel");
    public string CompactLabel => Translate("ShellCompactLabel");
    public string UltraLabel => Translate("ShellUltraLabel");
    public string SidebarLabel => Translate("ShellSidebarLabel");
    public string ProfessionalLabel => Translate("ShellProfessionalLabel");
    public string BasicLabel => Translate("ShellBasicLabel");
    public string TopLabel => Translate("ShellTopLabel");
    public string ResetLabel => Translate("ShellResetLabel");
    public string ResetHint => Translate("ShellResetHint");
    public string LockLabel => Translate("ShellLockLabel");
    public string LimitLabel => Translate("ShellLimitLabel");
    public string PolicyHint => Translate("ShellPolicyHint");
    public string WheelHint => Translate("ShellWheelHint");
    public string FormatLabel => Translate("ShellFormatLabel");
    public string ClearLabel => Translate("ShellClearLabel");
    public string AudioLabel => Translate("ShellAudioLabel");

    private void UpdateMeters()
    {
        var main = windowVisible && !Compact;
        Mixer.SetVisible(gamingVisible || main && (Ultra || ShowHome || ShowMixer || ShowDiagnostics),
            groups: main && NormalContent && ShowMixer, devices: main && (Ultra || ShowHome));
    }

    public void SavePlacement(WindowPlacement placement)
    {
        if (store.CanAutoSave && placement != Placement)
            Save(preferences with { Placement = placement });
    }

    private void SetFormat(WindowFormat format)
    {
        if (!Save(preferences with { Format = format, SidebarCollapsed = format != WindowFormat.Full, Placement = null }))
            return;

        Personalization.Search = "";
        UpdateMeters();
        ResizeForFormat();
    }

    private void ResetVisualSettings()
    {
        if (!Save(preferences.ResetAppearance()))
            return;

        GamingPosition = (int)Corner;
        GamingOpacity = preferences.GamingOpacity;
        Personalization.Reset();
        Navigate(Screen.Home);
        ResizeForFormat();
    }

    private void ResizeForFormat()
    {
        var (width, height) = preferences.Format switch
        {
            WindowFormat.Ultra => (480, 200),
            WindowFormat.Compact => (480, 360),
            _ => (980, 720)
        };
        ResizeRequested?.Invoke(width, height);
    }
}
