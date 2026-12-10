using System.Text.RegularExpressions;

namespace Seer.Tracking;

public static partial class TitleNormalizer
{
    [GeneratedRegex(@"^\(\d+\+?\)\s*")]
    private static partial Regex LeadingBadgeRegex();

    [GeneratedRegex(@"^[●•\*]\s+")]
    private static partial Regex LeadingDotRegex();

    [GeneratedRegex(@"\s{2,}")]
    private static partial Regex MultiSpaceRegex();

    public static string NormalizeTitle(string rawTitle, string processName, AppConfig config, bool privateMode)
    {
        if (privateMode)
            return "[Private Mode]";

        string title = rawTitle.Trim();
        if (string.IsNullOrEmpty(title))
            return $"({processName})";

        foreach (string kw in config.PrivateTitleKeywords)
        {
            if (!string.IsNullOrWhiteSpace(kw) &&
                title.Contains(kw, StringComparison.OrdinalIgnoreCase))
            {
                return $"[Private: {processName}]";
            }
        }

        title = LeadingBadgeRegex().Replace(title, string.Empty);
        title = LeadingDotRegex().Replace(title, string.Empty);
        title = MultiSpaceRegex().Replace(title, " ").Trim();

        if (title.Length > 140)
            title = title[..137] + "...";

        return string.IsNullOrEmpty(title) ? $"({processName})" : title;
    }

    public static string ClassifyProject(string processName, string title, AppConfig config)
    {
        foreach (var rule in config.ProjectRules)
        {
            if (string.IsNullOrWhiteSpace(rule.Tag))
                continue;

            bool matched = false;
            if (rule.Keywords is { Count: > 0 })
            {
                foreach (string kw in rule.Keywords)
                {
                    if (!string.IsNullOrWhiteSpace(kw) &&
                        (title.Contains(kw, StringComparison.OrdinalIgnoreCase) ||
                         processName.Contains(kw, StringComparison.OrdinalIgnoreCase)))
                    {
                        matched = true;
                        break;
                    }
                }
            }

            if (!matched && rule.Processes is { Count: > 0 })
            {
                foreach (string proc in rule.Processes)
                {
                    if (!string.IsNullOrWhiteSpace(proc) &&
                        processName.Equals(proc, StringComparison.OrdinalIgnoreCase))
                    {
                        matched = true;
                        break;
                    }
                }
            }

            if (matched)
                return rule.Tag;
        }

        return "Other";
    }

    public static string BuildWindowKey(string processName, string normalizedTitle)
        => $"{processName.ToLowerInvariant()}|{normalizedTitle}";
}
