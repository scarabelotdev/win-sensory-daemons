namespace Clipper.Capture;

public enum ClipperState
{
    Watching = 0,
    PrivateMode = 1,
    Paused = 2
}

public static class BlockSlotHelper
{
    public static int GetBlockIndex(DateTime dt) => dt.Hour / 6;

    public static string GetBlockSlot(int blockIndex) => blockIndex switch
    {
        0 => "00-06",
        1 => "06-12",
        2 => "12-18",
        _ => "18-24"
    };

    public static string GetBlockLabel(int blockIndex) => blockIndex switch
    {
        0 => "Madrugada (00:00–06:00)",
        1 => "Manhã (06:00–12:00)",
        2 => "Tarde (12:00–18:00)",
        _ => "Noite (18:00–00:00)"
    };

    public static DateTime GetBlockStart(DateTime date, int blockIndex)
        => date.Date.AddHours(blockIndex * 6);

    public static DateTime GetBlockEnd(DateTime date, int blockIndex)
        => date.Date.AddHours((blockIndex + 1) * 6);
}

public sealed class ClipboardItemEntry
{
    public DateTime Timestamp { get; set; }
    public string Kind { get; set; } = "Text"; // URL, Code, Error, Path, Files, Image, Text
    public string Hash { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string WindowTitle { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = "Outros";
    public string Content { get; set; } = string.Empty;
    public string Preview { get; set; } = string.Empty;
    public string? ImagePath { get; set; }
    public int CharCount { get; set; }
    public int RepeatCount { get; set; } = 1;
}

public sealed class ClipperBlockState
{
    public string Date { get; set; } = string.Empty;
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty;
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime BlockStart { get; set; }
    public DateTime BlockEnd { get; set; }
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int TotalClips { get; set; }
    public int TextClips { get; set; }
    public int UrlClips { get; set; }
    public int ImageClips { get; set; }
    public Dictionary<string, int> ByKind { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> ByProject { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ClipboardItemEntry> Items { get; set; } = new();
}

public sealed class ClipperBlockReport
{
    public string Date { get; set; } = string.Empty;
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty;
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int TotalClips { get; set; }
    public int TextClips { get; set; }
    public int UrlClips { get; set; }
    public int ImageClips { get; set; }
    public Dictionary<string, int> ByKind { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, int> ByProject { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<ClipboardItemEntry> Items { get; set; } = new();
}

public sealed class LiveClipboardSnapshot
{
    public ClipperState State { get; set; }
    public bool IsPaused { get; set; }
    public bool IsPrivateMode { get; set; }
    public string CurrentDate { get; set; } = string.Empty;
    public string CurrentBlockSlot { get; set; } = string.Empty;
    public int TotalClips { get; set; }
    public int UrlClips { get; set; }
    public int ImageClips { get; set; }
    public List<ClipboardItemEntry> RecentItems { get; set; } = new();
}
