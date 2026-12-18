using AIUsageMonitor.Models;

namespace AIUsageMonitor.Services;

public sealed class UsageScannerService
{
    private readonly ClaudeUsageDetector _claude = new();
    private readonly AntigravityUsageDetector _antigravity = new();
    private readonly CodexUsageDetector _codex = new();

    public async Task<UsageSnapshot> ScanAsync(TimeRange range)
    {
        var now = DateTimeOffset.Now;
        var claudeTask = Task.Run(() => _claude.Detect(range, now));
        var agyTask = Task.Run(() => _antigravity.Detect(range, now));
        var codexTask = Task.Run(() => _codex.Detect(range, now));

        var reports = await Task.WhenAll(claudeTask, agyTask, codexTask);

        return new UsageSnapshot
        {
            CapturedAt = now,
            Range = range,
            Tools = reports.ToList()
        };
    }
}
