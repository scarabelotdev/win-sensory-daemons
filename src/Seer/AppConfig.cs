using System.Text.Json;
using System.Text.Json.Serialization;

namespace Seer;

public sealed class ProjectRule
{
    public string Tag { get; set; } = string.Empty;
    public List<string> Keywords { get; set; } = new();
    public List<string> Processes { get; set; } = new();
}

public sealed class AppConfig
{
    public int PollIntervalMs { get; set; } = 1000;
    public int FlushIntervalSeconds { get; set; } = 30;
    public int IdleThresholdSeconds { get; set; } = 180;
    public int DeepFocusMinMinutes { get; set; } = 15;
    public int BriefInterruptionMaxSeconds { get; set; } = 300;
    public int MaxTimelineSegmentsPerBlock { get; set; } = 400;
    public string LogsFolder { get; set; } = Path.Combine(BaseDir, "logs");

    public List<string> IgnoredProcesses { get; set; } = new()
    {
        "TextInputHost",
        "SearchHost",
        "StartMenuExperienceHost",
        "ShellExperienceHost",
        "LockApp",
        "ScreenClippingHost",
        "NVIDIA Overlay",
        "Taskmgr"
    };

    public List<string> PrivateTitleKeywords { get; set; } = new()
    {
        "InPrivate",
        "Incognito",
        "Private Browsing",
        "1Password",
        "Bitwarden",
        "KeePass",
        "KeePassXC",
        "LastPass",
        "Dashlane",
        "Proton Pass"
    };

    public List<ProjectRule> ProjectRules { get; set; } = new()
    {
        new ProjectRule
        {
            Tag = "Development & Terminal",
            Keywords = new() { "Visual Studio", ".cs", ".py", ".ts", ".rs", "PowerShell", "cmd.exe", "GitHub" },
            Processes = new() { "Code", "devenv", "WindowsTerminal", "powershell", "pwsh", "cmd", "rider64", "Seer", "Typer", "Clipper", "Ears" }
        },
        new ProjectRule
        {
            Tag = "AI & Research",
            Keywords = new() { "ChatGPT", "Claude", "Gemini", "Copilot", "Ollama", "Perplexity" }
        },
        new ProjectRule
        {
            Tag = "Design & Creative",
            Keywords = new() { "Figma", "Blender", "Photoshop", "Unity", "Godot", "Unreal" },
            Processes = new() { "Unity", "blender", "Photoshop" }
        },
        new ProjectRule
        {
            Tag = "Communication",
            Keywords = new() { "Discord", "WhatsApp", "Telegram", "Slack", "Teams", "Gmail", "Outlook", "Meet", "Zoom" },
            Processes = new() { "Discord", "WhatsApp", "Telegram", "Slack", "ms-teams" }
        },
        new ProjectRule
        {
            Tag = "Media & Entertainment",
            Keywords = new() { "YouTube", "Spotify", "Twitch", "Netflix", "Steam" },
            Processes = new() { "Spotify", "vlc", "steamwebhelper", "steam" }
        },
        new ProjectRule
        {
            Tag = "Browsing & Research",
            Processes = new() { "chrome", "msedge", "firefox", "brave", "opera", "vivaldi", "zen", "thorium" }
        }
    };

    public static string BaseDir => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "WinSensoryDaemons",
        "Seer");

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
                    cfg.Sanitize();
                    Directory.CreateDirectory(cfg.LogsFolder);
                    return cfg;
                }
            }
        }
        catch
        {
            // Fallback to defaults on corrupt config
        }

        var def = new AppConfig();
        def.Sanitize();
        Directory.CreateDirectory(def.LogsFolder);
        def.Save();
        return def;
    }

    private void Sanitize()
    {
        PollIntervalMs = Math.Clamp(PollIntervalMs, 500, 10000);
        FlushIntervalSeconds = Math.Clamp(FlushIntervalSeconds, 10, 300);
        IdleThresholdSeconds = Math.Clamp(IdleThresholdSeconds, 30, 3600);
        DeepFocusMinMinutes = Math.Clamp(DeepFocusMinMinutes, 3, 180);
        BriefInterruptionMaxSeconds = Math.Clamp(BriefInterruptionMaxSeconds, 30, 1800);
        MaxTimelineSegmentsPerBlock = Math.Clamp(MaxTimelineSegmentsPerBlock, 50, 2000);
        if (string.IsNullOrWhiteSpace(LogsFolder))
            LogsFolder = Path.Combine(BaseDir, "logs");
        IgnoredProcesses ??= new();
        PrivateTitleKeywords ??= new();
        ProjectRules ??= new();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(BaseDir);
            Directory.CreateDirectory(LogsFolder);
            File.WriteAllText(ConfigPath, JsonSerializer.Serialize(this, JsonOpts));
        }
        catch
        {
            // Ignore transient IO lock
        }
    }
}
