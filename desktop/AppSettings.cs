using System.Text.Json;

namespace WaveBridge;

public enum LatencyPreset
{
    Low = 0,
    Balanced = 1,
    Stable = 2
}

public enum TransferMode
{
    PhoneToPc = 0,
    PcToPhone = 1,
    Bidirectional = 2
}

public sealed class AppSettings
{
    public float Volume { get; set; } = 1.0f;
    public bool Muted { get; set; } = false;
    public LatencyPreset LatencyMode { get; set; } = LatencyPreset.Balanced;
    public TransferMode Mode { get; set; } = TransferMode.PhoneToPc;
    /// <summary>WASAPI render endpoint id; empty follows the system default output.</summary>
    public string AudioDeviceId { get; set; } = string.Empty;
    public string PreferredAdapter { get; set; } = string.Empty;
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool StartMinimized { get; set; } = false;
    public bool StartMinimizedOnAutostart { get; set; } = true;
    public bool LaunchAtStartup { get; set; } = false;
    public bool AlwaysOnTop { get; set; } = false;
    public int? WindowX { get; set; }
    public int? WindowY { get; set; }

    public static string SettingsDirectory { get; } =
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WaveBridge");

    private static readonly string SettingsPath = Path.Combine(SettingsDirectory, "settings.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(SettingsPath))
            {
                var json = File.ReadAllText(SettingsPath);
                var loaded = JsonSerializer.Deserialize<AppSettings>(json);
                if (loaded != null)
                {
                    loaded.Volume = Math.Clamp(loaded.Volume, 0f, 1.0f);
                    return loaded;
                }
            }
        }
        catch
        {
            // Fallback to defaults if config is corrupt or unreadable.
        }
        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(SettingsDirectory);
            var json = JsonSerializer.Serialize(this, JsonOpts);
            File.WriteAllText(SettingsPath, json);
        }
        catch
        {
            // Non-fatal persistence error.
        }
    }
}
