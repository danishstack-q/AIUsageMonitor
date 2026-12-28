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

    public static string? FindOnPath(params string[] exeNames)
    {
        var pathVar = Environment.GetEnvironmentVariable("PATH");
        if (string.IsNullOrWhiteSpace(pathVar))
            return null;

        foreach (var dir in pathVar.Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries))
        {
            foreach (var exe in exeNames)
            {
                try
                {
                    var candidate = Path.Combine(dir.Trim(), exe);
                    if (File.Exists(candidate))
                        return candidate;
                }
                catch
                {
                    // Ignore invalid path entries
                }
            }
        }
        return null;
    }

    public static bool ExistsOnPath(params string[] exeNames) =>
        FindOnPath(exeNames) is not null;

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

    public static List<HourlyTokenBucket> Create24HourBuckets(DateTimeOffset now)
    {
        var localNow = now.ToLocalTime();
        var currentHour = new DateTimeOffset(
            localNow.Year, localNow.Month, localNow.Day, localNow.Hour, 0, 0, localNow.Offset);
        var buckets = new List<HourlyTokenBucket>(24);
        for (int i = 23; i >= 0; i--)
        {
            buckets.Add(new HourlyTokenBucket { HourStartLocal = currentHour.AddHours(-i), Tokens = 0 });
        }
        return buckets;
    }

    public static void AddTo24HourBuckets(
        long[] hourlyTotals,
        DateTimeOffset? timestampUtc,
        long tokens,
        DateTimeOffset currentHourLocal)
    {
        if (!timestampUtc.HasValue || tokens <= 0)
            return;

        var localTs = timestampUtc.Value.ToLocalTime();
        var tsHour = new DateTimeOffset(localTs.Year, localTs.Month, localTs.Day, localTs.Hour, 0, 0, localTs.Offset);
        int hoursAgo = (int)Math.Round((currentHourLocal - tsHour).TotalHours);
        if (hoursAgo >= 0 && hoursAgo < 24)
            hourlyTotals[23 - hoursAgo] += tokens;
    }

    public static void PopulateHourlyBuckets(ToolUsageReport report, long[] hourlyTotals, DateTimeOffset currentHourLocal)
    {
        report.HourlyBuckets24h.Clear();
        for (int i = 0; i < 24; i++)
        {
            report.HourlyBuckets24h.Add(new HourlyTokenBucket
            {
                HourStartLocal = currentHourLocal.AddHours(-(23 - i)),
                Tokens = hourlyTotals[i]
            });
        }
    }

    public static DateTimeOffset GetCurrentHourLocal(DateTimeOffset now)
    {
        var localNow = now.ToLocalTime();
        return new DateTimeOffset(localNow.Year, localNow.Month, localNow.Day, localNow.Hour, 0, 0, localNow.Offset);
    }

    public static (string Display, string Subtext) EstimateHoursLeft(
        IEnumerable<QuotaWindowInfo> windows,
        long lastHourTokens)
    {
        var list = windows.ToList();
        if (list.Count == 0)
        {
            return lastHourTokens > 0
                ? ("—", $"{FormatTokens(lastHourTokens)}/hr tokens")
                : ("—", "No live quota connected");
        }

        var utcNow = DateTimeOffset.UtcNow;
        double? bestHours = null;
        string? bestDesc = null;
        bool anyWindowEvaluated = false;

        foreach (var w in list)
        {
            if (w.WindowDurationHours <= 0 || !w.ResetsAtUtc.HasValue)
                continue;

            anyWindowEvaluated = true;
            double remainingUntilReset = Math.Max(0, (w.ResetsAtUtc.Value - utcNow).TotalHours);
            double elapsed = Math.Clamp(w.WindowDurationHours - remainingUntilReset, 0.05, w.WindowDurationHours);
            double usedPct = Math.Clamp(100.0 - w.PercentLeft, 0, 100);
            if (usedPct <= 0.05)
                continue;

            double ratePerHour = usedPct / elapsed;
            double hoursLeft = w.PercentLeft / ratePerHour;
            if (!bestHours.HasValue || hoursLeft < bestHours.Value)
            {
                bestHours = hoursLeft;
                string tag = w.IsSessionWindow ? "5h" : (w.IsWeeklyWindow ? "7d" : "quota");
                bestDesc = ratePerHour >= 1.0
                    ? $"At {ratePerHour:0.#}%/hr ({tag})"
                    : $"At {ratePerHour:0.##}%/hr ({tag})";
            }
        }

        if (bestHours.HasValue && bestDesc is not null)
        {
            string formatted = bestHours.Value >= 999.5
                ? "999+ hrs"
                : bestHours.Value < 1.0
                    ? $"{Math.Max(1, (int)Math.Round(bestHours.Value * 60))} min"
                    : bestHours.Value >= 100.0
                        ? $"~{bestHours.Value:0} hrs"
                        : $"~{bestHours.Value:0.#} hrs";
            return (formatted, bestDesc);
        }

        if (anyWindowEvaluated)
        {
            return ("Idle", lastHourTokens > 0
                ? $"0%/hr · {FormatTokens(lastHourTokens)}/hr tok"
                : "0%/hr burn (100% left)");
        }

        return ("—", lastHourTokens > 0
            ? $"{FormatTokens(lastHourTokens)}/hr tokens"
            : "Connect quota for ETA");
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

public sealed class UsageScanAccumulator
{
    private readonly ToolKind _tool;
    private readonly string _toolName;
    private readonly TimeRange _range;
    private readonly DateTimeOffset _nowUtc;
    private readonly DateTimeOffset _fiveHoursAgoUtc;
    private readonly DateTimeOffset _oneHourAgoUtc;
    private readonly DateTimeOffset _sevenDaysAgoLocal;
    private readonly DateTimeOffset _twentyFourHoursAgoUtc;
    private readonly DateTimeOffset _currentHourLocal;
    private readonly long[] _hourlyTotals = new long[24];
    private readonly Dictionary<string, (DateTimeOffset LatestTs, long Tokens)> _recentSessions = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, ModelUsageRecord> ModelMap { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, ModelUsageRecord> WeeklyModelMap { get; } = new(StringComparer.OrdinalIgnoreCase);
    public HashSet<string> ActiveSessions { get; } = new(StringComparer.OrdinalIgnoreCase);

    public long SessionTokens5h { get; private set; }
    public long WeekTokens { get; private set; }
    public long LastHourTokens { get; private set; }

    public UsageScanAccumulator(ToolKind tool, string toolName, TimeRange range, DateTimeOffset now)
    {
        _tool = tool;
        _toolName = toolName;
        _range = range;
        _nowUtc = now.ToUniversalTime();
        _fiveHoursAgoUtc = _nowUtc.AddHours(-5);
        _oneHourAgoUtc = _nowUtc.AddHours(-1);
        _twentyFourHoursAgoUtc = _nowUtc.AddHours(-24);
        _sevenDaysAgoLocal = now.ToLocalTime().AddDays(-7);
        _currentHourLocal = UsageHelpers.GetCurrentHourLocal(now);
    }

    public bool RecordTurn(
        DateTimeOffset? timestampUtc,
        string model,
        string sessionKey,
        long freshIn,
        long cached,
        long output,
        long reasoning = 0)
    {
        long turnTotal = freshIn + cached + output;
        if (turnTotal <= 0)
            return false;

        if (timestampUtc.HasValue)
        {
            var utc = timestampUtc.Value.ToUniversalTime();
            var local = utc.ToLocalTime();

            if (utc >= _fiveHoursAgoUtc)
                SessionTokens5h += turnTotal;

            if (utc >= _oneHourAgoUtc)
                LastHourTokens += turnTotal;

            if (utc >= _twentyFourHoursAgoUtc)
            {
                if (_recentSessions.TryGetValue(sessionKey, out var prev))
                {
                    var latest = utc > prev.LatestTs ? utc : prev.LatestTs;
                    _recentSessions[sessionKey] = (latest, prev.Tokens + turnTotal);
                }
                else
                {
                    _recentSessions[sessionKey] = (utc, turnTotal);
                }
            }

            if (local >= _sevenDaysAgoLocal)
            {
                WeekTokens += turnTotal;
                AddModel(WeeklyModelMap, model, freshIn, cached, output, reasoning);
            }

            UsageHelpers.AddTo24HourBuckets(_hourlyTotals, utc, turnTotal, _currentHourLocal);
        }

        if (!UsageHelpers.IsInRange(timestampUtc, _range, _nowUtc))
            return false;

        ActiveSessions.Add(sessionKey);
        AddModel(ModelMap, model, freshIn, cached, output, reasoning);
        return true;
    }

    public void ApplyTo(ToolUsageReport report)
    {
        report.SessionTokens = SessionTokens5h;
        report.WeekTokens = WeekTokens;
        report.LastHourTokens = LastHourTokens;
        report.LatestConversationTokens = _recentSessions.Count > 0
            ? _recentSessions.Values.OrderByDescending(v => v.LatestTs).First().Tokens
            : 0;
        report.SessionCount = ActiveSessions.Count;

        report.WeeklyModels.Clear();
        report.WeeklyModels.AddRange(
            WeeklyModelMap.Values
                .Where(m => m.TotalTokens > 0 || m.Turns > 0)
                .OrderByDescending(m => m.TotalTokens)
                .ThenByDescending(m => m.Turns));

        UsageHelpers.PopulateHourlyBuckets(report, _hourlyTotals, _currentHourLocal);
        UsageHelpers.FinalizeReport(report, ModelMap, _range);
    }

    private void AddModel(
        Dictionary<string, ModelUsageRecord> map,
        string model,
        long freshIn,
        long cached,
        long output,
        long reasoning)
    {
        if (!map.TryGetValue(model, out var rec))
        {
            rec = new ModelUsageRecord
            {
                Tool = _tool,
                ToolName = _toolName,
                Model = model
            };
            map[model] = rec;
        }

        rec.Turns++;
        rec.FreshInputTokens += freshIn;
        rec.CachedTokens += cached;
        rec.OutputTokens += output;
        rec.ReasoningTokens += reasoning;
    }
}
