using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Clipper.Capture;

namespace Clipper.Reporting;

public static class ClipperLogWriter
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

    public static void SaveLiveState(AppConfig config, ClipperBlockState block)
    {
        try
        {
            string dir = GetDayFolder(config, block.Date);
            Directory.CreateDirectory(dir);
            string livePath = GetLiveStatePath(config, block.Date);
            string tmp = livePath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(block, JsonOpts), Utf8NoBom);
            File.Move(tmp, livePath, overwrite: true);
        }
        catch { }
    }

    public static ClipperBlockState? TryLoadLiveState(AppConfig config, string date)
    {
        try
        {
            string livePath = GetLiveStatePath(config, date);
            if (!File.Exists(livePath)) return null;
            return JsonSerializer.Deserialize<ClipperBlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
        }
        catch { return null; }
    }

    public static List<ClipperBlockState> FindUnfinalizedPreviousLiveStates(AppConfig config, string currentDate, int currentBlockIndex)
    {
        var pending = new List<ClipperBlockState>();
        try
        {
            if (!Directory.Exists(config.LogsFolder)) return pending;
            foreach (string dayDir in Directory.GetDirectories(config.LogsFolder))
            {
                string livePath = Path.Combine(dayDir, "day_live.json");
                if (!File.Exists(livePath)) continue;
                try
                {
                    var state = JsonSerializer.Deserialize<ClipperBlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
                    if (state == null || state.IsFinalized) continue;
                    bool pastDay = string.CompareOrdinal(state.Date, currentDate) < 0;
                    bool pastBlock = state.Date == currentDate && state.BlockIndex < currentBlockIndex;
                    if (pastDay || pastBlock)
                        pending.Add(state);
                }
                catch { }
            }
        }
        catch { }
        return pending.OrderBy(b => b.Date).ThenBy(b => b.BlockIndex).ToList();
    }

    public static ClipperBlockReport BuildReport(ClipperBlockState block) => new()
    {
        Date = block.Date,
        BlockIndex = block.BlockIndex,
        BlockSlot = block.BlockSlot,
        BlockLabel = block.BlockLabel,
        LastUpdated = block.LastUpdated,
        IsFinalized = block.IsFinalized,
        TotalClips = block.TotalClips,
        TextClips = block.TextClips,
        UrlClips = block.UrlClips,
        ImageClips = block.ImageClips,
        ByKind = new Dictionary<string, int>(block.ByKind, StringComparer.OrdinalIgnoreCase),
        ByProject = new Dictionary<string, int>(block.ByProject, StringComparer.OrdinalIgnoreCase),
        Items = block.Items.ToList()
    };

    public static ClipperBlockReport WriteBlockReportAndRebuildMarkdown(AppConfig config, ClipperBlockState block, bool writeFinalJson)
    {
        string dir = GetDayFolder(config, block.Date);
        Directory.CreateDirectory(dir);

        var report = BuildReport(block);
        if (writeFinalJson)
        {
            string blockJsonPath = GetBlockReportPath(config, block.Date, block.BlockSlot);
            string tmp = blockJsonPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(report, JsonOpts), Utf8NoBom);
            File.Move(tmp, blockJsonPath, overwrite: true);
        }

        RebuildDayMarkdown(config, block.Date, report);
        return report;
    }

    public static void RebuildDayMarkdown(AppConfig config, string date, ClipperBlockReport? liveReport = null)
    {
        try
        {
            string dir = GetDayFolder(config, date);
            Directory.CreateDirectory(dir);

            var reportsBySlot = new Dictionary<int, ClipperBlockReport>();
            foreach (int idx in new[] { 0, 1, 2, 3 })
            {
                string slot = BlockSlotHelper.GetBlockSlot(idx);
                string path = GetBlockReportPath(config, date, slot);
                if (File.Exists(path))
                {
                    try
                    {
                        var r = JsonSerializer.Deserialize<ClipperBlockReport>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
                        if (r != null) reportsBySlot[idx] = r;
                    }
                    catch { }
                }
            }

            if (liveReport != null && liveReport.Date == date)
                reportsBySlot[liveReport.BlockIndex] = liveReport;

            var ordered = reportsBySlot.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

            var sb = new StringBuilder(4096);
            sb.AppendLine($"# Clipper — Histórico de Clipboard `{date}`");
            sb.AppendLine();
            sb.AppendLine($"- **Atualizado em**: `{DateTime.Now:yyyy-MM-dd HH:mm:ss}`");
            sb.AppendLine($"- **Total do Dia**: `{ordered.Sum(r => r.TotalClips)} itens` (`{ordered.Sum(r => r.UrlClips)} URLs` | `{ordered.Sum(r => r.ImageClips)} imagens`)");
            sb.AppendLine();

            foreach (var r in ordered)
            {
                string statusTag = r.IsFinalized ? "FINALIZADO" : "EM ANDAMENTO";
                sb.AppendLine("---");
                sb.AppendLine();
                sb.AppendLine($"## Bloco `{r.BlockSlot}` — {r.BlockLabel} [{statusTag}]");
                sb.AppendLine();
                sb.AppendLine($"- **Capturas**: `{r.TotalClips} itens` | **URLs**: `{r.UrlClips}` | **Imagens**: `{r.ImageClips}`");
                if (r.ByProject.Count > 0)
                {
                    string projStr = string.Join(" · ", r.ByProject.OrderByDescending(k => k.Value).Take(8).Select(k => $"{k.Key} ({k.Value})"));
                    sb.AppendLine($"- **Por Projeto**: {projStr}");
                }
                sb.AppendLine();

                foreach (var item in r.Items.TakeLast(40))
                {
                    sb.AppendLine($"- `{item.Timestamp:HH:mm:ss}` **[{item.Kind}]** [{EscapeMd(item.ProjectTag)}] `{EscapeMd(item.ProcessName)}` — {EscapeMd(item.Preview)}");
                    if (!string.IsNullOrWhiteSpace(item.ImagePath))
                        sb.AppendLine($"  - Imagem: `{item.ImagePath}`");
                    else if (item.Content.Contains('\n') || item.Content.Length > 140)
                    {
                        sb.AppendLine("```text");
                        sb.AppendLine(item.Content.Length > 1200 ? item.Content[..1197] + "..." : item.Content);
                        sb.AppendLine("```");
                    }
                }
                sb.AppendLine();
            }

            string mdPath = GetDayMarkdownPath(config, date);
            string tmpMd = mdPath + ".tmp";
            File.WriteAllText(tmpMd, sb.ToString(), Utf8NoBom);
            File.Move(tmpMd, mdPath, overwrite: true);
        }
        catch { }
    }

    private static string EscapeMd(string s)
        => s.Replace("|", "\\|").Replace("\r", " ").Replace("\n", " ");
}
