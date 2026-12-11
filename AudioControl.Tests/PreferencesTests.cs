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
        var changed = new UserPreferences(AppLanguage.English, AppTheme.Dark);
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

        Assert.Equal(new UserPreferences(), Store.Load());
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
