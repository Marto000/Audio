namespace AudioControl.Core;

public enum AppLanguage { Spanish, English }
public enum AppTheme { Light, Dark, Automatic }
public enum GamingCorner { TopRight, TopLeft, BottomRight, BottomLeft }
public enum WindowFormat { Full, Compact, Ultra }

public sealed record GamingHotkeys(string OutputUp = "", string OutputDown = "", string OutputMute = "",
    string InputUp = "", string InputDown = "", string InputMute = "");

public sealed record UserPreferences(AppLanguage Language = AppLanguage.Spanish, AppTheme Theme = AppTheme.Light,
    AudioProfile[]? Profiles = null, ItemAppearance[]? Items = null,
    WindowPlacement? Placement = null, WindowFormat Format = WindowFormat.Full,
    bool Professional = false, bool SidebarCollapsed = false, bool AlwaysOnTop = false,
    bool VolumeLocked = false, int MaximumVolume = 100, bool Developer = false, bool EarGuard = false,
    string GamingShortcut = "Ctrl+Alt+A", GamingCorner Corner = GamingCorner.TopRight, int GamingOpacity = 94,
    bool GamingStandalone = false, GamingHotkeys? AudioHotkeys = null, bool VirtualMicrophoneDetails = false)
{
    public UserPreferences ResetAppearance() => this with
    {
        Corner = GamingCorner.TopRight, GamingOpacity = 94,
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
