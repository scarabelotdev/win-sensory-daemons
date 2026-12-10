using Seer.Tracking;

namespace Seer.Reporting;

public static class BlockAnalyzer
{
    public static BlockSummaryReport Analyze(BlockState block, AppConfig config)
    {
        int deepFocusMinSec = Math.Max(180, config.DeepFocusMinMinutes * 60);

        var projects = block.Windows.Values
            .GroupBy(w => w.ProjectTag, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProjectSummary
            {
                ProjectTag = g.Key,
                FocusSeconds = g.Sum(x => x.FocusSeconds),
                OpenSeconds = g.Sum(x => x.OpenSeconds),
                WindowCount = g.Count()
            })
            .OrderByDescending(p => p.FocusSeconds)
            .ThenByDescending(p => p.OpenSeconds)
            .ToList();

        var topFocus = block.Windows.Values
            .Where(w => w.FocusSeconds > 0)
            .OrderByDescending(w => w.FocusSeconds)
            .ThenByDescending(w => w.OpenSeconds)
            .Take(20)
            .ToList();

        var topOpen = block.Windows.Values
            .Where(w => w.OpenSeconds > 0)
            .OrderByDescending(w => w.OpenSeconds)
            .ThenByDescending(w => w.FocusSeconds)
            .Take(20)
            .ToList();

        var deepFocusBlocks = BuildDeepFocusBlocks(block.FocusSegments, deepFocusMinSec);
        var interruptions = DetectInterruptions(block, config, deepFocusMinSec);

        var stillOpen = block.Windows.Values
            .Where(w => w.IsStillOpen && (w.FocusSeconds >= 60 || w.OpenSeconds >= 600))
            .OrderByDescending(w => w.FocusSeconds)
            .ThenByDescending(w => w.OpenSeconds)
            .Take(12)
            .ToList();

        return new BlockSummaryReport
        {
            Date = block.Date,
            BlockIndex = block.BlockIndex,
            BlockSlot = block.BlockSlot,
            BlockLabel = block.BlockLabel,
            BlockStart = block.BlockStart,
            LastUpdated = block.LastUpdated,
            IsFinalized = block.IsFinalized,
            ActiveSeconds = block.ActiveSeconds,
            AfkSeconds = block.AfkSeconds,
            ContextSwitchCount = block.ContextSwitchCount,
            Projects = projects,
            TopWindowsByFocus = topFocus,
            TopWindowsByOpenTime = topOpen,
            DeepFocusBlocks = deepFocusBlocks,
            Interruptions = interruptions,
            StillOpenAtEnd = stillOpen,
            AfkPeriods = block.AfkPeriods.ToList()
        };
    }

    private static List<FocusSegment> BuildDeepFocusBlocks(List<FocusSegment> segments, int deepFocusMinSec)
    {
        if (segments.Count == 0)
            return new List<FocusSegment>();

        // Coalesce adjacent segments on the same WindowKey separated by <= 20s flicker
        var merged = new List<FocusSegment>();
        foreach (var seg in segments)
        {
            if (seg.DurationSeconds <= 0)
                continue;

            if (merged.Count > 0)
            {
                var prev = merged[^1];
                double gap = (seg.Start - prev.End).TotalSeconds;
                if (prev.WindowKey == seg.WindowKey && gap >= 0 && gap <= 20)
                {
                    merged[^1] = new FocusSegment
                    {
                        Start = prev.Start,
                        End = seg.End,
                        WindowKey = prev.WindowKey,
                        ProcessName = prev.ProcessName,
                        Title = prev.Title,
                        ProjectTag = prev.ProjectTag,
                        DurationSeconds = prev.DurationSeconds + seg.DurationSeconds,
                        EndReason = seg.EndReason
                    };
                    continue;
                }
            }

            merged.Add(new FocusSegment
            {
                Start = seg.Start,
                End = seg.End,
                WindowKey = seg.WindowKey,
                ProcessName = seg.ProcessName,
                Title = seg.Title,
                ProjectTag = seg.ProjectTag,
                DurationSeconds = seg.DurationSeconds,
                EndReason = seg.EndReason
            });
        }

        return merged
            .Where(s => s.DurationSeconds >= deepFocusMinSec)
            .OrderByDescending(s => s.DurationSeconds)
            .ToList();
    }

