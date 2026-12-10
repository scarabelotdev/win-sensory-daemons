using System.Text.Json.Serialization;

namespace Typer.Capture;

public enum TyperState
{
    Capturing = 0,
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

    public static int CountWords(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return 0;
        int count = 0;
        bool inWord = false;
        foreach (char c in text)
        {
            if (char.IsWhiteSpace(c))
            {
                inWord = false;
            }
            else if (!inWord)
            {
                inWord = true;
                count++;
            }
        }
        return count;
    }

    public static double EstimateWpm(int charCount, DateTime start, DateTime end)
    {
        double minutes = Math.Max(0.25, (end - start).TotalMinutes);
        return Math.Round((charCount / 5.0) / minutes, 1);
    }
}

public sealed class TypingSession
{
    public string WindowKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = "Outros";
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string Text { get; set; } = string.Empty;
    public int CharCount { get; set; }
    public int WordCount { get; set; }
    public int KeystrokeCount { get; set; }
    public int ShortcutCount { get; set; }
    public Dictionary<string, int> Shortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> ShortcutEvents { get; set; } = new();
    public double EstimatedWpm { get; set; }
}

public sealed class WindowTypingSummary
{
    public string WindowKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = "Outros";
    public int CharCount { get; set; }
    public int WordCount { get; set; }
    public int KeystrokeCount { get; set; }
    public int ShortcutCount { get; set; }
    public int SessionCount { get; set; }
    public DateTime FirstTypedAt { get; set; }
    public DateTime LastTypedAt { get; set; }
    public string RecentSnippet { get; set; } = string.Empty;
}

public sealed class ProjectTypingSummary
{
    public string ProjectTag { get; set; } = string.Empty;
    public int CharCount { get; set; }
    public int WordCount { get; set; }
    public int KeystrokeCount { get; set; }
    public int ShortcutCount { get; set; }
}

public sealed class TyperBlockState
{
    public string Date { get; set; } = string.Empty;
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty;
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime BlockStart { get; set; }
    public DateTime BlockEnd { get; set; }
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int TotalKeystrokes { get; set; }
    public int TotalChars { get; set; }
    public int TotalWords { get; set; }
    public int TotalShortcuts { get; set; }
    public Dictionary<string, int> ShortcutTotals { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, WindowTypingSummary> Windows { get; set; } = new(StringComparer.Ordinal);
    public List<TypingSession> Sessions { get; set; } = new();
}

public sealed class TyperBlockReport
{
    public string Date { get; set; } = string.Empty;
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty;
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int TotalKeystrokes { get; set; }
    public int TotalChars { get; set; }
    public int TotalWords { get; set; }
    public int TotalShortcuts { get; set; }
    public List<ProjectTypingSummary> Projects { get; set; } = new();
    public List<WindowTypingSummary> TopWindows { get; set; } = new();
    public Dictionary<string, int> TopShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public List<TypingSession> Sessions { get; set; } = new();
}

public sealed class LiveTypingSnapshot
{
    public TyperState State { get; set; }
    public bool IsPaused { get; set; }
    public bool IsPrivateMode { get; set; }
    public string CurrentDate { get; set; } = string.Empty;
    public string CurrentBlockSlot { get; set; } = string.Empty;
    public int TotalKeystrokes { get; set; }
    public int TotalChars { get; set; }
    public int TotalWords { get; set; }
    public int TotalShortcuts { get; set; }
    public string ActiveProcess { get; set; } = "-";
    public string ActiveTitle { get; set; } = "-";
    public string ActiveProject { get; set; } = "-";
    public string LiveBufferPreview { get; set; } = string.Empty;
    public List<TypingSession> RecentSessions { get; set; } = new();
    public List<WindowTypingSummary> TopWindows { get; set; } = new();
    public Dictionary<string, int> TopShortcuts { get; set; } = new(StringComparer.OrdinalIgnoreCase);
}
