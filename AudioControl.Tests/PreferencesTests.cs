using System.IO;
using AudioControl.Core;
using AudioControl.Infrastructure;

namespace AudioControl.Tests;

public sealed class PreferencesTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "AudioControl.Tests", Guid.NewGuid().ToString("N"));
    private JsonPreferencesStore Store => new(directory, new LocalErrorLog(Path.Combine(directory, "logs")));

    [Fact]
    public void MissingFileReturnsDefaultsWithoutCreatingData()
    {
        Assert.Equal(new UserPreferences(), Store.Load());
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void SaveReplacesExistingPreferences()
    {
        Store.Save(new());
        var changed = new UserPreferences(AppLanguage.English, AppTheme.Dark, EarGuard: true,
            GamingShortcut: "Ctrl+Shift+F8", Corner: GamingCorner.BottomLeft, GamingOpacity: 74,
            GamingStandalone: true, AudioHotkeys: new(OutputUp: "Ctrl+F3", InputMute: "Alt+M"));
        Store.Save(changed);

        Assert.Equal(changed, Store.Load());
        Assert.Single(Directory.GetFiles(directory));
    }

    [Theory]
    [InlineData("{")]
    [InlineData("null")]
    [InlineData("""{"Theme":"Unknown"}""")]
    public void InvalidPreferencesReturnDefaultsAndLogAnError(string json)
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "preferences.json");
        File.WriteAllText(path, json);

        var store = Store;
        Assert.Equal(new UserPreferences(), store.Load());
        Assert.False(store.CanAutoSave);
        Assert.Contains("preferences.load JsonException", File.ReadAllText(Path.Combine(directory, "logs", "errors.log")));
        Assert.Equal(json, File.ReadAllText(path));
    }

    [Fact]
    public void ReadsPreferencesWithMissingFields()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "preferences.json"), """{"Language":"English"}""");

        Assert.Equal(new UserPreferences(AppLanguage.English, AppTheme.Light), Store.Load());
    }

    [Fact]
    public void RoundTripsProfilesInLocalPreferences()
    {
        var id = Guid.NewGuid();
        var entry = new ProfileEndpoint("device", AudioDirection.Output, 43, false, AudioDeviceRoles.Multimedia);
        Store.Save(new(Profiles: [new(id, "Work", [entry], "Ctrl+Alt+1")]));

        var loaded = Assert.Single(Store.Load().Profiles!);
        Assert.Equal(id, loaded.Id);
        Assert.Equal("Ctrl+Alt+1", loaded.Shortcut);
        Assert.Equal(entry, Assert.Single(loaded.Endpoints));
    }

    [Fact]
    public void MicrophonePresetRoundTripsWithoutRuntimeOrCaptureState()
    {
        var settings = new MicrophoneProcessingSettings
        {
            ManualGainEnabled = true, ManualGainDb = -4, HighPassEnabled = true, HighPassHz = 110,
            GateDepthDb = 24, GateHoldMs = 180, LimiterEnabled = true,
            VoiceIsolationEnabled = true, VoiceIsolationIntensity = 0.45
        };
        var profile = new AudioProfile(Guid.NewGuid(), "Desk",
            [new("device", AudioDirection.Output, 33, true, AudioDeviceRoles.None)]) { Microphone = settings };
        Store.Save(new(Profiles: [profile]));
        var json = File.ReadAllText(Path.Combine(directory, "preferences.json"));
        Assert.DoesNotContain("HasEffects", json);
        Assert.DoesNotContain("Start", json);
        Assert.DoesNotContain("Samples", json);
        Assert.DoesNotContain("Peak", json);
        Assert.Equal(settings, Assert.Single(Store.Load().ResetAppearance().Profiles!).Microphone);
    }

    [Fact]
    public void LegacyPreferencesMigrateLocallyAndAppearanceResetPreservesAudio()
    {
        Directory.CreateDirectory(directory);
        File.WriteAllText(Path.Combine(directory, "preferences.json"),
            """{"Language":"English","Theme":"Dark","Profiles":[]}""");
        var old = Store.Load();
        Assert.Equal(100, old.MaximumVolume);
        Assert.False(old.VolumeLocked);
        Assert.Equal(AppTheme.Dark, old.Theme);
        var item = new ItemAppearance("device:usb", "Desk", ItemIcon.Headphones, true, true, 5);
        var placement = new WindowPlacement(-1000, 20, 800, 600, 144);
        Store.Save(old with
        {
            Items = [item], Placement = placement, Format = WindowFormat.Ultra, AlwaysOnTop = true,
            VolumeLocked = true, MaximumVolume = 42, Professional = true
        });
        var current = Store.Load();
        Assert.Equal(item, Assert.Single(current.Items!));
        Assert.Equal(placement, current.Placement);
        Assert.Equal(WindowFormat.Ultra, current.Format);
        Assert.True(current.AlwaysOnTop && current.Professional);
        var reset = current.ResetAppearance();
        Assert.Equal(AppLanguage.English, reset.Language);
        Assert.Same(current.Profiles, reset.Profiles);
        Assert.True(reset.VolumeLocked);
        Assert.Equal(42, reset.MaximumVolume);
        Assert.Null(reset.Items);
        Assert.Null(reset.Placement);
        Assert.Equal(WindowFormat.Full, reset.Format);
    }

    [Fact]
    public void DeveloperViewIsLocalAndResetReturnsToBasic()
    {
        Store.Save(new(Developer: true, VolumeLocked: true, MaximumVolume: 28));
        var settings = Store.Load();
        Assert.True(settings.Developer);
        var reset = settings.ResetAppearance();
        Assert.False(reset.Developer || reset.Professional);
        Assert.True(reset.VolumeLocked);
        Assert.Equal(28, reset.MaximumVolume);
    }

    [Fact]
    public void FailedSaveCleansTemporaryFileAndLogsFailure()
    {
        Directory.CreateDirectory(Path.Combine(directory, "preferences.json"));
        var error = Record.Exception(() => Store.Save(new()));

        Assert.True(error is IOException or UnauthorizedAccessException);
        Assert.Empty(Directory.GetFiles(directory));
        Assert.Contains("preferences.save", File.ReadAllText(Path.Combine(directory, "logs", "errors.log")));
    }

    [Fact]
    public void LogRotatesAndOmitsExceptionMessages()
    {
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "errors.log");
        File.WriteAllText(path, new string('a', 256 * 1024));
        new LocalErrorLog(directory).Write("test", new IOException("private detail"));

        Assert.Equal(256 * 1024, new FileInfo(Path.Combine(directory, "errors.previous.log")).Length);
        var entry = File.ReadAllText(path);
        Assert.Contains("test IOException", entry);
        Assert.DoesNotContain("private detail", entry);
    }

    public void Dispose()
    {
        if (Directory.Exists(directory))
            Directory.Delete(directory, recursive: true);
    }
}
