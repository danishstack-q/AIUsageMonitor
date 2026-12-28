namespace AIUsageMonitor.Models;

public enum TimeRange
{
    Today,
    SevenDays,
    ThirtyDays,
    AllTime
}

public enum ToolKind
{
    Claude,
    Antigravity,
    Codex
}

public sealed class ModelUsageRecord
{
    public ToolKind Tool { get; init; }
    public string ToolName { get; init; } = "";
    public string Model { get; init; } = "unknown";
    public int Turns { get; set; }
    public long FreshInputTokens { get; set; }
    public long CachedTokens { get; set; }
    public long OutputTokens { get; set; }
    public long ReasoningTokens { get; set; }
    public long TotalTokens => FreshInputTokens + CachedTokens + OutputTokens;
}

public sealed class QuotaWindowInfo
{
    public string Label { get; init; } = "";
    public double PercentLeft { get; init; }
    public string? ResetText { get; init; }
    public DateTimeOffset? ResetsAtUtc { get; init; }
    public double WindowDurationHours { get; init; }
    public bool IsSessionWindow { get; init; }
    public bool IsWeeklyWindow { get; init; }
}

public sealed class HourlyTokenBucket
{
    public DateTimeOffset HourStartLocal { get; init; }
    public long Tokens { get; init; }
}

public sealed class ToolUsageReport
{
    public ToolKind Tool { get; init; }
    public string DisplayName { get; init; } = "";
    public string Subtitle { get; init; } = "";
    public string AccentColorHex { get; init; } = "#4F8CFF";
    public bool IsInstalled { get; set; }
    public bool HasUsageData { get; set; }
    public bool IsActiveNow { get; set; }
    public string StatusText { get; set; } = "Not Detected";
    public string? SubStatusText { get; set; }
    public string? QuotaStatusMessage { get; set; }
    public List<QuotaWindowInfo> QuotaWindows { get; } = new();
    public long FreshInputTokens { get; set; }
    public long CachedTokens { get; set; }
    public long OutputTokens { get; set; }
    public long ReasoningTokens { get; set; }
    public long TotalTokens => FreshInputTokens + CachedTokens + OutputTokens;
    public long SessionTokens { get; set; }
    public long WeekTokens { get; set; }
    public long LastHourTokens { get; set; }
    public long LatestConversationTokens { get; set; }
    public int SessionCount { get; set; }
    public int TurnCount { get; set; }
    public string TopModel { get; set; } = "—";
    public DateTimeOffset? LastActivityUtc { get; set; }
    public string SourceSummary { get; set; } = "No local logs found";
    public string? SourcePath { get; set; }
    public string? Note { get; set; }
    public List<ModelUsageRecord> Models { get; } = new();
    public List<ModelUsageRecord> WeeklyModels { get; } = new();
    public List<HourlyTokenBucket> HourlyBuckets24h { get; } = new();
}

public sealed class UsageSnapshot
{
    public DateTimeOffset CapturedAt { get; init; } = DateTimeOffset.Now;
    public TimeRange Range { get; init; }
    public List<ToolUsageReport> Tools { get; init; } = new();
    public long TotalTokens => Tools.Sum(t => t.TotalTokens);
    public long TotalFreshInput => Tools.Sum(t => t.FreshInputTokens);
    public long TotalCached => Tools.Sum(t => t.CachedTokens);
    public long TotalOutput => Tools.Sum(t => t.OutputTokens);
    public int TotalSessions => Tools.Sum(t => t.SessionCount);
    public int TotalTurns => Tools.Sum(t => t.TurnCount);
    public int ActiveToolCount => Tools.Count(t => t.IsActiveNow);
}
