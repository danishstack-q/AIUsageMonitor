using System.IO;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed class CodexUsageDetector
{
    public ToolUsageReport Detect(TimeRange range, DateTimeOffset now)
    {
        var report = new ToolUsageReport
        {
            Tool = ToolKind.Codex,
            DisplayName = "Codex",
            AccentColorHex = "#10B981"
        };

        var modelMap = new Dictionary<string, ModelUsageRecord>(StringComparer.OrdinalIgnoreCase);

        var codexHome = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(codexHome) || !Directory.Exists(codexHome))
        {
            var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            codexHome = Path.Combine(userHome, ".codex");
        }

        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var roamingAppData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var vsCodeExtDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".vscode", "extensions");

        bool hasCodexHome = Directory.Exists(codexHome);
        bool hasVsCodeCodex = false;
        if (Directory.Exists(vsCodeExtDir))
        {
            try
            {
                hasVsCodeCodex = Directory.EnumerateDirectories(vsCodeExtDir, "*codex*").Any() ||
                                 Directory.EnumerateDirectories(vsCodeExtDir, "openai.chatgpt*").Any();
            }
            catch
            {
                // Ignore
            }
        }

        bool hasCli =
            UsageHelpers.ExistsOnPath("codex.exe", "codex.cmd", "codex") ||
            File.Exists(Path.Combine(roamingAppData, "npm", "codex.cmd")) ||
            Directory.Exists(Path.Combine(localAppData, "codex")) ||
            Directory.Exists(Path.Combine(roamingAppData, "codex"));

        report.IsInstalled = hasCodexHome || hasVsCodeCodex || hasCli;
        report.IsActiveNow = UsageHelpers.IsAnyProcessRunning("codex", "Codex");

        if (hasCodexHome)
            report.SourcePath = codexHome;

        var sessionFiles = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var sub in new[] { "sessions", "archived_sessions" })
        {
            var dir = Path.Combine(codexHome, sub);
            if (Directory.Exists(dir))
            {
                foreach (var f in UsageHelpers.EnumerateFilesSafe(dir, "*.jsonl"))
                    sessionFiles.Add(f);
            }
        }

        int readableFiles = 0;
        var activeSessions = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        DateTimeOffset? latestRateLimitTs = null;
        string? latestRateSummary = null;
        var latestQuotaWindows = new List<QuotaWindowInfo>();

        foreach (var file in sessionFiles)
        {
            try
            {
                string currentModel = "codex";
                long prevTotIn = 0;
                long prevTotCached = 0;
                long prevTotOut = 0;
                long prevTotReason = 0;
                long prevTotAll = 0;
                bool anyInRange = false;

                foreach (var line in UsageHelpers.ReadLinesShared(file))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;

                        var ts = UsageHelpers.ParseTimestamp(root, "timestamp", "created_at", "createdAt");
                        if (ts.HasValue && (!report.LastActivityUtc.HasValue || ts > report.LastActivityUtc))
                            report.LastActivityUtc = ts;

                        var rootType = UsageHelpers.GetString(root, "type");
                        root.TryGetProperty("payload", out var payload);

                        // Track current model from session_meta or turn_context
                        if (payload.ValueKind == JsonValueKind.Object)
                        {
                            var m = UsageHelpers.GetString(payload, "model")
                                 ?? UsageHelpers.GetString(root, "model");
                            if (!string.IsNullOrWhiteSpace(m))
                                currentModel = m;
                        }

                        if (string.Equals(rootType, "event_msg", StringComparison.OrdinalIgnoreCase) &&
                            payload.ValueKind == JsonValueKind.Object &&
                            string.Equals(UsageHelpers.GetString(payload, "type"), "token_count", StringComparison.OrdinalIgnoreCase))
                        {
                            // Extract optional rate limit / plan metadata
                            if (payload.TryGetProperty("rate_limits", out var rl) && rl.ValueKind == JsonValueKind.Object)
                            {
                                var rateSummary = FormatCodexRateLimits(rl);
                                if (!latestRateLimitTs.HasValue || (ts.HasValue && ts >= latestRateLimitTs))
                                {
                                    latestRateLimitTs = ts ?? DateTimeOffset.UtcNow;
                                    latestRateSummary = rateSummary;
                                    latestQuotaWindows = ExtractCodexQuotaWindows(rl);
                                }
                            }

                            if (!payload.TryGetProperty("info", out var info) || info.ValueKind != JsonValueKind.Object)
                                continue;

                            long deltaIn = 0;
                            long deltaCached = 0;
                            long deltaOut = 0;
                            long deltaReason = 0;

                            if (info.TryGetProperty("total_token_usage", out var tot) && tot.ValueKind == JsonValueKind.Object)
                            {
                                long totIn = UsageHelpers.GetInt64(tot, "input_tokens");
                                long totCached = UsageHelpers.GetInt64(tot, "cached_input_tokens");
                                long totOut = UsageHelpers.GetInt64(tot, "output_tokens");
                                long totReason = UsageHelpers.GetInt64(tot, "reasoning_output_tokens");
                                long totAll = UsageHelpers.GetInt64(tot, "total_tokens");
                                if (totAll == 0) totAll = totIn + totOut;

                                // Skip duplicate snapshots where cumulative usage didn't advance
                                if (totAll <= prevTotAll && totIn <= prevTotIn && totOut <= prevTotOut)
                                    continue;

                                deltaIn = Math.Max(0, totIn - prevTotIn);
                                deltaCached = Math.Max(0, totCached - prevTotCached);
                                deltaOut = Math.Max(0, totOut - prevTotOut);
                                deltaReason = Math.Max(0, totReason - prevTotReason);

                                prevTotIn = Math.Max(prevTotIn, totIn);
                                prevTotCached = Math.Max(prevTotCached, totCached);
                                prevTotOut = Math.Max(prevTotOut, totOut);
                                prevTotReason = Math.Max(prevTotReason, totReason);
                                prevTotAll = Math.Max(prevTotAll, totAll);
                            }
                            else if (info.TryGetProperty("last_token_usage", out var last) && last.ValueKind == JsonValueKind.Object)
                            {
                                deltaIn = UsageHelpers.GetInt64(last, "input_tokens");
                                deltaCached = UsageHelpers.GetInt64(last, "cached_input_tokens");
                                deltaOut = UsageHelpers.GetInt64(last, "output_tokens");
                                deltaReason = UsageHelpers.GetInt64(last, "reasoning_output_tokens");
                            }

                            if (deltaIn == 0 && deltaCached == 0 && deltaOut == 0)
                                continue;

                            if (!UsageHelpers.IsInRange(ts, range, now))
                                continue;

                            anyInRange = true;
                            // OpenAI input_tokens includes cached_input_tokens
                            long freshIn = Math.Max(0, deltaIn - deltaCached);
                            AddModelTurn(modelMap, currentModel, freshIn, deltaCached, deltaOut, deltaReason);
                        }
                        else if (string.Equals(rootType, "turn.completed", StringComparison.OrdinalIgnoreCase))
                        {
                            JsonElement usageEl = default;
                            if (payload.ValueKind == JsonValueKind.Object &&
                                payload.TryGetProperty("usage", out var pUsage) &&
                                pUsage.ValueKind == JsonValueKind.Object)
                            {
                                usageEl = pUsage;
                            }
                            else if (root.TryGetProperty("usage", out var rUsage) &&
                                     rUsage.ValueKind == JsonValueKind.Object)
                            {
                                usageEl = rUsage;
                            }

                            if (usageEl.ValueKind == JsonValueKind.Object)
                            {
                                long inTok = UsageHelpers.GetInt64(usageEl, "input_tokens");
                                long cached = UsageHelpers.GetInt64(usageEl, "cached_tokens");
                                if (cached == 0)
                                    cached = UsageHelpers.GetInt64(usageEl, "cached_input_tokens");
                                long outTok = UsageHelpers.GetInt64(usageEl, "output_tokens");
                                long reason = UsageHelpers.GetInt64(usageEl, "reasoning_tokens");
                                if (reason == 0)
                                    reason = UsageHelpers.GetInt64(usageEl, "reasoning_output_tokens");

                                if ((inTok > 0 || outTok > 0) && UsageHelpers.IsInRange(ts, range, now))
                                {
                                    anyInRange = true;
                                    long freshIn = Math.Max(0, inTok - cached);
                                    AddModelTurn(modelMap, currentModel, freshIn, cached, outTok, reason);
                                }
                            }
                        }
                    }
                    catch (JsonException)
                    {
                        // Skip partial/malformed lines
                    }
                }

                readableFiles++;
                if (anyInRange)
                    activeSessions.Add(file);
            }
            catch
            {
                // Ignore unreadable files
            }
        }

        // Also check history.jsonl for last activity / prompt count if no rollout logs
        var historyPath = Path.Combine(codexHome, "history.jsonl");
        int historyEntries = 0;
        if (File.Exists(historyPath))
        {
            try
            {
                foreach (var line in UsageHelpers.ReadLinesShared(historyPath))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var ts = UsageHelpers.ParseTimestamp(doc.RootElement, "ts", "timestamp", "created_at");
                        if (ts.HasValue && (!report.LastActivityUtc.HasValue || ts > report.LastActivityUtc))
                            report.LastActivityUtc = ts;
                        if (UsageHelpers.IsInRange(ts, range, now))
                            historyEntries++;
                    }
                    catch
                    {
                        // Ignore
                    }
                }
            }
            catch
            {
                // Ignore
            }
        }

        report.HasUsageData = sessionFiles.Count > 0 || File.Exists(historyPath);
        report.SessionCount = activeSessions.Count;
        report.SubStatusText = latestRateSummary;
        report.QuotaWindows.AddRange(latestQuotaWindows);
        if (report.QuotaWindows.Count == 0)
        {
            report.QuotaStatusMessage = report.IsInstalled
                ? "Run a Codex CLI session to capture 5h / weekly % limits in local session logs."
                : "Codex CLI not installed on this PC (~\\.codex not found).";
        }

        if (sessionFiles.Count > 0)
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(codexHome)} ({readableFiles} sessions)";
        }
        else if (File.Exists(historyPath))
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(historyPath)} ({historyEntries} entries)";
            report.Note = "History found, no rollout token logs yet.";
        }
        else if (report.IsInstalled)
        {
            report.SourceSummary = UsageHelpers.CompactPath(codexHome);
            report.Note = "Codex detected, no local session logs yet.";
        }
        else
        {
            report.SourceSummary = $"Checked {UsageHelpers.CompactPath(codexHome)}";
            report.Note = "No Codex installation or logs detected.";
        }

        UsageHelpers.FinalizeReport(report, modelMap, range);
        return report;
    }

    private static void AddModelTurn(
        Dictionary<string, ModelUsageRecord> modelMap,
        string model,
        long freshIn,
        long cached,
        long output,
        long reasoning)
    {
        if (!modelMap.TryGetValue(model, out var rec))
        {
            rec = new ModelUsageRecord
            {
                Tool = ToolKind.Codex,
                ToolName = "Codex",
                Model = model
            };
            modelMap[model] = rec;
        }

        rec.Turns++;
        rec.FreshInputTokens += freshIn;
        rec.CachedTokens += cached;
        rec.OutputTokens += output;
        rec.ReasoningTokens += reasoning;
    }

    private static string? FormatCodexRateLimits(JsonElement rl)
    {
        var parts = new List<string>();
        var plan = UsageHelpers.GetString(rl, "plan_type");
        if (!string.IsNullOrWhiteSpace(plan))
            parts.Add($"Plan: {plan}");

        if (rl.TryGetProperty("primary", out var primary) &&
            primary.ValueKind == JsonValueKind.Object &&
            primary.TryGetProperty("used_percent", out var pUsed) &&
            pUsed.ValueKind == JsonValueKind.Number)
        {
            parts.Add($"5h: {pUsed.GetDouble():0}%");
        }

        if (rl.TryGetProperty("secondary", out var secondary) &&
            secondary.ValueKind == JsonValueKind.Object &&
            secondary.TryGetProperty("used_percent", out var sUsed) &&
            sUsed.ValueKind == JsonValueKind.Number)
        {
            parts.Add($"Wk: {sUsed.GetDouble():0}%");
        }

        return parts.Count > 0 ? string.Join(" · ", parts) : null;
    }

    private static List<QuotaWindowInfo> ExtractCodexQuotaWindows(JsonElement rl)
    {
        var list = new List<QuotaWindowInfo>();
        AddWindow(rl, "primary", "5-Hour Limit", list);
        AddWindow(rl, "secondary_window", "Weekly Limit", list);
        if (list.Count < 2)
            AddWindow(rl, "secondary", "Weekly Limit", list);
        return list;
    }

    private static void AddWindow(JsonElement rl, string propName, string label, List<QuotaWindowInfo> list)
    {
        if (!rl.TryGetProperty(propName, out var win) || win.ValueKind != JsonValueKind.Object)
            return;

        if (!win.TryGetProperty("used_percent", out var usedProp) || usedProp.ValueKind != JsonValueKind.Number)
            return;

        double left = Math.Clamp(100.0 - usedProp.GetDouble(), 0, 100);
        string? resetText = null;
        var resetTs = UsageHelpers.ParseTimestamp(win, "resets_at");
        if (resetTs.HasValue)
        {
            var diff = resetTs.Value - DateTimeOffset.UtcNow;
            if (diff.TotalMinutes > 0)
            {
                resetText = diff.TotalHours >= 24
                    ? $"Resets in {(int)diff.TotalDays}d {diff.Hours}h"
                    : $"Resets in {(int)diff.TotalHours}h {diff.Minutes}m";
            }
        }

        list.Add(new QuotaWindowInfo
        {
            Label = label,
            PercentLeft = left,
            ResetText = resetText
        });
    }
}
