using System.Diagnostics;
using System.IO;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public static class UsageHelpers
{
    public static bool IsInRange(DateTimeOffset? timestampUtc, TimeRange range, DateTimeOffset now)
    {
        if (range == TimeRange.AllTime)
            return true;

        if (timestampUtc is null)
            return false;

        var localTime = timestampUtc.Value.ToLocalTime();
        var localNow = now.ToLocalTime();

        return range switch
        {
            TimeRange.Today => localTime.Date == localNow.Date,
            TimeRange.SevenDays => localTime >= localNow.AddDays(-7),
            TimeRange.ThirtyDays => localTime >= localNow.AddDays(-30),
            _ => true
        };
    }

    public static DateTimeOffset? ParseTimestamp(JsonElement el, params string[] propertyNames)
    {
        foreach (var name in propertyNames)
        {
            if (!el.TryGetProperty(name, out var prop))
                continue;

            if (prop.ValueKind == JsonValueKind.String)
            {
                var str = prop.GetString();
                if (!string.IsNullOrWhiteSpace(str) &&
                    DateTimeOffset.TryParse(str, out var dto))
                {
                    return dto.ToUniversalTime();
                }
            }
            else if (prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var num))
            {
                // Heuristic: > 10^12 is milliseconds, otherwise seconds.
                return num > 1_000_000_000_000L
                    ? DateTimeOffset.FromUnixTimeMilliseconds(num)
                    : DateTimeOffset.FromUnixTimeSeconds(num);
            }
        }
        return null;
    }

    public static long GetInt64(JsonElement el, string propertyName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propertyName, out var prop))
            return 0;

        if (prop.ValueKind == JsonValueKind.Number)
        {
            if (prop.TryGetInt64(out var val)) return val;
            if (prop.TryGetDouble(out var d)) return (long)d;
        }
        return 0;
    }

    public static string? GetString(JsonElement el, string propertyName)
    {
        if (el.ValueKind != JsonValueKind.Object || !el.TryGetProperty(propertyName, out var prop))
            return null;

        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }

    public static IEnumerable<string> ReadLinesShared(string path)
    {
        using var fs = new FileStream(
            path,
            FileMode.Open,
            FileAccess.Read,
            FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(fs);
        while (reader.ReadLine() is { } line)
        {
            if (!string.IsNullOrWhiteSpace(line))
                yield return line;
        }
    }

    public static IEnumerable<string> EnumerateFilesSafe(string root, string pattern)
    {
        if (!Directory.Exists(root))
            yield break;

        var pending = new Stack<string>();
        pending.Push(root);

        while (pending.Count > 0)
        {
            var dir = pending.Pop();
            IEnumerable<string> files;
            try
            {
                files = Directory.EnumerateFiles(dir, pattern);
            }
            catch
            {
                continue;
            }

            foreach (var file in files)
                yield return file;

            IEnumerable<string> subdirs;
            try
            {
                subdirs = Directory.EnumerateDirectories(dir);
            }
            catch
            {
                continue;
            }

            foreach (var sub in subdirs)
                pending.Push(sub);
        }
    }

    public static bool IsAnyProcessRunning(params string[] processNames)
    {
        try
        {
            var running = Process.GetProcesses();
            var targets = new HashSet<string>(processNames, StringComparer.OrdinalIgnoreCase);
            foreach (var proc in running)
            {
                try
                {
                    if (targets.Contains(proc.ProcessName))
                        return true;
                }
                catch
                {
                    // Ignore protected processes
                }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch
        {
            // Ignore process enumeration issues
        }
        return false;
    }

    public static bool ExistsOnPath(params string[] exeNames)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVar))
            return false;

        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var exe in exeNames)
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(candidate))
                        return true;
                }
                catch
                {
                    // Ignore invalid path entries
                }
            }
        }
        return false;
    }

    public static string FormatTokens(long tokens)
    {
        if (tokens >= 1_000_000_000)
            return $"{tokens / 1_000_000_000.0:0.##}B";
        if (tokens >= 1_000_000)
            return $"{tokens / 1_000_000.0:0.##}M";
        if (tokens >= 1_000)
            return $"{tokens / 1_000.0:0.#}K";
        return tokens.ToString("N0");
    }

    public static string FormatRelativeTime(DateTimeOffset? utcTime)
    {
        if (utcTime is null)
            return "Never";

        var diff = DateTimeOffset.UtcNow - utcTime.Value;
        if (diff.TotalSeconds < 60)
            return "Just now";
        if (diff.TotalMinutes < 60)
            return $"{(int)diff.TotalMinutes}m ago";
        if (diff.TotalHours < 24)
            return $"{(int)diff.TotalHours}h ago";
        if (diff.TotalDays < 30)
            return $"{(int)diff.TotalDays}d ago";
        return utcTime.Value.ToLocalTime().ToString("MMM d, yyyy");
    }

    public static string? FormatResetCountdown(DateTimeOffset? resetUtc)
    {
        if (!resetUtc.HasValue)
            return null;

        var diff = resetUtc.Value - DateTimeOffset.UtcNow;
        if (diff.TotalMinutes <= 0)
            return null;

        if (diff.TotalHours >= 24)
            return $"Resets in {(int)diff.TotalDays}d {diff.Hours}h";
        if (diff.TotalHours >= 1)
            return $"Resets in {(int)diff.TotalHours}h {diff.Minutes}m";
        return $"Resets in {Math.Max(1, (int)Math.Ceiling(diff.TotalMinutes))}m";
    }

    public static string CompactPath(string? path)
    {
        if (string.IsNullOrWhiteSpace(path))
            return "";

        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        if (!string.IsNullOrEmpty(home) &&
            path.StartsWith(home, StringComparison.OrdinalIgnoreCase))
        {
            return "~" + path[home.Length..];
        }
        return path;
    }

    public static void FinalizeReport(ToolUsageReport report, Dictionary<string, ModelUsageRecord> modelMap, TimeRange range)
    {
        report.Models.Clear();
        report.Models.AddRange(
            modelMap.Values
                .Where(m => m.TotalTokens > 0 || m.Turns > 0)
                .OrderByDescending(m => m.TotalTokens)
                .ThenByDescending(m => m.Turns));

        report.FreshInputTokens = report.Models.Sum(m => m.FreshInputTokens);
        report.CachedTokens = report.Models.Sum(m => m.CachedTokens);
        report.OutputTokens = report.Models.Sum(m => m.OutputTokens);
        report.ReasoningTokens = report.Models.Sum(m => m.ReasoningTokens);
        report.TurnCount = report.Models.Sum(m => m.Turns);

        var top = report.Models.FirstOrDefault();
        report.TopModel = top is not null ? top.Model : "—";

        bool recentlyActive = report.LastActivityUtc.HasValue &&
                              (DateTimeOffset.UtcNow - report.LastActivityUtc.Value).TotalMinutes <= 5;
        report.IsActiveNow = report.IsActiveNow || recentlyActive;

        if (report.IsActiveNow)
            report.StatusText = "Active";
        else if (report.HasUsageData || report.TotalTokens > 0)
            report.StatusText = "Detected";
        else if (report.IsInstalled)
            report.StatusText = "Installed";
        else
            report.StatusText = "Not Found";

        if (report.TotalTokens == 0 && report.HasUsageData && string.IsNullOrEmpty(report.Note))
        {
            report.Note = range == TimeRange.AllTime
                ? "Logs found, but no token usage recorded."
                : "No usage in selected timeframe.";
        }
    }
}
