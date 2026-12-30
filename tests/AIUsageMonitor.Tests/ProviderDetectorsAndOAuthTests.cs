using System.IO;
using AIUsageMonitor.Models;
using AIUsageMonitor.Services;
using Xunit;

namespace AIUsageMonitor.Tests;

public sealed class ProviderDetectorsAndOAuthTests : IDisposable
{
    private readonly string _tempRoot;

    public ProviderDetectorsAndOAuthTests()
    {
        _tempRoot = Path.Combine(Path.GetTempPath(), $"aium-tests-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tempRoot);
    }

    public void Dispose()
    {
        try
        {
            if (Directory.Exists(_tempRoot))
                Directory.Delete(_tempRoot, recursive: true);
        }
        catch
        {
            // Ignore temp cleanup errors on Windows
        }
    }

    [Fact]
    public void ClaudeOAuth_ParseUsageResponse_ExtractsWindowsScopedLimitsAndSpend()
    {
        var account = new ClaudeAccountSnapshot(
            IsConnected: true,
            AccessToken: "dummy-token",
            TokenFingerprint: "fp",
            Email: "test@example.com",
            OrganizationName: "Example Org",
            SubscriptionType: "pro",
            PlanLabel: "Pro",
            ExpiresAtUtc: DateTimeOffset.UtcNow.AddHours(1),
            HasCli: false,
            CliPath: null,
            ConfigDir: _tempRoot);

        var json = """
        {
          "five_hour": { "utilization": 40.0, "utilization_precise": 40.5, "resets_at": "2099-01-01T00:00:00Z" },
          "seven_day": { "utilization": 20.0, "resets_at": "2099-01-05T00:00:00Z" },
          "limits": [
            { "kind": "weekly_scoped", "percent": 65.0, "resets_at": "2099-01-05T00:00:00Z", "scope": { "model": { "display_name": "Sonnet" } } }
          ],
          "spend": {
            "enabled": true,
            "used": { "amount_minor": 1250, "currency": "USD", "exponent": 2 },
            "limit": { "amount_minor": 5000, "currency": "USD", "exponent": 2 }
          },
          "seven_day_breakdown": {
            "rows": [
              { "display_name": "Claude Code", "percent_of_limit": 18 }
            ]
          }
        }
        """;

        var result = ClaudeOAuthService.ParseUsageResponse(json, account);

        Assert.True(result.IsConnected);
        Assert.False(result.NeedsReconnect);
        Assert.Equal("test@example.com · Pro", result.AccountSummary);
        Assert.Contains("Claude Code 18%", result.StatusMessage);
        Assert.Equal(4, result.Windows.Count);
        Assert.Equal(59.5, result.Windows[0].PercentLeft, 1);
        Assert.True(result.Windows[0].IsSessionWindow);
        Assert.Equal(80.0, result.Windows[1].PercentLeft, 1);
        Assert.True(result.Windows[1].IsWeeklyWindow);
        Assert.Equal("Weekly (Sonnet)", result.Windows[2].Label);
        Assert.Equal(35.0, result.Windows[2].PercentLeft, 1);
        Assert.Equal("Monthly Spend", result.Windows[3].Label);
        Assert.Equal(75.0, result.Windows[3].PercentLeft, 1);
    }

    [Fact]
    public void ClaudeUsageDetector_DeduplicatesStreamingChunksAndSkipsSynthetic()
    {
        var claudeDir = Path.Combine(_tempRoot, "claude");
        var projDir = Path.Combine(claudeDir, "projects", "demo");
        Directory.CreateDirectory(projDir);

        File.WriteAllText(
            Path.Combine(claudeDir, ".credentials.json"),
            """{"claudeAiOauth":{"accessToken":"tok-123","subscriptionType":"pro"}}""");
        File.WriteAllText(
            Path.Combine(claudeDir, ".claude.json"),
            """{"oauthAccount":{"emailAddress":"test@example.com"}}""");

        var now = DateTimeOffset.UtcNow;
        var ts = now.AddMinutes(-15).ToString("O");
        var jsonl = string.Join('\n', new[]
        {
            """{"timestamp":"__TS__","sessionId":"s1","message":{"id":"m1","model":"claude-sonnet-4-6","usage":{"input_tokens":100,"cache_creation_input_tokens":50,"cache_read_input_tokens":200,"output_tokens":20}}}""",
            """{"timestamp":"__TS__","sessionId":"s1","message":{"id":"m1","model":"claude-sonnet-4-6","usage":{"input_tokens":100,"cache_creation_input_tokens":50,"cache_read_input_tokens":200,"output_tokens":80}}}""",
            """{"timestamp":"__TS__","sessionId":"s1","message":{"id":"m2","model":"<synthetic>","usage":{"input_tokens":500,"output_tokens":500}}}"""
        }).Replace("__TS__", ts);
        File.WriteAllText(Path.Combine(projDir, "session.jsonl"), jsonl);

        var report = new ClaudeUsageDetector().Detect(TimeRange.SevenDays, now, claudeDir);

        Assert.Equal(430, report.TotalTokens); // 100 + (50+200) + 80; <synthetic> skipped, m1 deduplicated
        Assert.Equal(430, report.SessionTokens);
        Assert.Single(report.Models);
        Assert.Equal("test@example.com · Pro", report.SubStatusText);
    }

    [Fact]
    public void CodexOAuth_ParseUsageResponse_ExtractsPrimaryAndSecondaryWindows()
    {
        var json = """
        {
          "email": "test@example.com",
          "plan_type": "plus",
          "rate_limit": {
            "primary_window": { "used_percent": 12.5, "limit_window_seconds": 18000, "reset_after_seconds": 3600 },
            "secondary_window": { "used_percent": 3.0, "limit_window_seconds": 604800, "reset_after_seconds": 86400 }
          }
        }
        """;

        var result = CodexOAuthService.ParseUsageResponse(json);

        Assert.True(result.IsConnected);
        Assert.Equal("test@example.com · Plus", result.AccountSummary);
        Assert.Equal(2, result.Windows.Count);
        Assert.Equal(87.5, result.Windows[0].PercentLeft, 1);
        Assert.True(result.Windows[0].IsSessionWindow);
        Assert.Equal(97.0, result.Windows[1].PercentLeft, 1);
        Assert.True(result.Windows[1].IsWeeklyWindow);
    }

    [Fact]
    public void CodexUsageDetector_ComputesCumulativeSnapshotDeltas()
    {
        var codexHome = Path.Combine(_tempRoot, "codex");
        var sessDir = Path.Combine(codexHome, "sessions", "2026");
        Directory.CreateDirectory(sessDir);

        var now = DateTimeOffset.UtcNow;
        var ts1 = now.AddMinutes(-30).ToString("O");
        var ts2 = now.AddMinutes(-10).ToString("O");
        var lines = string.Join('\n', new[]
        {
            """{"timestamp":"__TS1__","type":"session_meta","payload":{"model":"gpt-5.4"}}""",
            """{"timestamp":"__TS1__","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":1000,"cached_input_tokens":600,"output_tokens":200}}}}""",
            """{"timestamp":"__TS1__","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":1000,"cached_input_tokens":600,"output_tokens":200}}}}""",
            """{"timestamp":"__TS2__","type":"event_msg","payload":{"type":"token_count","info":{"total_token_usage":{"input_tokens":1500,"cached_input_tokens":900,"output_tokens":350}}}}"""
        }).Replace("__TS1__", ts1).Replace("__TS2__", ts2);
        File.WriteAllText(Path.Combine(sessDir, "rollout.jsonl"), lines);

        var report = new CodexUsageDetector().Detect(TimeRange.SevenDays, now, codexHome);

        // Total across snapshots = 1500 input (600 fresh + 900 cached) + 350 output = 1850
        Assert.Equal(1850, report.TotalTokens);
        Assert.Equal(600, report.FreshInputTokens);
        Assert.Equal(900, report.CachedTokens);
        Assert.Equal(350, report.OutputTokens);
        Assert.Equal(1850, report.SessionTokens);
    }

    [Fact]
    public void AntigravityUsageDetector_ParsesTranscriptsAndAgyJsonSchemas()
    {
        var agyRoot = Path.Combine(_tempRoot, "agy");
        var brainConv = Path.Combine(agyRoot, "brain", "conv-1");
        Directory.CreateDirectory(brainConv);

        var now = DateTimeOffset.UtcNow;
        var ts = now.AddMinutes(-5).ToString("O");
        File.WriteAllText(
            Path.Combine(brainConv, "transcript.jsonl"),
            """{"created_at":"__TS__","source":"MODEL","model":"gemini-test","input_tokens":800,"cache_read_tokens":200,"output_tokens":150}""".Replace("__TS__", ts));

        var report = new AntigravityUsageDetector().Detect(TimeRange.SevenDays, now, agyRoot);

        Assert.Equal(1150, report.TotalTokens);
        Assert.Equal(1150, report.SessionTokens);
        Assert.Single(report.Models);

        var nestedAgyJson = """
        {
          "status": "SUCCESS",
          "command": {
            "name": "usage",
            "data": {
              "groups": [
                {
                  "name": "Gemini",
                  "buckets": [
                    { "id": "g-5h", "name": "Hourly (5h)", "window": "5h", "remaining_fraction": 0.92, "reset_time": "2099-01-01T00:00:00Z" },
                    { "id": "g-wk", "name": "Weekly", "window": "weekly", "remaining_fraction": 0.75, "reset_time": "2099-01-05T00:00:00Z" }
                  ]
                }
              ]
            }
          }
        }
        """;

        AntigravityUsageDetector.ParseAgyUsageJson(nestedAgyJson, report);
        Assert.Equal(2, report.QuotaWindows.Count);
        Assert.Equal(92.0, report.QuotaWindows[0].PercentLeft, 1);
        Assert.True(report.QuotaWindows[0].IsSessionWindow);
        Assert.Equal(75.0, report.QuotaWindows[1].PercentLeft, 1);
        Assert.True(report.QuotaWindows[1].IsWeeklyWindow);
    }
}
