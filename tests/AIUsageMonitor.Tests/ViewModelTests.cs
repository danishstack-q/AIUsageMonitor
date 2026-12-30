using System.Windows;
using AIUsageMonitor.Models;
using AIUsageMonitor.ViewModels;
using Xunit;

namespace AIUsageMonitor.Tests;

public sealed class ViewModelTests
{
    [Fact]
    public void ToolCardViewModel_BuildsSingleModelSplitAndMultiModelSharePieSlices()
    {
        var card = new ToolCardViewModel(ToolKind.Claude, "Claude", "Claude Code", "#FF6B1A");

        var singleModelReport = new ToolUsageReport
        {
            Tool = ToolKind.Claude,
            DisplayName = "Claude",
            Subtitle = "Claude Code",
            IsInstalled = true,
            HasUsageData = true,
            WeekTokens = 1000
        };
        singleModelReport.WeeklyModels.Add(new ModelUsageRecord
        {
            Tool = ToolKind.Claude,
            Model = "claude-sonnet-4-6",
            FreshInputTokens = 300,
            CachedTokens = 500,
            OutputTokens = 200
        });

        card.UpdateFrom(singleModelReport);
        Assert.False(card.IsCardLoading);
        Assert.Equal(3, card.PieSlices.Count);
        Assert.Contains("SPLIT", card.PieChartTitle);

        var multiModelReport = new ToolUsageReport
        {
            Tool = ToolKind.Claude,
            DisplayName = "Claude",
            Subtitle = "Claude Code",
            IsInstalled = true,
            HasUsageData = true,
            WeekTokens = 1000
        };
        multiModelReport.WeeklyModels.Add(new ModelUsageRecord { Tool = ToolKind.Claude, Model = "claude-sonnet-4-6", FreshInputTokens = 700 });
        multiModelReport.WeeklyModels.Add(new ModelUsageRecord { Tool = ToolKind.Claude, Model = "claude-opus-4-6", FreshInputTokens = 300 });

        card.UpdateFrom(multiModelReport);
        Assert.Equal(2, card.PieSlices.Count);
        Assert.Equal("WEEK MODEL SHARE", card.PieChartTitle);
    }

    [Fact]
    public void ToolCardViewModel_ShowsSemanticWarningAndErrorBanners()
    {
        var card = new ToolCardViewModel(ToolKind.Claude, "Claude", "Claude Code", "#FF6B1A");
        var initialWindow = new QuotaWindowInfo
        {
            Label = "Hourly (5h) Limit",
            PercentLeft = 85.0,
            ResetsAtUtc = DateTimeOffset.UtcNow.AddHours(2),
            WindowDurationHours = 5.0,
            IsSessionWindow = true
        };

        card.ApplyLiveQuota(
            isConnected: true,
            needsReconnect: false,
            isRateLimited: false,
            keepExistingOnFailure: false,
            statusMessage: "Synced via Claude OAuth",
            accountSummary: "test@example.com · Pro",
            windows: new List<QuotaWindowInfo> { initialWindow });

        Assert.Equal(QuotaBannerKind.Info, card.QuotaBannerKind);
        Assert.Equal(Visibility.Collapsed, card.QuotaAlertVisibility);
        Assert.Equal(Visibility.Visible, card.QuotaFooterVisibility);

        // Rate limit preserves existing bars and raises Warning banner
        card.ApplyLiveQuota(
            isConnected: true,
            needsReconnect: false,
            isRateLimited: true,
            keepExistingOnFailure: true,
            statusMessage: "Anthropic rate-limited usage check (429)",
            accountSummary: "test@example.com · Pro",
            windows: new List<QuotaWindowInfo>());

        Assert.Equal(QuotaBannerKind.Warning, card.QuotaBannerKind);
        Assert.Equal(Visibility.Visible, card.QuotaAlertVisibility);
        Assert.Single(card.QuotaWindows);

        // Expired token shows Error banner
        card.ApplyLiveQuota(
            isConnected: true,
            needsReconnect: true,
            isRateLimited: false,
            keepExistingOnFailure: false,
            statusMessage: "Token expired — click Reconnect.",
            accountSummary: "test@example.com · Pro",
            windows: new List<QuotaWindowInfo>());

        Assert.Equal(QuotaBannerKind.Error, card.QuotaBannerKind);
        Assert.Equal(Visibility.Visible, card.QuotaAlertVisibility);
        Assert.Empty(card.QuotaWindows);
    }

    [Fact]
    public void ToolCardViewModel_ShowsEmptyNoteWhenNotInstalledAndNoUsage()
    {
        var card = new ToolCardViewModel(ToolKind.Codex, "ChatGPT", "Codex", "#10E88A");
        var report = new ToolUsageReport
        {
            Tool = ToolKind.Codex,
            DisplayName = "ChatGPT",
            Subtitle = "Codex",
            IsInstalled = false,
            HasUsageData = false
        };

        card.UpdateFrom(report);
        Assert.Equal(Visibility.Visible, card.NoteVisibility);
        Assert.Contains("No ChatGPT installation or local logs found yet", card.Note);
    }
}
