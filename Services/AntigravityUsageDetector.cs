using System.IO;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed class AntigravityUsageDetector
{
    public ToolUsageReport Detect(TimeRange range, DateTimeOffset now)
    {
        var report = new ToolUsageReport
        {
            Tool = ToolKind.Antigravity,
            DisplayName = "Antigravity",
            AccentColorHex = "#4F8CFF"
        };

        var modelMap = new Dictionary<string, ModelUsageRecord>(StringComparer.OrdinalIgnoreCase);

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var agyRoot = Path.Combine(userHome, ".gemini", "antigravity");
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var desktopExe = Path.Combine(localAppData, "Programs", "antigravity", "Antigravity.exe");

        bool hasRoot = Directory.Exists(agyRoot);
        bool hasDesktop = File.Exists(desktopExe);
        bool hasCli = UsageHelpers.ExistsOnPath("agy.exe", "agy.cmd", "agy");

        report.IsInstalled = hasRoot || hasDesktop || hasCli;
        report.IsActiveNow = UsageHelpers.IsAnyProcessRunning("Antigravity", "agy");
        report.SourcePath = hasRoot ? agyRoot : (hasDesktop ? Path.GetDirectoryName(desktopExe) : null);

        var brainDir = Path.Combine(agyRoot, "brain");
        var transcriptFiles = Directory.Exists(brainDir)
            ? UsageHelpers.EnumerateFilesSafe(brainDir, "transcript.jsonl").ToList()
            : new List<string>();

        int readableFiles = 0;
        var activeConversations = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        foreach (var file in transcriptFiles)
        {
            try
            {
                // Extract top-level brain conversation ID for session grouping
                var rel = Path.GetRelativePath(brainDir, file);
                var convId = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).FirstOrDefault() ?? file;

                bool anyInRange = false;
                foreach (var line in UsageHelpers.ReadLinesShared(file))
                {
                    try
                    {
                        using var doc = JsonDocument.Parse(line);
                        var root = doc.RootElement;

                        var ts = UsageHelpers.ParseTimestamp(root, "created_at", "timestamp", "createdAt");
                        if (ts.HasValue && (!report.LastActivityUtc.HasValue || ts > report.LastActivityUtc))
                            report.LastActivityUtc = ts;

                        var source = UsageHelpers.GetString(root, "source");
                        bool hasModelProp = root.TryGetProperty("model", out _);
                        if (!string.Equals(source, "MODEL", StringComparison.OrdinalIgnoreCase) && !hasModelProp)
                            continue;

                        long freshIn = UsageHelpers.GetInt64(root, "input_tokens");
                        long cached = UsageHelpers.GetInt64(root, "cache_read_tokens");
                        long output = UsageHelpers.GetInt64(root, "output_tokens");

                        if (freshIn == 0 && cached == 0 && output == 0)
                            continue;

                        if (!UsageHelpers.IsInRange(ts, range, now))
                            continue;

                        anyInRange = true;
                        var model = UsageHelpers.GetString(root, "model") ?? "gemini";

                        if (!modelMap.TryGetValue(model, out var rec))
                        {
                            rec = new ModelUsageRecord
                            {
                                Tool = ToolKind.Antigravity,
                                ToolName = "Antigravity",
                                Model = model
                            };
                            modelMap[model] = rec;
                        }

                        rec.Turns++;
                        rec.FreshInputTokens += freshIn;
                        rec.CachedTokens += cached;
                        rec.OutputTokens += output;
                    }
                    catch (JsonException)
                    {
                        // Skip partial/malformed lines
                    }
                }

                readableFiles++;
                if (anyInRange)
                    activeConversations.Add(convId);
            }
            catch
            {
                // Ignore unreadable file
            }
        }

        // Check total conversation .pb count for context
        var convDir = Path.Combine(agyRoot, "conversations");
        int pbCount = 0;
        if (Directory.Exists(convDir))
        {
            try
            {
                pbCount = Directory.EnumerateFiles(convDir, "*.pb").Count();
            }
            catch
            {
                // Ignore
            }
        }

        report.HasUsageData = transcriptFiles.Count > 0 || pbCount > 0;
        report.SessionCount = activeConversations.Count;

        TryLoadAgyCliQuota(report);
        if (report.QuotaWindows.Count == 0 && string.IsNullOrWhiteSpace(report.QuotaStatusMessage))
        {
            report.QuotaStatusMessage = hasCli
                ? "Run 'agy usage' or check Antigravity → Settings → Models & Usage for live % limits."
                : "Antigravity Desktop doesn't expose % limits externally — open Settings → Models & Usage in Antigravity.";
        }

        if (transcriptFiles.Count > 0)
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(brainDir)} ({readableFiles} transcripts)";
            if (pbCount > activeConversations.Count && range == TimeRange.AllTime)
                report.SubStatusText = $"{pbCount} total saved conversations";
        }
        else if (pbCount > 0)
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(convDir)} ({pbCount} .pb files)";
            report.Note = "Binary conversations found, no JSONL transcripts yet.";
        }
        else if (report.IsInstalled)
        {
            report.SourceSummary = UsageHelpers.CompactPath(report.SourcePath ?? agyRoot);
            report.Note = "Antigravity detected, no transcripts yet.";
        }
        else
        {
            report.SourceSummary = $"Checked {UsageHelpers.CompactPath(agyRoot)}";
        }

        UsageHelpers.FinalizeReport(report, modelMap, range);
        return report;
    }

    private static void TryLoadAgyCliQuota(ToolUsageReport report)
    {
        if (!UsageHelpers.ExistsOnPath("agy.exe", "agy.cmd", "agy"))
            return;

        try
        {
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = "agy",
                Arguments = "usage --json",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null) return;
            var output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(3000) || proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                return;

            using var doc = JsonDocument.Parse(output);
            var root = doc.RootElement;
            if (root.ValueKind == JsonValueKind.Object)
            {
                foreach (var prop in root.EnumerateObject())
                {
                    if (prop.Value.ValueKind != JsonValueKind.Object) continue;
                    if (prop.Value.TryGetProperty("remainingFraction", out var frac) && frac.ValueKind == JsonValueKind.Number)
                    {
                        var pct = Math.Clamp(frac.GetDouble() * 100.0, 0, 100);
                        var reset = UsageHelpers.GetString(prop.Value, "resetTime");
                        report.QuotaWindows.Add(new QuotaWindowInfo
                        {
                            Label = prop.Name,
                            PercentLeft = pct,
                            ResetText = reset
                        });
                    }
                    else if (prop.Value.TryGetProperty("remainingPercent", out var rem) && rem.ValueKind == JsonValueKind.Number)
                    {
                        var pct = Math.Clamp(rem.GetDouble(), 0, 100);
                        var reset = UsageHelpers.GetString(prop.Value, "resetTime");
                        report.QuotaWindows.Add(new QuotaWindowInfo
                        {
                            Label = prop.Name,
                            PercentLeft = pct,
                            ResetText = reset
                        });
                    }
                }
            }
        }
        catch
        {
            // Ignore CLI failures
        }
    }
}
