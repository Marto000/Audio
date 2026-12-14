namespace AudioControl.Core;

public enum AppLanguage { Spanish, English }
public enum AppTheme { Light, Dark, Automatic }
public enum WindowFormat { Full, Compact, Ultra }

public sealed record UserPreferences(AppLanguage Language = AppLanguage.Spanish, AppTheme Theme = AppTheme.Light,
    AudioProfile[]? Profiles = null, ItemAppearance[]? Items = null,
    WindowPlacement? Placement = null, WindowFormat Format = WindowFormat.Full,
    bool Professional = false, bool SidebarCollapsed = false, bool AlwaysOnTop = false,
    bool VolumeLocked = false, int MaximumVolume = 100, bool Developer = false, bool EarGuard = false)
{
    public UserPreferences ResetAppearance() => this with
    {
        Theme = AppTheme.Automatic, Format = WindowFormat.Full, Placement = null,
        Professional = false, Developer = false, SidebarCollapsed = false, AlwaysOnTop = false, Items = null
    };
}

public interface IPreferencesStore
{
    bool CanAutoSave => true;
    UserPreferences Load();
    void Save(UserPreferences preferences);
}
