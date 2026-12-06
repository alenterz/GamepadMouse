using System.Text.Json;
using GamepadMouse.Service.Models;

namespace GamepadMouse.Service.Services;

/// <summary>
/// Ayarları %AppData%\GamepadMouse\settings.json dosyasında atomik ve iş parçacığı güvenli olarak saklar.
/// </summary>
public sealed class SettingsStore
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true
    };

    private readonly object _sync = new();

    public string SettingsDirectory { get; }
    public string SettingsFilePath { get; }

    public SettingsStore()
    {
        string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        SettingsDirectory = Path.Combine(appData, "GamepadMouse");
        SettingsFilePath = Path.Combine(SettingsDirectory, "settings.json");
    }

    /// <summary>
    /// JSON dosyasını okur; dosya yoksa veya bozuksa varsayılan ayarları oluşturup kaydeder.
    /// </summary>
    public AppSettings Load()
    {
        lock (_sync)
        {
            try
            {
                if (!File.Exists(SettingsFilePath))
                {
                    var defaults = new AppSettings();
                    SaveInternal(defaults);
                    return defaults;
                }

                string json = File.ReadAllText(SettingsFilePath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions) ?? new AppSettings();
                loaded.Clamp();
                return loaded;
            }
            catch
            {
                var fallback = new AppSettings();
                SaveInternal(fallback);
                return fallback;
            }
        }
    }

    /// <summary>
    /// Ayarları doğrular ve geçici dosya üzerinden atomik biçimde diske yazar.
    /// </summary>
    public AppSettings Save(AppSettings settings)
    {
        lock (_sync)
        {
            AppSettings copy = settings.Clone();
            copy.Clamp();
            SaveInternal(copy);
            return copy;
        }
    }

    private void SaveInternal(AppSettings settings)
    {
        Directory.CreateDirectory(SettingsDirectory);
        string tempPath = SettingsFilePath + ".tmp";
        string json = JsonSerializer.Serialize(settings, JsonOptions);
        File.WriteAllText(tempPath, json);
        File.Move(tempPath, SettingsFilePath, overwrite: true);
    }
}
