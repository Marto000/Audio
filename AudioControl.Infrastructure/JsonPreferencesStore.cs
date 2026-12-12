using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using AudioControl.Core;

namespace AudioControl.Infrastructure;

public sealed class JsonPreferencesStore(string directory, LocalErrorLog log) : IPreferencesStore
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter(allowIntegerValues: false) }
    };

    private string PreferencesPath => Path.Combine(directory, "preferences.json");

    // Closing a window must never replace a file we could not read.
    public bool CanAutoSave { get; private set; } = true;

    public UserPreferences Load()
    {
        CanAutoSave = true;
        try
        {
            using var stream = File.OpenRead(PreferencesPath);
            return JsonSerializer.Deserialize<UserPreferences>(stream, Options)
                ?? throw new JsonException("Expected a preferences object.");
        }
        catch (Exception error) when (error is FileNotFoundException or DirectoryNotFoundException)
        {
            return new();
        }
        catch (Exception error) when (error is JsonException or IOException or UnauthorizedAccessException)
        {
            CanAutoSave = false;
            log.Write("preferences.load", error);
            return new();
        }
    }

    public void Save(UserPreferences preferences)
    {
        var temporaryPath = Path.Combine(directory, $"{Guid.NewGuid():N}.tmp");
        try
        {
            Directory.CreateDirectory(directory);
            using (var stream = new FileStream(temporaryPath, FileMode.CreateNew, FileAccess.Write))
            {
                JsonSerializer.Serialize(stream, preferences, Options);
                stream.Flush(flushToDisk: true);
            }

            File.Move(temporaryPath, PreferencesPath, overwrite: true);
            CanAutoSave = true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            log.Write("preferences.save", error);
            try
            {
                File.Delete(temporaryPath);
            }
            catch (Exception cleanupError) when (cleanupError is IOException or UnauthorizedAccessException)
            {
                log.Write("preferences.cleanup", cleanupError);
            }

            throw;
        }
    }
}
