using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Typer.Capture;

namespace Typer.Reporting;

public static class TyperLogWriter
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

    public static void SaveLiveState(AppConfig config, TyperBlockState block)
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

    public static TyperBlockState? TryLoadLiveState(AppConfig config, string date)
    {
        try
        {
            string livePath = GetLiveStatePath(config, date);
            if (!File.Exists(livePath)) return null;
            return JsonSerializer.Deserialize<TyperBlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
        }
        catch
        {
            return null;
        }
    }

    public static List<TyperBlockState> FindUnfinalizedPreviousLiveStates(AppConfig config, string currentDate, int currentBlockIndex)
    {
        var pending = new List<TyperBlockState>();
        try
        {
            if (!Directory.Exists(config.LogsFolder)) return pending;
            foreach (string dayDir in Directory.GetDirectories(config.LogsFolder))
            {
                string livePath = Path.Combine(dayDir, "day_live.json");
                if (!File.Exists(livePath)) continue;
                try
                {
                    var state = JsonSerializer.Deserialize<TyperBlockState>(File.ReadAllText(livePath, Encoding.UTF8), JsonOpts);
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

    public static TyperBlockReport BuildReport(TyperBlockState block)
    {
        var projects = block.Windows.Values
            .GroupBy(w => w.ProjectTag, StringComparer.OrdinalIgnoreCase)
            .Select(g => new ProjectTypingSummary
            {
                ProjectTag = g.Key,
                CharCount = g.Sum(x => x.CharCount),
                WordCount = g.Sum(x => x.WordCount),
                KeystrokeCount = g.Sum(x => x.KeystrokeCount),
                ShortcutCount = g.Sum(x => x.ShortcutCount)
            })
            .OrderByDescending(p => p.KeystrokeCount)
            .ToList();

        var topWindows = block.Windows.Values
            .OrderByDescending(w => w.KeystrokeCount)
            .Take(20)
            .ToList();

        var topShortcuts = block.ShortcutTotals
            .OrderByDescending(kv => kv.Value)
            .Take(25)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase);

        return new TyperBlockReport
        {
            Date = block.Date,
            BlockIndex = block.BlockIndex,
            BlockSlot = block.BlockSlot,
            BlockLabel = block.BlockLabel,
            LastUpdated = block.LastUpdated,
            IsFinalized = block.IsFinalized,
            TotalKeystrokes = block.TotalKeystrokes,
            TotalChars = block.TotalChars,
            TotalWords = block.TotalWords,
            TotalShortcuts = block.TotalShortcuts,
            Projects = projects,
            TopWindows = topWindows,
            TopShortcuts = topShortcuts,
            Sessions = block.Sessions.ToList()
        };
    }

    public static TyperBlockReport WriteBlockReportAndRebuildMarkdown(AppConfig config, TyperBlockState block, bool writeFinalJson)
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

    public static void RebuildDayMarkdown(AppConfig config, string date, TyperBlockReport? liveReport = null)
    {
        try
        {
            string dir = GetDayFolder(config, date);
            Directory.CreateDirectory(dir);

            var reportsBySlot = new Dictionary<int, TyperBlockReport>();
            foreach (int idx in new[] { 0, 1, 2, 3 })
            {
                string slot = BlockSlotHelper.GetBlockSlot(idx);
                string path = GetBlockReportPath(config, date, slot);
                if (File.Exists(path))
                {
                    try
                    {
                        var r = JsonSerializer.Deserialize<TyperBlockReport>(File.ReadAllText(path, Encoding.UTF8), JsonOpts);
                        if (r != null) reportsBySlot[idx] = r;
                    }
                    catch { }
                }
            }

            if (liveReport != null && liveReport.Date == date)
                reportsBySlot[liveReport.BlockIndex] = liveReport;

            var ordered = reportsBySlot.OrderBy(kv => kv.Key).Select(kv => kv.Value).ToList();

            var sb = new StringBuilder(4096);
            sb.AppendLine($"# Typer — Diário de Digitação & Atalhos `{date}`");
            sb.AppendLine();
            sb.AppendLine($"- **Atualizado em**: `{DateTime.Now:yyyy-MM-dd HH:mm:ss}`");
            sb.AppendLine($"- **Total do Dia**: `{ordered.Sum(r => r.TotalWords)} palavras` | `{ordered.Sum(r => r.TotalChars)} chars` | `{ordered.Sum(r => r.TotalKeystrokes)} teclas` | `{ordered.Sum(r => r.TotalShortcuts)} atalhos`");
            sb.AppendLine();

            foreach (var r in ordered)
            {
                string statusTag = r.IsFinalized ? "FINALIZADO" : "EM ANDAMENTO";
                sb.AppendLine("---");
                sb.AppendLine();
                sb.AppendLine($"## Bloco `{r.BlockSlot}` — {r.BlockLabel} [{statusTag}]");
                sb.AppendLine();
                sb.AppendLine($"- **Volume**: `{r.TotalWords} palavras` | `{r.TotalChars} chars` | `{r.TotalKeystrokes} teclas` | `{r.TotalShortcuts} atalhos`");
                sb.AppendLine();

                if (r.TopWindows.Count > 0)
                {
                    sb.AppendLine("### Onde Mais Digitou");
                    sb.AppendLine();
                    sb.AppendLine("| Processo | Janela | Projeto | Palavras | Teclas | Atalhos |");
                    sb.AppendLine("| :--- | :--- | :--- | ---: | ---: | ---: |");
                    foreach (var w in r.TopWindows.Take(10))
                    {
                        sb.AppendLine($"| `{EscapeMd(w.ProcessName)}` | {EscapeMd(w.Title)} | {EscapeMd(w.ProjectTag)} | {w.WordCount} | {w.KeystrokeCount} | {w.ShortcutCount} |");
                    }
                    sb.AppendLine();
                }

                if (r.TopShortcuts.Count > 0)
                {
                    string shortcutLine = string.Join(" · ", r.TopShortcuts.Take(12).Select(kv => $"`{kv.Key}` ({kv.Value}x)"));
                    sb.AppendLine($"- **Atalhos mais usados**: {shortcutLine}");
                    sb.AppendLine();
                }

                if (r.Sessions.Count > 0)
                {
                    sb.AppendLine("### Sessões de Digitação (Correlacionadas por Janela)");
                    sb.AppendLine();
                    foreach (var s in r.Sessions.TakeLast(30))
                    {
                        string scStr = s.Shortcuts.Count > 0
                            ? " | Atalhos: " + string.Join(", ", s.Shortcuts.OrderByDescending(k => k.Value).Take(5).Select(k => $"{k.Key}×{k.Value}"))
                            : string.Empty;
                        sb.AppendLine($"#### `{s.Start:HH:mm:ss}–{s.End:HH:mm:ss}` · [{EscapeMd(s.ProjectTag)}] `{EscapeMd(s.ProcessName)}` — {EscapeMd(s.Title)} *(~{s.EstimatedWpm} WPM | {s.WordCount} palavras{scStr})*");
                        if (!string.IsNullOrWhiteSpace(s.Text))
                        {
                            sb.AppendLine("```text");
                            sb.AppendLine(s.Text.TrimEnd());
                            sb.AppendLine("```");
                        }
                        sb.AppendLine();
                    }
                }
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
