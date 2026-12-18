using System.IO;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed class ClaudeUsageDetector
{
    public ToolUsageReport Detect(TimeRange range, DateTimeOffset now)
    {
        var report = new ToolUsageReport
        {
            Tool = ToolKind.Claude,
            DisplayName = "Claude",
            AccentColorHex = "#D97757",
            WebUsageUrl = "internal://claude-browser",
            QuotaStatusMessage = "Sign in on the 'Claude Browser' tab once to display live % limits left (auto-updates every 5m)."
        };

        var modelMap = new Dictionary<string, ModelUsageRecord>(StringComparer.OrdinalIgnoreCase);

        var configDir = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR");
        if (string.IsNullOrWhiteSpace(configDir) || !Directory.Exists(configDir))
        {
            var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            configDir = Path.Combine(userHome, ".claude");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);

        bool hasConfigDir = Directory.Exists(configDir);
        bool hasDesktopDir =
            Directory.Exists(Path.Combine(localAppData, "Claude")) ||
            Directory.Exists(Path.Combine(roamingAppData, "Claude"));
        bool hasCli =
            UsageHelpers.ExistsOnPath("claude.exe", "claude.cmd", "claude") ||
            File.Exists(Path.Combine(roamingAppData, "npm", "claude.cmd")) ||
            Directory.Exists(Path.Combine(localAppData, "Programs", "claude"));

        report.IsInstalled = hasConfigDir || hasDesktopDir || hasCli;
        report.IsActiveNow = UsageHelpers.IsAnyProcessRunning("claude", "claude-code", "Claude");

        if (hasConfigDir)
            report.SourcePath = configDir;
        else if (hasDesktopDir)
            report.SourcePath = Directory.Exists(Path.Combine(localAppData, "Claude"))
                ? Path.Combine(localAppData, "Claude")
                : Path.Combine(roamingAppData, "Claude");

        var projectsDir = Path.Combine(configDir, "projects");
        var jsonlFiles = Directory.Exists(projectsDir)
            ? UsageHelpers.EnumerateFilesSafe(projectsDir, "*.jsonl").ToList()
            : new List<string>();

        int readableFiles = 0;
        var activeSessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in jsonlFiles)
        {
            try
            {
                // Deduplicate streaming chunks within a single JSONL file by message.id or requestId.
                var messageEntries = new Dictionary<string, (DateTimeOffset? Ts, string Model, long FreshIn, long Cached, long Out, string Session)>(StringComparer.Ordinal);
                int lineIndex = 0;

                foreach (var line in UsageHelpers.ReadLinesShared(file))
                {
                    lineIndex++;
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;
                        var ts = UsageHelpers.ParseTimestamp(root, "timestamp", "createdAt", "created_at");
                        if (ts.HasValue && (!report.LastActivityUtc.HasValue || ts > report.LastActivityUtc))
                            report.LastActivityUtc = ts;

                        if (!root.TryGetProperty("message", out var msg) || msg.ValueKind != JsonValueKind.Object)
                            continue;

                        if (!msg.TryGetProperty("usage", out var usage) || usage.ValueKind != JsonValueKind.Object)
                            continue;

                        long freshIn = UsageHelpers.GetInt64(usage, "input_tokens");
                        long cacheCreate = UsageHelpers.GetInt64(usage, "cache_creation_input_tokens");
                        long cacheRead = UsageHelpers.GetInt64(usage, "cache_read_input_tokens");
                        long output = UsageHelpers.GetInt64(usage, "output_tokens");
                        long cached = cacheCreate + cacheRead;

                        if (freshIn == 0 && cached == 0 && output == 0)
                            continue;

                        var model = UsageHelpers.GetString(msg, "model") ?? "claude-unknown";
                        var msgId = UsageHelpers.GetString(msg, "id")
                            ?? UsageHelpers.GetString(root, "requestId")
                            ?? $"line-{lineIndex}";
                        var sessionId = UsageHelpers.GetString(root, "sessionId") ?? file;

                        if (messageEntries.TryGetValue(msgId, out var existing))
                        {
                            // Keep whichever chunk has higher output/total tokens.
                            long existingTotal = existing.FreshIn + existing.Cached + existing.Out;
                            long currentTotal = freshIn + cached + output;
                            if (currentTotal >= existingTotal)
                            {
                                messageEntries[msgId] = (ts ?? existing.Ts, model, freshIn, cached, output, sessionId);
                            }
                        }
                        else
                        {
                            messageEntries[msgId] = (ts, model, freshIn, cached, output, sessionId);
                        }
                    }
                    catch (JsonException)
                    {
                        // Skip malformed or partial line
                    }
                }

                readableFiles++;
                foreach (var entry in messageEntries.Values)
                {
                    if (!UsageHelpers.IsInRange(entry.Ts, range, now))
                        continue;

                    activeSessions.Add(entry.Session);
                    if (!modelMap.TryGetValue(entry.Model, out var rec))
                    {
                        rec = new ModelUsageRecord
                        {
                            Tool = ToolKind.Claude,
                            ToolName = "Claude",
                            Model = entry.Model
                        };
                        modelMap[entry.Model] = rec;
                    }

                    rec.Turns++;
                    rec.FreshInputTokens += entry.FreshIn;
                    rec.CachedTokens += entry.Cached;
                    rec.OutputTokens += entry.Out;
                }
            }
            catch
            {
                // Ignore unreadable files
            }
        }

        // Check credentials/subscription hint (safe non-secret metadata only)
        var credsPath = Path.Combine(configDir, ".credentials.json");
        if (File.Exists(credsPath))
        {
            report.SubStatusText = TryReadSubscriptionType(credsPath);
        }

        // Fallback to stats-cache.json if no project JSONL usage was parsed
        var statsCachePath = Path.Combine(configDir, "stats-cache.json");
        if (modelMap.Count == 0 && File.Exists(statsCachePath))
        {
            TryReadStatsCache(statsCachePath, range, now, report, modelMap);
        }

        report.HasUsageData = jsonlFiles.Count > 0 || File.Exists(statsCachePath);
        report.SessionCount = activeSessions.Count;

        if (jsonlFiles.Count > 0)
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(projectsDir)} ({readableFiles}/{jsonlFiles.Count} logs)";
            if (readableFiles == 0)
                report.Note = "Log files exist but could not be read.";
        }
        else if (File.Exists(statsCachePath))
        {
            report.SourceSummary = UsageHelpers.CompactPath(statsCachePath);
        }
        else if (report.IsInstalled)
        {
            report.SourceSummary = UsageHelpers.CompactPath(report.SourcePath ?? configDir);
            report.Note = "Claude detected, no local CLI session logs yet.";
        }
        else
        {
            report.SourceSummary = $"Checked {UsageHelpers.CompactPath(configDir)}";
        }

        UsageHelpers.FinalizeReport(report, modelMap, range);
        return report;
    }

    private static string? TryReadSubscriptionType(string credsPath)
    {
        try
        {
            using var fs = new FileStream(credsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(fs);
            if (doc.RootElement.TryGetProperty("claudeAiOauth", out var oauth) &&
                oauth.ValueKind == JsonValueKind.Object)
            {
                var sub = UsageHelpers.GetString(oauth, "subscriptionType");
                if (!string.IsNullOrWhiteSpace(sub))
                    return $"Plan: {sub}";
            }
        }
        catch
        {
            // Ignore unreadable credentials
        }
        return null;
    }

    private static void TryReadStatsCache(
        string statsPath,
        TimeRange range,
        DateTimeOffset now,
        ToolUsageReport report,
        Dictionary<string, ModelUsageRecord> modelMap)
    {
        try
        {
            using var fs = new FileStream(statsPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var doc = JsonDocument.Parse(fs);
            var root = doc.RootElement;

            if (range == TimeRange.AllTime &&
                root.TryGetProperty("modelUsage", out var modelUsage) &&
                modelUsage.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in modelUsage.EnumerateObject())
                {
                    var val = prop.Value;
                    var rec = new ModelUsageRecord
                    {
                        Tool = ToolKind.Claude,
                        ToolName = "Claude",
                        Model = prop.Name,
                        FreshInputTokens = UsageHelpers.GetInt64(val, "inputTokens"),
                        CachedTokens = UsageHelpers.GetInt64(val, "cacheReadInputTokens") +
                                       UsageHelpers.GetInt64(val, "cacheCreationInputTokens"),
                        OutputTokens = UsageHelpers.GetInt64(val, "outputTokens")
                    };
                    modelMap[prop.Name] = rec;
                }
            }
            else if (root.TryGetProperty("dailyModelTokens", out var daily) &&
                     daily.ValueKind == JsonValueKind.Array)
            {
                foreach (var day in daily.EnumerateArray())
                {
                    var ts = UsageHelpers.ParseTimestamp(day, "date");
                    if (!UsageHelpers.IsInRange(ts, range, now))
                        continue;

                    if (day.TryGetProperty("tokensByModel", out var byModel) &&
                        byModel.ValueKind == JsonValueKind.Object)
                    {
                        foreach (var m in byModel.EnumerateObject())
                        {
                            long tok = m.Value.ValueKind == JsonValueKind.Number ? m.Value.GetInt64() : 0;
                            if (!modelMap.TryGetValue(m.Name, out var rec))
                            {
                                rec = new ModelUsageRecord
                                {
                                    Tool = ToolKind.Claude,
                                    ToolName = "Claude",
                                    Model = m.Name
                                };
                                modelMap[m.Name] = rec;
                            }
                            rec.FreshInputTokens += tok;
                        }
                    }
                }
            }

            if (root.TryGetProperty("totalSessions", out var sessions) &&
                sessions.ValueKind == JsonValueKind.Number &&
                range == TimeRange.AllTime)
            {
                report.SessionCount = sessions.GetInt32();
            }
        }
        catch
        {
            // Ignore malformed stats-cache
        }
    }
}
