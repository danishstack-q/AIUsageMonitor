using System.Text.RegularExpressions;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed record ClaudeWebParseResult(
    bool NeedsLogin,
    string StatusMessage,
    List<QuotaWindowInfo> Windows);

public static partial class ClaudeWebUsageParser
{
    public static ClaudeWebParseResult Parse(string? pageText)
    {
        if (string.IsNullOrWhiteSpace(pageText))
            return new ClaudeWebParseResult(false, "Loading claude.ai/settings/usage...", new());

        var lines = pageText
            .Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();

        var joinedLower = pageText.ToLowerInvariant();
        bool looksLikeAuthGate =
            joinedLower.Contains("continue with google") ||
            joinedLower.Contains("continue with email") ||
            joinedLower.Contains("verify you are human") ||
            joinedLower.Contains("log in") && !joinedLower.Contains("resets");

        var windows = new List<QuotaWindowInfo>();
        var seenLabels = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        for (int i = 0; i < lines.Count; i++)
        {
            var label = MatchKnownSectionLabel(lines[i]);
            if (label is null || seenLabels.Contains(label))
                continue;

            double? pctLeft = null;
            string? resetText = null;

            // Inspect up to 5 lines following the section heading for % and reset time
            int limit = Math.Min(lines.Count - 1, i + 5);
            for (int j = i; j <= limit; j++)
            {
                // Stop if we hit another known section heading
                if (j > i && MatchKnownSectionLabel(lines[j]) is not null)
                    break;

                var line = lines[j];
                if (resetText is null && line.Contains("reset", StringComparison.OrdinalIgnoreCase))
                    resetText = line;

                if (pctLeft is null)
                    pctLeft = TryExtractPercentLeft(line);
            }

            if (pctLeft.HasValue)
            {
                seenLabels.Add(label);
                windows.Add(new QuotaWindowInfo
                {
                    Label = label,
                    PercentLeft = Math.Clamp(pctLeft.Value, 0, 100),
                    ResetText = resetText
                });
            }
        }

        if (windows.Count > 0)
        {
            return new ClaudeWebParseResult(
                false,
                $"Synced from Claude Browser at {DateTimeOffset.Now:h:mm tt}",
                windows);
        }

        if (looksLikeAuthGate)
        {
            return new ClaudeWebParseResult(
                true,
                "Sign in on the 'Claude Browser' tab once to display live % limits left.",
                new());
        }

        return new ClaudeWebParseResult(
            false,
            "Waiting for usage percentages on claude.ai/settings/usage (open 'Claude Browser' tab to check).",
            new());
    }

    private static string? MatchKnownSectionLabel(string line)
    {
        var lower = line.ToLowerInvariant().Trim();
        if (lower.Length > 48)
            return null;

        if (lower.Contains("current session") || lower.Contains("5-hour") || lower == "session")
            return "Current Session (5h)";
        if (lower.Contains("all models"))
            return "Weekly (All Models)";
        if (lower.Contains("sonnet"))
            return "Weekly (Sonnet)";
        if (lower.Contains("opus"))
            return "Weekly (Opus)";
        if (lower.Contains("weekly limit") || lower == "weekly")
            return "Weekly Limit";

        return null;
    }

    private static double? TryExtractPercentLeft(string line)
    {
        var m = PercentRegex().Match(line);
        if (!m.Success || !double.TryParse(m.Groups[1].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var val))
            return null;

        var lower = line.ToLowerInvariant();
        if (lower.Contains("left") || lower.Contains("remaining"))
            return val;

        // Default on claude.ai/settings/usage is "X% used" -> convert to % left
        return 100.0 - val;
    }

    [GeneratedRegex(@"(\d+(?:\.\d+)?)\s*%")]
    private static partial Regex PercentRegex();
}
