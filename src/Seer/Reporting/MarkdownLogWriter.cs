using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Seer.Tracking;

namespace Seer.Reporting;

public static class MarkdownLogWriter
{
    private static readonly UTF8Encoding Utf8NoBom = new(false);

    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    public static string GetDayFolder(AppConfig config, string date)
        => Path.Combine(config.LogsFolder, date);

    public static string GetLiveStatePath(AppConfig config, string date)
        => Path.Combine(GetDayFolder(config, date), "day_live.json");

    public static string GetBlockReportPath(AppConfig config, string date, string blockSlot)
        => Path.Combine(GetDayFolder(config, date), $"block_{blockSlot}.json");

    public static string GetDayMarkdownPath(AppConfig config, string date)
        => Path.Combine(GetDayFolder(config, date), $"{date}.md");

    public static void SaveLiveState(AppConfig config, BlockState block)
    {
        try
        {
            string dir = GetDayFolder(config, block.Date);
            Directory.CreateDirectory(dir);

            string livePath = GetLiveStatePath(config, block.Date);
            string tmpPath = livePath + ".tmp";
            File.WriteAllText(tmpPath, JsonSerializer.Serialize(block, JsonOpts), Utf8NoBom);
            File.Move(tmpPath, livePath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO error
        }
    }

    public static BlockState? TryLoadLiveState(AppConfig config, string date)
    {
        try
        {
            string livePath = GetLiveStatePath(config, date);
            if (!File.Exists(livePath))
                return null;
            return JsonSerializer.Deserialize<BlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static List<BlockState> FindUnfinalizedPreviousLiveStates(AppConfig config, string currentDate, int currentBlockIndex)
    {
        var pending = new List<BlockState>();
        try
        {
            if (!Directory.Exists(config.LogsFolder))
                return pending;

            foreach (string dayDir in Directory.GetDirectories(config.LogsFolder))
            {
                string livePath = Path.Combine(dayDir, "day_live.json");
                if (!File.Exists(livePath))
                    continue;

                try
                {
                    var state = JsonSerializer.Deserialize<BlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
                    if (state == null || state.IsFinalized)
                        continue;

                    bool isPastDay = string.CompareOrdinal(state.Date, currentDate) < 0;
                    bool isSameDayPastBlock = state.Date == currentDate && state.BlockIndex < currentBlockIndex;
                    if (isPastDay || isSameDayPastBlock)
                    {
                        pending.Add(state);
                    }
                }
                catch { }
            }
        }
        catch { }

        return pending.OrderBy(b => b.Date).ThenBy(b => b.BlockIndex).ToList();
    }

    public static BlockSummaryReport WriteBlockReportAndRebuildMarkdown(AppConfig config, BlockState block, bool writeFinalJson)
    {
        string dir = GetDayFolder(config, block.Date);
        Directory.CreateDirectory(dir);

        var report = BlockAnalyzer.Analyze(block, config);

        if (writeFinalJson)
        {
            string blockJsonPath = GetBlockReportPath(config, block.Date, block.BlockSlot);
            string tmpJson = blockJsonPath + ".tmp";
            File.WriteAllText(tmpJson, JsonSerializer.Serialize(report, JsonOpts), Utf8NoBom);
            File.Move(tmpJson, blockJsonPath, overwrite: true);
        }

        RebuildDayMarkdown(config, block.Date, report);
        return report;
    }

    public static void RebuildDayMarkdown(AppConfig config, string date, BlockSummaryReport? liveOrCurrentReport = null)
    {
        try
        {
            string dir = GetDayFolder(config, date);
            Directory.CreateDirectory(dir);

            var reportsBySlot = new Dictionary<int, BlockSummaryReport>();

            foreach (int idx in new[] { 0, 1, 2, 3 })
            {
                string slot = BlockSlotHelper.GetBlockSlot(idx);
                string path = GetBlockReportPath(config, date, slot);
                if (File.Exists(path))
                {
                    try
                    {
                        var r = JsonSerializer.Deserialize<BlockSummaryReport>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
                        if (r != null)
                            reportsBySlot[idx] = r;
                    }
                    catch { }
                }
            }

            if (liveOrCurrentReport != null && liveOrCurrentReport.Date == date)
            {
                reportsBySlot[liveOrCurrentReport.BlockIndex] = liveOrCurrentReport;
            }

            var ordered = reportsBySlot.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

            var sb = new StringBuilder(4096);
            sb.AppendLine($"# Seer — Window Activity Log `{date}`");
            sb.AppendLine();
            sb.AppendLine($"- **Updated**: `{DateTime.Now:yyyy-MM-dd HH:mm:ss}`");

            int totalActive = ordered.Sum(r => r.ActiveSeconds);
            int totalAfk = ordered.Sum(r => r.AfkSeconds);
            int totalSwitches = ordered.Sum(r => r.ContextSwitchCount);

            sb.AppendLine($"- **Total Active Time**: `{BlockSlotHelper.FormatDuration(totalActive)}` | **AFK / Idle**: `{BlockSlotHelper.FormatDuration(totalAfk)}` | **Context Switches**: `{totalSwitches}`");
            sb.AppendLine();

            // Day-wide project aggregate
            var dayProjects = ordered
                .SelectMany(r => r.Projects)
                .GroupBy(p => p.ProjectTag, StringComparer.OrdinalIgnoreCase)
                .Select(g => new
                {
                    Tag = g.Key,
                    Focus = g.Sum(x => x.FocusSeconds),
                    Open = g.Sum(x => x.OpenSeconds)
                })
                .OrderByDescending(p => p.Focus)
                .ThenByDescending(p => p.Open)
                .ToList();

            if (dayProjects.Count > 0)
            {
                sb.AppendLine("## Summary by Project / Context (Day)");
                sb.AppendLine();
                sb.AppendLine("| Project / Context | Focus Time | Open Time |");
                sb.AppendLine("| :--- | ---: | ---: |");
                foreach (var p in dayProjects)
                {
                    sb.AppendLine($"| **{EscapeMd(p.Tag)}** | {BlockSlotHelper.FormatDuration(p.Focus)} | {BlockSlotHelper.FormatDuration(p.Open)} |");
                }
                sb.AppendLine();
            }

            foreach (var r in ordered)
            {
                string statusTag = r.IsFinalized ? "FINALIZED" : "IN PROGRESS";
                sb.AppendLine("---");
                sb.AppendLine();
                sb.AppendLine($"## Block `{r.BlockSlot}` — {r.BlockLabel} [{statusTag}]");
                sb.AppendLine();
                sb.AppendLine($"- **Active**: `{BlockSlotHelper.FormatDuration(r.ActiveSeconds)}` | **AFK**: `{BlockSlotHelper.FormatDuration(r.AfkSeconds)}` | **Focus Switches**: `{r.ContextSwitchCount}` | **Last Updated**: `{r.LastUpdated:HH:mm:ss}`");
                sb.AppendLine();

                if (r.TopWindowsByFocus.Count > 0)
                {
                    sb.AppendLine("### Top Windows by Focus (and Open Time)");
                    sb.AppendLine();
                    sb.AppendLine("| Process | Window | Project | Focus | Open |");
                    sb.AppendLine("| :--- | :--- | :--- | ---: | ---: |");
                    foreach (var w in r.TopWindowsByFocus.Take(12))
                    {
                        sb.AppendLine($"| `{EscapeMd(w.ProcessName)}` | {EscapeMd(w.Title)} | {EscapeMd(w.ProjectTag)} | {BlockSlotHelper.FormatDuration(w.FocusSeconds)} | {BlockSlotHelper.FormatDuration(w.OpenSeconds)} |");
                    }
                    sb.AppendLine();
                }

                if (r.DeepFocusBlocks.Count > 0)
                {
                    sb.AppendLine("### Deep Focus Sessions");
                    sb.AppendLine();
                    foreach (var df in r.DeepFocusBlocks.Take(10))
                    {
                        sb.AppendLine($"- `{df.Start:HH:mm}–{df.End:HH:mm}` (**{BlockSlotHelper.FormatDuration(df.DurationSeconds)}**) · [{EscapeMd(df.ProjectTag)}] `{EscapeMd(df.ProcessName)}` — {EscapeMd(df.Title)} *(end: {df.EndReason})*");
                    }
                    sb.AppendLine();
                }

                if (r.Interruptions.Count > 0)
                {
                    sb.AppendLine("### Detected Interruptions & Pending Work");
                    sb.AppendLine();
                    foreach (var intr in r.Interruptions.Take(15))
                    {
                        sb.AppendLine($"- `{intr.Timestamp:HH:mm:ss}` **[{intr.Kind}]** {EscapeMd(intr.Description)}");
                    }
                    sb.AppendLine();
                }

                if (r.StillOpenAtEnd.Count > 0)
                {
                    sb.AppendLine("### Windows Still Open at Block End");
                    sb.AppendLine();
                    foreach (var w in r.StillOpenAtEnd.Take(8))
                    {
                        sb.AppendLine($"- `{EscapeMd(w.ProcessName)}` — {EscapeMd(w.Title)} *(Focus {BlockSlotHelper.FormatDuration(w.FocusSeconds)} / Open {BlockSlotHelper.FormatDuration(w.OpenSeconds)})*");
                    }
                    sb.AppendLine();
                }
            }

            string mdPath = GetDayMarkdownPath(config, date);
            string tmpMd = mdPath + ".tmp";
            File.WriteAllText(tmpMd, sb.ToString(), Utf8NoBom);
            File.Move(tmpMd, mdPath, overwrite: true);
        }
        catch
        {
            // Ignore transient IO error
        }
    }

    private static string EscapeMd(string s)
        => s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
