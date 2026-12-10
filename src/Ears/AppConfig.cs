using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ears;

public enum MicRecordingMode
{
    Off = 0,
    Mixed = 1,
    SeparateTrack = 2
}

public sealed class AppConfig
{
    public int BitrateKbps { get; set; } = 64;
    public int ChunkDurationSeconds { get; set; } = 360; // 6 minutes
    public MicRecordingMode MicMode { get; set; } = MicRecordingMode.Off;
    public bool SmartSilenceZeroLoss { get; set; } = true;
    public int PreRollSeconds { get; set; } = 6;
    public int SilenceHoldSeconds { get; set; } = 90;
    public float MicGain { get; set; } = 1.0f;
    public float PcGain { get; set; } = 1.0f;
    public string RecordingsFolder { get; set; } = Path.Combine(BaseDir, "recordings");

    public static string BaseDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinSensoryDaemons",
        "Ears");
    public static string ConfigPath => Path.Combine(BaseDir, "config.json");

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        Converters = { new JsonStringEnumConverter() }
    };

    public static AppConfig Load()
    {
        try
        {
            if (File.Exists(ConfigPath))
            {
                string json = File.ReadAllText(ConfigPath);
                var cfg = JsonSerializer.Deserialize<AppConfig>(json, JsonOpts);
                if (cfg != null)
                {
                    Directory.CreateDirectory(cfg.RecordingsFolder);
                    return cfg;
                }
            }
        }
        catch
        {
            // Fallback to default on corrupt config
        }

        var def = new AppConfig();
        Directory.CreateDirectory(def.RecordingsFolder);
        def.Save();
        return def;
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            Directory.CreateDirectory(RecordingsFolder);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch
        {
            // Ignore transient IO lock
        }
    }
}