    private static List<InterruptionEvent> DetectInterruptions(BlockState block, AppConfig config, int deepFocusMinSec)
    {
        var events = new List<InterruptionEvent>();
        var segs = block.FocusSegments;

        for (int i = 0; i < segs.Count; i++)
        {
            var seg = segs[i];
            if (seg.DurationSeconds < 120)
                continue;

            if (seg.EndReason == "Closed" && seg.DurationSeconds >= 120)
            {
                events.Add(new InterruptionEvent
                {
                    Timestamp = seg.End,
                    Kind = "AbruptClose",
                    PrimaryProcess = seg.ProcessName,
                    PrimaryTitle = seg.Title,
                    PrimaryProject = seg.ProjectTag,
                    PriorFocusSeconds = seg.DurationSeconds,
                    Description = $"Window closed after {BlockSlotHelper.FormatDuration(seg.DurationSeconds)} in focus: {seg.Title} ({seg.ProcessName})."
                });
            }
            else if (seg.EndReason == "Switched" && seg.DurationSeconds >= deepFocusMinSec && i + 1 < segs.Count)
            {
                var next = segs[i + 1];
                if (next.WindowKey == seg.WindowKey)
                    continue;

                // Check if user returned to seg.WindowKey within BriefInterruptionMaxSeconds
                bool returned = false;
                int? returnDelay = null;
                for (int j = i + 1; j < segs.Count; j++)
                {
                    double delta = (segs[j].Start - seg.End).TotalSeconds;
                    if (delta > config.BriefInterruptionMaxSeconds * 3)
                        break;
                    if (segs[j].WindowKey == seg.WindowKey)
                    {
                        returned = true;
                        returnDelay = (int)Math.Round(delta);
                        break;
                    }
                }

                string returnNote = returned
                    ? $"returned after {BlockSlotHelper.FormatDuration(returnDelay ?? 0)}"
                    : "did not return to this window in this block";

                events.Add(new InterruptionEvent
                {
                    Timestamp = seg.End,
                    Kind = "FocusBreak",
                    PrimaryProcess = seg.ProcessName,
                    PrimaryTitle = seg.Title,
                    PrimaryProject = seg.ProjectTag,
                    PriorFocusSeconds = seg.DurationSeconds,
                    InterruptingProcess = next.ProcessName,
                    InterruptingTitle = next.Title,
                    ReturnedToPrimary = returned,
                    ReturnDelaySeconds = returnDelay,
                    Description = $"Focus of {BlockSlotHelper.FormatDuration(seg.DurationSeconds)} in [{seg.ProjectTag}] \"{Truncate(seg.Title, 55)}\" interrupted by {next.ProcessName} (\"{Truncate(next.Title, 45)}\") — {returnNote}."
                });
            }
        }

        foreach (var afk in block.AfkPeriods)
        {
            if (afk.DurationSeconds < config.IdleThresholdSeconds)
                continue;

            if (!string.IsNullOrWhiteSpace(afk.InterruptedWindowTitle))
            {
                events.Add(new InterruptionEvent
                {
                    Timestamp = afk.Start,
                    Kind = "AfkMidTask",
                    PrimaryProcess = afk.InterruptedProcess ?? "-",
                    PrimaryTitle = afk.InterruptedWindowTitle,
                    PrimaryProject = afk.InterruptedProject ?? "Other",
                    PriorFocusSeconds = 0,
                    Description = $"Idle / Away ({afk.TriggerType}) for {BlockSlotHelper.FormatDuration(afk.DurationSeconds)} while in [{afk.InterruptedProject ?? "Other"}] \"{Truncate(afk.InterruptedWindowTitle, 55)}\"."
                });
            }
        }

        if (block.IsFinalized)
        {
            var pending = block.Windows.Values
                .Where(w => w.IsStillOpen && w.FocusSeconds >= 180)
                .OrderByDescending(w => w.FocusSeconds)
                .Take(5)
                .ToList();

            foreach (var w in pending)
            {
                events.Add(new InterruptionEvent
                {
                    Timestamp = block.LastUpdated,
                    Kind = "UnfinishedAtBlockEnd",
                    PrimaryProcess = w.ProcessName,
                    PrimaryTitle = w.Title,
                    PrimaryProject = w.ProjectTag,
                    PriorFocusSeconds = w.FocusSeconds,
                    Description = $"Still open at end of block {block.BlockSlot}: [{w.ProjectTag}] \"{Truncate(w.Title, 60)}\" (Focus {BlockSlotHelper.FormatDuration(w.FocusSeconds)} | Open {BlockSlotHelper.FormatDuration(w.OpenSeconds)})."
                });
            }
        }

        return events
            .OrderByDescending(e => e.Timestamp)
            .Take(25)
            .ToList();
    }

    private static string Truncate(string s, int max)
        => s.Length <= max ? s : s[..(max - 3)] + "...";
}
