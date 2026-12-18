using System.IO;
using System.Text.Json;
using ScrollKeeper.Services.Serialization;

namespace ScrollKeeper.Services.Settings;

/// <summary>Stores settings as JSON in <c>%APPDATA%\ScrollKeeper\settings.json</c>.</summary>
public sealed class JsonSettingsService : ISettingsService
{
    private readonly string _filePath = Path.Combine(AppPaths.RoamingFolder, "settings.json");

    public JsonSettingsService()
    {
        Current = Load();
    }

    public AppSettings Current { get; private set; }

    public string AddonsFolder =>
        string.IsNullOrWhiteSpace(Current.AddonsFolderPath)
            ? EsoPaths.FindAddonsFolder()
            : Current.AddonsFolderPath.Trim();

    public event EventHandler<AppSettings>? SettingsChanged;

    public void Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);

        Directory.CreateDirectory(Path.GetDirectoryName(_filePath)!);

        // Write to a temp file first so a crash mid-write never leaves a corrupted settings file.
        var tempPath = _filePath + ".tmp";
        File.WriteAllText(tempPath, JsonSerializer.Serialize(settings, StorageJsonContext.Default.AppSettings));
        File.Move(tempPath, _filePath, overwrite: true);

        Current = settings;
        SettingsChanged?.Invoke(this, settings);
    }

    private AppSettings Load()
    {
        try
        {
            if (!File.Exists(_filePath))
                return new AppSettings();

            return JsonSerializer.Deserialize(File.ReadAllText(_filePath), StorageJsonContext.Default.AppSettings)
                   ?? new AppSettings();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            // Unreadable or corrupted settings must not prevent the app from starting.
            return new AppSettings();
        }
    }
}
