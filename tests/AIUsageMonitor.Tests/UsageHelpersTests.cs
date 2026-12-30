using AIUsageMonitor.Models;
using AIUsageMonitor.Services;
using Xunit;

namespace AIUsageMonitor.Tests;

public sealed class UsageHelpersTests
{
    [Theory]
    [InlineData(0, "0")]
    [InlineData(999, "999")]
    [InlineData(1_500, "1.5K")]
    [InlineData(2_490_000, "2.49M")]
    [InlineData(1_250_000_000, "1.25B")]
    public void FormatTokens_FormatsExpectedUnits(long tokens, string expected)
    {
        Assert.Equal(expected, UsageHelpers.FormatTokens(tokens));
    }

    [Fact]
    public void EstimateHoursLeft_ReturnsTightestActiveWindowEta()
    {
        var now = DateTimeOffset.UtcNow;
        var windows = new List<QuotaWindowInfo>
        {
            new()
            {
                Label = "Hourly (5h) Limit",
                PercentLeft = 80.0, // 20% used in 2h -> 10%/hr -> 8h left
                ResetsAtUtc = now.AddHours(3),
                WindowDurationHours = 5.0,
                IsSessionWindow = true
            },
            new()
            {
                Label = "Weekly Limit",
                PercentLeft = 90.0, // 10% used in 84h -> ~0.119%/hr -> ~756h left
                ResetsAtUtc = now.AddHours(84),
                WindowDurationHours = 168.0,
                IsWeeklyWindow = true
            }
        };

        var (display, subtext) = UsageHelpers.EstimateHoursLeft(windows, lastHourTokens: 500_000);
        Assert.StartsWith("~8", display);
        Assert.Contains("5h", subtext);
    }

    [Fact]
    public void EstimateHoursLeft_ReturnsIdleWhenWindowsAtZeroPercentUsed()
    {
        var now = DateTimeOffset.UtcNow;
        var windows = new List<QuotaWindowInfo>
        {
            new()
            {
                Label = "Hourly (5h) Limit",
                PercentLeft = 100.0,
                ResetsAtUtc = now.AddHours(5),
                WindowDurationHours = 5.0,
                IsSessionWindow = true
            }
        };

        var (display, subtext) = UsageHelpers.EstimateHoursLeft(windows, lastHourTokens: 0);
        Assert.Equal("Idle", display);
        Assert.Contains("0%/hr", subtext);
    }

    [Fact]
    public void EstimateHoursLeft_ReturnsDashWithTokenPaceWhenNoQuotaWindows()
    {
        var (display, subtext) = UsageHelpers.EstimateHoursLeft(Array.Empty<QuotaWindowInfo>(), lastHourTokens: 120_000);
        Assert.Equal("—", display);
        Assert.Equal("120K/hr tokens", subtext);
    }

    [Fact]
    public void UsageScanAccumulator_ComputesSessionWeekLastHourAnd24hBuckets()
    {
        var now = new DateTimeOffset(2026, 12, 30, 14, 30, 0, TimeSpan.FromHours(-5));
        var acc = new UsageScanAccumulator(ToolKind.Claude, "Claude", TimeRange.SevenDays, now);

        acc.RecordTurn(now.AddMinutes(-20), "claude-sonnet-4-6", "sess-a", 1000, 2000, 500);
        acc.RecordTurn(now.AddHours(-3), "claude-opus-4-6", "sess-a", 500, 0, 500);
        acc.RecordTurn(now.AddDays(-2), "claude-sonnet-4-6", "sess-b", 4000, 0, 1000);
        acc.RecordTurn(now.AddDays(-10), "claude-sonnet-4-6", "sess-old", 9999, 0, 1);

        var report = new ToolUsageReport { Tool = ToolKind.Claude, DisplayName = "Claude" };
        acc.ApplyTo(report);

        Assert.Equal(3500, report.LastHourTokens);
        Assert.Equal(4500, report.SessionTokens);
        Assert.Equal(9500, report.WeekTokens);
        Assert.Equal(24, report.HourlyBuckets24h.Count);
        Assert.Equal(3500, report.HourlyBuckets24h[23].Tokens);
        Assert.Equal(1000, report.HourlyBuckets24h[20].Tokens);
        Assert.Equal(2, report.WeeklyModels.Count);
    }
}
