namespace AudioControl.Core;

public enum AppLanguage { Spanish, English }
public enum AppTheme { Light, Dark }

public sealed record UserPreferences(AppLanguage Language = AppLanguage.Spanish, AppTheme Theme = AppTheme.Light);

public interface IPreferencesStore
{
    UserPreferences Load();
    void Save(UserPreferences preferences);
}
