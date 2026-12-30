using System.IO;
using System.Text.Json;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed class AntigravityUsageDetector
{
    public ToolUsageReport Detect(TimeRange range, DateTimeOffset now, string? overrideAgyRoot = null)
    {
        bool isolated = !string.IsNullOrWhiteSpace(overrideAgyRoot);
        var report = new ToolUsageReport
        {
            Tool = ToolKind.Antigravity,
            DisplayName = "Gemini",
            Subtitle = "Antigravity",
            AccentColorHex = "#29B6F6"
        };

        var acc = new UsageScanAccumulator(ToolKind.Antigravity, "Gemini", range, now);

        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var agyRoot = isolated
            ? Path.GetFullPath(overrideAgyRoot!)
            : Path.Combine(userHome, ".gemini", "antigravity");
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var desktopExe = Path.Combine(localAppData, "Programs", "antigravity", "Antigravity.exe");
        var agyCliPath = isolated ? null : FindAgyCliPath();

        bool hasRoot = Directory.Exists(agyRoot);
        bool hasDesktop = !isolated && File.Exists(desktopExe);
        bool hasCli = agyCliPath is not null;

        report.IsInstalled = hasRoot || hasDesktop || hasCli;
        report.IsActiveNow = !isolated && UsageHelpers.IsAnyProcessRunning("Antigravity", "agy");
        report.SourcePath = hasRoot ? agyRoot : (hasDesktop ? Path.GetDirectoryName(desktopExe) : null);

        var brainDir = Path.Combine(agyRoot, "brain");
        var transcriptFiles = Directory.Exists(brainDir)
            ? UsageHelpers.EnumerateFilesSafe(brainDir, "transcript.jsonl").ToList()
            : new List<string>();

        int readableFiles = 0;

        foreach (var file in transcriptFiles)
        {
            try
            {
                // Extract top-level brain conversation ID for session grouping
                var rel = Path.GetRelativePath(brainDir, file);
                var convId = rel.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar).FirstOrDefault() ?? file;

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

                        var model = UsageHelpers.GetString(root, "model") ?? "gemini";
                        acc.RecordTurn(ts, model, convId, freshIn, cached, output);
                    }
                    catch (JsonException)
                    {
                        // Skip partial/malformed lines
                    }
                }

                readableFiles++;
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

        TryLoadAgyCliQuota(report, agyCliPath);
        if (report.QuotaWindows.Count == 0 && string.IsNullOrWhiteSpace(report.QuotaStatusMessage))
        {
            report.QuotaStatusMessage = hasCli
                ? "Run 'agy' login or check Antigravity → Settings → Models & Usage for live % limits."
                : "Antigravity Desktop doesn't expose % limits externally — install 'agy' CLI or check Settings → Models & Usage.";
        }

        if (transcriptFiles.Count > 0)
        {
            report.SourceSummary = $"{UsageHelpers.CompactPath(brainDir)} ({readableFiles} transcripts)";
            if (pbCount > 0)
                report.SubStatusText = $"{pbCount} saved conversations";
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

        acc.ApplyTo(report);
        return report;
    }

    public static string? FindAgyCliPath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var userHome = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var candidates = new[]
        {
            Path.Combine(localAppData, "agy", "bin", "agy.exe"),
            Path.Combine(userHome, ".local", "bin", "agy.exe")
        };

        foreach (var candidate in candidates)
        {
            if (File.Exists(candidate))
                return candidate;
        }

        return UsageHelpers.FindOnPath("agy.exe", "agy.cmd", "agy");
    }

    private static void TryLoadAgyCliQuota(ToolUsageReport report, string? agyCliPath)
    {
        if (string.IsNullOrWhiteSpace(agyCliPath))
            return;

        try
        {
            var isCmd = agyCliPath.EndsWith(".cmd", StringComparison.OrdinalIgnoreCase) ||
                        agyCliPath.EndsWith(".bat", StringComparison.OrdinalIgnoreCase);
            var psi = new System.Diagnostics.ProcessStartInfo
            {
                FileName = isCmd ? "cmd.exe" : agyCliPath,
                Arguments = isCmd ? $"/d /c \"\"{agyCliPath}\" usage --json\"" : "usage --json",
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false,
                CreateNoWindow = true
            };
            using var proc = System.Diagnostics.Process.Start(psi);
            if (proc is null) return;
            var output = proc.StandardOutput.ReadToEnd();
            if (!proc.WaitForExit(3500) || proc.ExitCode != 0 || string.IsNullOrWhiteSpace(output))
                return;

            ParseAgyUsageJson(output, report);
        }
        catch
        {
            // Ignore CLI failures
        }
    }

    internal static void ParseAgyUsageJson(string output, ToolUsageReport report)
    {
        if (string.IsNullOrWhiteSpace(output))
            return;

        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object)
            return;

        // agy CLI format: { status: "SUCCESS", command: { data: { groups: [{ name, buckets: [...] }] } } }
        if (root.TryGetProperty("command", out var cmdEl) &&
            cmdEl.ValueKind == JsonValueKind.Object &&
            cmdEl.TryGetProperty("data", out var dataEl) &&
            dataEl.ValueKind == JsonValueKind.Object &&
            dataEl.TryGetProperty("groups", out var groupsEl) &&
            groupsEl.ValueKind == JsonValueKind.Array)
        {
            foreach (var group in groupsEl.EnumerateArray())
            {
                var groupName = UsageHelpers.GetString(group, "name")?.Trim();
                if (!group.TryGetProperty("buckets", out var buckets) || buckets.ValueKind != JsonValueKind.Array)
                    continue;

                foreach (var bucket in buckets.EnumerateArray())
                {
                    if (!bucket.TryGetProperty("remaining_fraction", out var frac) || frac.ValueKind != JsonValueKind.Number)
                        continue;

                    var win = UsageHelpers.GetString(bucket, "window")?.ToLowerInvariant();
                    var bucketName = UsageHelpers.GetString(bucket, "name") ?? UsageHelpers.GetString(bucket, "id") ?? "Quota";
                    var label = string.IsNullOrWhiteSpace(groupName) ? bucketName : $"{groupName} · {bucketName}";
                    var resetTs = UsageHelpers.ParseTimestamp(bucket, "reset_time");
                    bool is5h = win == "5h";
                    bool isWeekly = win == "weekly";

                    report.QuotaWindows.Add(new QuotaWindowInfo
                    {
                        Label = label,
                        PercentLeft = Math.Clamp(frac.GetDouble() * 100.0, 0, 100),
                        ResetText = UsageHelpers.FormatResetCountdown(resetTs),
                        ResetsAtUtc = resetTs,
                        WindowDurationHours = is5h ? 5.0 : (isWeekly ? 168.0 : 0),
                        IsSessionWindow = is5h,
                        IsWeeklyWindow = isWeekly
                    });
                }
            }
            return;
        }

        // Legacy flat JSON fallback
        foreach (var prop in root.EnumerateObject())
        {
            if (prop.Value.ValueKind != JsonValueKind.Object) continue;
            var resetTs = UsageHelpers.ParseTimestamp(prop.Value, "resetTime", "reset_time");
            var resetStr = UsageHelpers.FormatResetCountdown(resetTs) ?? UsageHelpers.GetString(prop.Value, "resetTime");

            if (prop.Value.TryGetProperty("remainingFraction", out var frac) && frac.ValueKind == JsonValueKind.Number)
            {
                report.QuotaWindows.Add(new QuotaWindowInfo
                {
                    Label = prop.Name,
                    PercentLeft = Math.Clamp(frac.GetDouble() * 100.0, 0, 100),
                    ResetText = resetStr,
                    ResetsAtUtc = resetTs
                });
            }
            else if (prop.Value.TryGetProperty("remainingPercent", out var rem) && rem.ValueKind == JsonValueKind.Number)
            {
                report.QuotaWindows.Add(new QuotaWindowInfo
                {
                    Label = prop.Name,
                    PercentLeft = Math.Clamp(rem.GetDouble(), 0, 100),
                    ResetText = resetStr,
                    ResetsAtUtc = resetTs
                });
            }
        }
    }
}
