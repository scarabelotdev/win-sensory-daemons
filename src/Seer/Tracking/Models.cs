using System.Text.Json.Serialization;

namespace Seer.Tracking;

public enum TrackerState
{
    Watching = 0,
    AfkIdle = 1,
    Paused = 2,
    PrivateMode = 3
}

public static class BlockSlotHelper
{
    public static int GetBlockIndex(DateTime dt) => dt.Hour / 6; // 0, 1, 2, 3

    public static string GetBlockSlot(int blockIndex) => blockIndex switch
    {
        0 => "00-06",
        1 => "06-12",
        2 => "12-18",
        _ => "18-24"
    };

    public static string GetBlockLabel(int blockIndex) => blockIndex switch
    {
        0 => "Late Night (00:00–06:00)",
        1 => "Morning (06:00–12:00)",
        2 => "Afternoon (12:00–18:00)",
        _ => "Evening (18:00–00:00)"
    };

    public static DateTime GetBlockStart(DateTime date, int blockIndex)
        => date.Date.AddHours(blockIndex * 6);

    public static DateTime GetBlockEnd(DateTime date, int blockIndex)
        => date.Date.AddHours((blockIndex + 1) * 6);

    public static string FormatDuration(int totalSeconds)
    {
        if (totalSeconds < 60)
            return $"{totalSeconds}s";
        int mins = totalSeconds / 60;
        int secs = totalSeconds % 60;
        if (mins < 60)
            return secs > 0 ? $"{mins}m {secs:D2}s" : $"{mins}m";
        int hours = mins / 60;
        int remMins = mins % 60;
        return remMins > 0 ? $"{hours}h {remMins:D2}m" : $"{hours}h";
    }
}

public sealed class WindowStats
{
    public string Key { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = "Other";
    public int OpenSeconds { get; set; }
    public int FocusSeconds { get; set; }
    public int FocusCount { get; set; }
    public DateTime FirstSeen { get; set; }
    public DateTime LastSeen { get; set; }
    public DateTime? LastFocusAt { get; set; }
    public bool IsStillOpen { get; set; }
    public bool WasOpenAtBlockStart { get; set; }

    [JsonIgnore]
    public bool IsFocusedNow { get; set; }
}

public sealed class FocusSegment
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public string WindowKey { get; set; } = string.Empty;
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = "Other";
    public int DurationSeconds { get; set; }
    public string EndReason { get; set; } = "Switched"; // Switched, Afk, Closed, BlockEnd, Paused
}

public sealed class AfkPeriod
{
    public DateTime Start { get; set; }
    public DateTime End { get; set; }
    public int DurationSeconds { get; set; }
    public string TriggerType { get; set; } = "Idle"; // Idle, SessionLock, Sleep
    public string? InterruptedWindowTitle { get; set; }
    public string? InterruptedProcess { get; set; }
    public string? InterruptedProject { get; set; }
}

public sealed class InterruptionEvent
{
    public DateTime Timestamp { get; set; }
    public string Kind { get; set; } = string.Empty; // FocusBreak, AfkMidTask, AbruptClose, UnfinishedAtBlockEnd
    public string PrimaryProcess { get; set; } = string.Empty;
    public string PrimaryTitle { get; set; } = string.Empty;
    public string PrimaryProject { get; set; } = string.Empty;
    public int PriorFocusSeconds { get; set; }
    public string? InterruptingProcess { get; set; }
    public string? InterruptingTitle { get; set; }
    public bool? ReturnedToPrimary { get; set; }
    public int? ReturnDelaySeconds { get; set; }
    public string Description { get; set; } = string.Empty;
}

public sealed class ProjectSummary
{
    public string ProjectTag { get; set; } = string.Empty;
    public int FocusSeconds { get; set; }
    public int OpenSeconds { get; set; }
    public int WindowCount { get; set; }
}

public sealed class BlockState
{
    public string Date { get; set; } = string.Empty; // yyyy-MM-dd
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty; // 00-06, 06-12, 12-18, 18-24
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime BlockStart { get; set; }
    public DateTime BlockEnd { get; set; }
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int ActiveSeconds { get; set; }
    public int AfkSeconds { get; set; }
    public int ContextSwitchCount { get; set; }

    public Dictionary<string, WindowStats> Windows { get; set; } = new(StringComparer.Ordinal);
    public List<FocusSegment> FocusSegments { get; set; } = new();
    public List<AfkPeriod> AfkPeriods { get; set; } = new();
}

public sealed class BlockSummaryReport
{
    public string Date { get; set; } = string.Empty;
    public int BlockIndex { get; set; }
    public string BlockSlot { get; set; } = string.Empty;
    public string BlockLabel { get; set; } = string.Empty;
    public DateTime BlockStart { get; set; }
    public DateTime LastUpdated { get; set; }
    public bool IsFinalized { get; set; }
    public int ActiveSeconds { get; set; }
    public int AfkSeconds { get; set; }
    public int ContextSwitchCount { get; set; }

    public List<ProjectSummary> Projects { get; set; } = new();
    public List<WindowStats> TopWindowsByFocus { get; set; } = new();
    public List<WindowStats> TopWindowsByOpenTime { get; set; } = new();
    public List<FocusSegment> DeepFocusBlocks { get; set; } = new();
    public List<InterruptionEvent> Interruptions { get; set; } = new();
    public List<WindowStats> StillOpenAtEnd { get; set; } = new();
    public List<AfkPeriod> AfkPeriods { get; set; } = new();
}

public sealed class LiveWindowView
{
    public string ProcessName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string ProjectTag { get; set; } = string.Empty;
    public int OpenSeconds { get; set; }
    public int FocusSeconds { get; set; }
    public bool IsFocusedNow { get; set; }
    public bool IsMinimized { get; set; }
}

public sealed class LiveSnapshot
{
    public TrackerState State { get; set; }
    public bool IsPaused { get; set; }
    public bool IsPrivateMode { get; set; }
    public string CurrentDate { get; set; } = string.Empty;
    public string CurrentBlockSlot { get; set; } = string.Empty;
    public string CurrentBlockLabel { get; set; } = string.Empty;
    public int BlockActiveSeconds { get; set; }
    public int BlockAfkSeconds { get; set; }
    public int BlockOpenWindowCount { get; set; }
    public string ActiveProcess { get; set; } = "-";
    public string ActiveTitle { get; set; } = "No active window";
    public string ActiveProject { get; set; } = "-";
    public int IdleSeconds { get; set; }
    public List<LiveWindowView> OpenWindowsNow { get; set; } = new();
    public List<WindowStats> TopBlockWindows { get; set; } = new();
    public List<InterruptionEvent> RecentInterruptions { get; set; } = new();
}
