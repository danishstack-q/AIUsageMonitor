using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using AIUsageMonitor.Controls;
using AIUsageMonitor.Models;
using AIUsageMonitor.Services;

namespace AIUsageMonitor.ViewModels;

public enum QuotaBannerKind
{
    None,
    Info,
    Warning,
    Error
}

public sealed class QuotaWindowViewModel
{
    public string Label { get; init; } = "";
    public string PercentLeftText { get; init; } = "";
    public string? ResetText { get; init; }
    public Visibility ResetVisibility => string.IsNullOrWhiteSpace(ResetText) ? Visibility.Collapsed : Visibility.Visible;
    public GridLength FillWidth { get; init; }
    public GridLength RestWidth { get; init; }
    public Brush BarBrush { get; init; } = Brushes.MediumSeaGreen;
}

public sealed class ToolCardViewModel : INotifyPropertyChanged
{
    private static readonly Brush PrimaryActionBg = FreezeBrush(Color.FromRgb(37, 99, 235));
    private static readonly Brush PrimaryActionBorder = FreezeBrush(Color.FromRgb(59, 130, 246));
    private static readonly Brush SecondaryActionBg = FreezeBrush(Color.FromRgb(22, 27, 38));
    private static readonly Brush SecondaryActionBorder = FreezeBrush(Color.FromRgb(45, 55, 72));
    private static readonly Brush WarnAmberBrush = FreezeBrush(Color.FromRgb(245, 158, 11));
    private static readonly Brush LowRedBrush = FreezeBrush(Color.FromRgb(239, 68, 68));
    private static readonly Brush AlertWarnBg = FreezeBrush(Color.FromRgb(35, 25, 11));
    private static readonly Brush AlertWarnBorder = FreezeBrush(Color.FromRgb(146, 64, 14));
    private static readonly Brush AlertWarnFg = FreezeBrush(Color.FromRgb(253, 230, 138));
    private static readonly Brush AlertErrBg = FreezeBrush(Color.FromRgb(37, 16, 21));
    private static readonly Brush AlertErrBorder = FreezeBrush(Color.FromRgb(153, 27, 27));
    private static readonly Brush AlertErrFg = FreezeBrush(Color.FromRgb(254, 202, 202));
    private static readonly Brush AlertInfoBg = FreezeBrush(Color.FromRgb(17, 21, 32));
    private static readonly Brush AlertInfoBorder = FreezeBrush(Color.FromRgb(36, 44, 61));
    private static readonly Brush AlertInfoFg = FreezeBrush(Color.FromRgb(203, 213, 225));

    public event PropertyChangedEventHandler? PropertyChanged;

    public ToolKind Tool { get; }
    public string DisplayName { get; }
    public string Subtitle { get; }
    public Brush AccentBrush { get; }
    public Brush CardBorderBrush { get; }
    public Brush BarAccentBrush { get; }
    public Brush AccentSoftBrush { get; }

    public string StatusText { get; private set; } = "Scanning...";
    public Brush StatusBgBrush { get; private set; } = FreezeBrush(Color.FromArgb(40, 148, 163, 184));
    public Brush StatusFgBrush { get; private set; } = FreezeBrush(Color.FromRgb(203, 213, 225));
    public string? SubStatusText { get; private set; } = "Scanning local usage...";
    public Visibility SubStatusVisibility => string.IsNullOrWhiteSpace(SubStatusText) ? Visibility.Hidden : Visibility.Visible;
    public bool IsCardLoading { get; private set; } = true;
    public Visibility CardLoadingVisibility => IsCardLoading ? Visibility.Visible : Visibility.Collapsed;

    public string CardAutomationName => $"{DisplayName} ({Subtitle}) usage card. Status: {StatusText}.";
    public string AuthButtonAutomationName => $"{AuthButtonText} {DisplayName} account";
    public string DisconnectAutomationName => $"Sign out of {DisplayName} account";
    public string OpenSourceAutomationName => $"Open {DisplayName} data folder";

    // 3 Hero KPIs requested by user
    public string EstimatedHoursLeftDisplay { get; private set; } = "—";
    public string EstimatedHoursLeftSubtext { get; private set; } = "Scanning...";
    public string EstimatedHoursTooltip { get; private set; } = "Estimated remaining hours at current burn rate";

    public string SessionTokensDisplay { get; private set; } = "0";
    public string SessionTokensSubtext { get; private set; } = "5h session";
    public string SessionTokensTooltip { get; private set; } = "Tokens spent in current 5-hour session window";

    public string WeekTokensDisplay { get; private set; } = "0";
    public string WeekTokensSubtext { get; private set; } = "This week (7d)";
    public string WeekTokensTooltip { get; private set; } = "Tokens spent in the last 7 days";

    // Usage Left Bars (Hourly / 5h & Weekly) & Semantic Status States
    public ObservableCollection<QuotaWindowViewModel> QuotaWindows { get; } = new();
    public Visibility QuotaBarsVisibility => QuotaWindows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string? QuotaStatusMessage { get; private set; } = "Checking quota status...";
    public QuotaBannerKind QuotaBannerKind { get; private set; } = QuotaBannerKind.Info;
    public Visibility QuotaAlertVisibility => !string.IsNullOrWhiteSpace(QuotaStatusMessage) &&
                                              (QuotaBannerKind == QuotaBannerKind.Warning || QuotaBannerKind == QuotaBannerKind.Error)
        ? Visibility.Visible
        : Visibility.Collapsed;
    public Brush QuotaAlertBgBrush => QuotaBannerKind switch
    {
        QuotaBannerKind.Warning => AlertWarnBg,
        QuotaBannerKind.Error => AlertErrBg,
        _ => AlertInfoBg
    };
    public Brush QuotaAlertBorderBrush => QuotaBannerKind switch
    {
        QuotaBannerKind.Warning => AlertWarnBorder,
        QuotaBannerKind.Error => AlertErrBorder,
        _ => AlertInfoBorder
    };
    public Brush QuotaAlertFgBrush => QuotaBannerKind switch
    {
        QuotaBannerKind.Warning => AlertWarnFg,
        QuotaBannerKind.Error => AlertErrFg,
        _ => AlertInfoFg
    };
    public Visibility QuotaStatusMessageVisibility => QuotaAlertVisibility == Visibility.Collapsed &&
                                                      QuotaWindows.Count == 0 &&
                                                      !string.IsNullOrWhiteSpace(QuotaStatusMessage)
        ? Visibility.Visible
        : Visibility.Collapsed;
    public Visibility QuotaFooterVisibility => QuotaAlertVisibility == Visibility.Collapsed &&
                                               QuotaWindows.Count > 0 &&
                                               !string.IsNullOrWhiteSpace(QuotaStatusMessage)
        ? Visibility.Visible
        : Visibility.Collapsed;

    // Separate Charts per card
    public ObservableCollection<HourlyTokenBucket> HourlyBuckets { get; } = new();
    public string HourlyChartSummary { get; private set; } = "24h activity";
    public ObservableCollection<PieSliceViewModel> PieSlices { get; } = new();
    public string PieChartTitle { get; private set; } = "WEEK SHARE";

    // Account Connect / Reconnect / Sign Out controls (Claude & ChatGPT)
    public bool SupportsOAuthConnect => Tool == ToolKind.Claude || Tool == ToolKind.Codex;
    public Visibility AuthControlsVisibility => SupportsOAuthConnect ? Visibility.Visible : Visibility.Collapsed;
    public bool IsAccountConnected { get; private set; }
    public bool IsConnecting { get; private set; }
    public bool NeedsReconnect { get; private set; }
    public bool HasLiveQuotaResult { get; private set; }
    public string AuthButtonText => IsConnecting
        ? "Cancel"
        : (!IsAccountConnected ? "Connect" : "Reconnect");
    public Brush AuthButtonBgBrush => !IsConnecting && (!IsAccountConnected || NeedsReconnect)
        ? PrimaryActionBg
        : SecondaryActionBg;
    public Brush AuthButtonBorderBrush => !IsConnecting && (!IsAccountConnected || NeedsReconnect)
        ? PrimaryActionBorder
        : SecondaryActionBorder;
    public Visibility DisconnectVisibility => SupportsOAuthConnect && IsAccountConnected && !IsConnecting
        ? Visibility.Visible
        : Visibility.Collapsed;

    public event Action? ConnectRequested;
    public event Action? DisconnectRequested;

    // Footer metadata
    public string SourceSummary { get; private set; } = "";
    public string? SourcePath { get; private set; }
    public bool CanOpenSource => !string.IsNullOrWhiteSpace(SourcePath) && Directory.Exists(SourcePath);
    public Visibility OpenSourceVisibility => CanOpenSource ? Visibility.Visible : Visibility.Collapsed;
    public string? Note { get; private set; }
    public Visibility NoteVisibility => string.IsNullOrWhiteSpace(Note) ? Visibility.Collapsed : Visibility.Visible;

    private ToolUsageReport? _lastReport;
    private List<QuotaWindowInfo>? _liveQuotaWindows;
    private string? _liveQuotaStatus;
    private string? _liveAccountSummary;
    private string? _connectingStatusMessage;

    public ToolCardViewModel(ToolKind tool, string displayName, string subtitle, string accentHex)
    {
        Tool = tool;
        DisplayName = displayName;
        Subtitle = subtitle;

        var color = (Color)ColorConverter.ConvertFromString(accentHex);
        AccentBrush = FreezeBrush(color);
        AccentSoftBrush = FreezeBrush(Color.FromArgb(30, color.R, color.G, color.B));

        CardBorderBrush = CreateCardBorderBrush(tool);
        BarAccentBrush = CreateBarAccentBrush(tool);
    }

    public void UpdateFrom(ToolUsageReport report)
    {
        _lastReport = report;
        IsCardLoading = false;

        StatusText = report.StatusText;
        (StatusBgBrush, StatusFgBrush) = report.StatusText switch
        {
            "Active" => (FreezeBrush(Color.FromArgb(45, 16, 185, 129)), FreezeBrush(Color.FromRgb(110, 231, 183))),
            "Detected" => (FreezeBrush(Color.FromArgb(45, 59, 130, 246)), FreezeBrush(Color.FromRgb(147, 197, 253))),
            "Installed" => (FreezeBrush(Color.FromArgb(45, 245, 158, 11)), FreezeBrush(Color.FromRgb(253, 224, 71))),
            _ => (FreezeBrush(Color.FromArgb(40, 148, 163, 184)), FreezeBrush(Color.FromRgb(203, 213, 225)))
        };

        SubStatusText = !string.IsNullOrWhiteSpace(_liveAccountSummary)
            ? _liveAccountSummary
            : report.SubStatusText;

        // Session & Week token KPIs
        SessionTokensDisplay = UsageHelpers.FormatTokens(report.SessionTokens);
        SessionTokensSubtext = report.SessionTokens > 0
            ? "5h window"
            : (report.LatestConversationTokens > 0
                ? $"Last chat: {UsageHelpers.FormatTokens(report.LatestConversationTokens)}"
                : "5h window");
        SessionTokensTooltip = $"{report.SessionTokens:N0} tokens in the last 5h" +
            (report.LatestConversationTokens > 0
                ? $"\nLatest 24h chat: {report.LatestConversationTokens:N0} tokens"
                : "");

        WeekTokensDisplay = UsageHelpers.FormatTokens(report.WeekTokens);
        WeekTokensSubtext = report.SessionCount > 0
            ? $"{report.SessionCount:N0} chats · {UsageHelpers.FormatRelativeTime(report.LastActivityUtc)}"
            : "This week (7d)";
        WeekTokensTooltip = $"{report.WeekTokens:N0} tokens in the last 7 days";

        // 24h Hourly graph
        HourlyBuckets.Clear();
        foreach (var b in report.HourlyBuckets24h)
            HourlyBuckets.Add(b);

        long peakHour = report.HourlyBuckets24h.Count > 0 ? report.HourlyBuckets24h.Max(b => b.Tokens) : 0;
        HourlyChartSummary = peakHour > 0
            ? $"Peak {UsageHelpers.FormatTokens(peakHour)}/hr · 1h {UsageHelpers.FormatTokens(report.LastHourTokens)}"
            : "No activity in last 24h";

        // Pie chart (Weekly model share or token split)
        BuildPieSlices(report);

        // Quota bars + Estimated Hours Left
        IReadOnlyList<QuotaWindowInfo> activeWindows;
        if (_liveQuotaWindows is { Count: > 0 })
        {
            activeWindows = _liveQuotaWindows;
            QuotaStatusMessage = IsConnecting && !string.IsNullOrWhiteSpace(_connectingStatusMessage)
                ? _connectingStatusMessage
                : _liveQuotaStatus;
        }
        else if (HasLiveQuotaResult)
        {
            activeWindows = report.QuotaWindows;
            QuotaStatusMessage = IsConnecting && !string.IsNullOrWhiteSpace(_connectingStatusMessage)
                ? _connectingStatusMessage
                : (_liveQuotaStatus ?? report.QuotaStatusMessage);
        }
        else
        {
            activeWindows = report.QuotaWindows;
            QuotaStatusMessage = IsConnecting && !string.IsNullOrWhiteSpace(_connectingStatusMessage)
                ? _connectingStatusMessage
                : report.QuotaStatusMessage;
            QuotaBannerKind = activeWindows.Count > 0 ? QuotaBannerKind.None : QuotaBannerKind.Info;
        }

        ApplyQuotaWindows(activeWindows);
        UpdateEstimatedHoursLeft(activeWindows, report.LastHourTokens);

        SourceSummary = report.SourceSummary;
        SourcePath = report.SourcePath;
        Note = !report.HasUsageData && !report.IsInstalled
            ? $"No {DisplayName} installation or local logs found yet. Install or run {Subtitle} to begin tracking."
            : report.Note;

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    public void ApplyLiveQuota(
        bool isConnected,
        bool needsReconnect,
        bool isRateLimited,
        bool keepExistingOnFailure,
        string statusMessage,
        string? accountSummary,
        List<QuotaWindowInfo> windows)
    {
        HasLiveQuotaResult = true;
        IsCardLoading = false;
        IsAccountConnected = isConnected;
        NeedsReconnect = needsReconnect;

        if (!(keepExistingOnFailure && windows.Count == 0 && _liveQuotaWindows is { Count: > 0 }))
            _liveQuotaWindows = windows;

        _liveQuotaStatus = statusMessage;
        QuotaBannerKind = needsReconnect
            ? QuotaBannerKind.Error
            : isRateLimited || (windows.Count == 0 && statusMessage.Contains("failed", StringComparison.OrdinalIgnoreCase))
                ? QuotaBannerKind.Warning
                : QuotaBannerKind.Info;

        if (!string.IsNullOrWhiteSpace(accountSummary))
            _liveAccountSummary = accountSummary;
        else if (!isConnected)
            _liveAccountSummary = null;

        if (!IsConnecting)
            QuotaStatusMessage = _liveQuotaStatus;

        if (!string.IsNullOrWhiteSpace(_liveAccountSummary))
            SubStatusText = _liveAccountSummary;

        var activeWindows = _liveQuotaWindows ?? new List<QuotaWindowInfo>();
        ApplyQuotaWindows(activeWindows);
        UpdateEstimatedHoursLeft(activeWindows, _lastReport?.LastHourTokens ?? 0);
        NotifyDynamicProperties();
    }

    public void ClearLiveQuota(string disconnectedMessage)
    {
        HasLiveQuotaResult = false;
        IsCardLoading = false;
        IsAccountConnected = false;
        NeedsReconnect = false;
        _liveQuotaWindows = null;
        _liveQuotaStatus = disconnectedMessage;
        _liveAccountSummary = null;
        QuotaBannerKind = QuotaBannerKind.Info;

        if (!IsConnecting)
            QuotaStatusMessage = disconnectedMessage;

        var fallbackWindows = _lastReport?.QuotaWindows ?? new List<QuotaWindowInfo>();
        ApplyQuotaWindows(fallbackWindows);
        UpdateEstimatedHoursLeft(fallbackWindows, _lastReport?.LastHourTokens ?? 0);
        NotifyDynamicProperties();
    }

    public void SetConnectingState(bool isConnecting, string? message)
    {
        IsConnecting = isConnecting;
        _connectingStatusMessage = message;
        if (!string.IsNullOrWhiteSpace(message))
        {
            QuotaStatusMessage = message;
            QuotaBannerKind = QuotaBannerKind.Info;
        }
        NotifyDynamicProperties();
    }

    public void SetTransientQuotaMessage(string message, QuotaBannerKind kind = QuotaBannerKind.Warning)
    {
        _liveQuotaStatus = message;
        QuotaStatusMessage = message;
        QuotaBannerKind = kind;
        NotifyDynamicProperties();
    }

    public void RequestConnectOrCancel() => ConnectRequested?.Invoke();

    public void RequestDisconnect() => DisconnectRequested?.Invoke();

    public void OpenSourceFolder()
    {
        if (!CanOpenSource || SourcePath is null)
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = SourcePath,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open failures
        }
    }

    private void UpdateEstimatedHoursLeft(IEnumerable<QuotaWindowInfo> windows, long lastHourTokens)
    {
        var (display, subtext) = UsageHelpers.EstimateHoursLeft(windows, lastHourTokens);
        EstimatedHoursLeftDisplay = display;
        EstimatedHoursLeftSubtext = subtext;
        EstimatedHoursTooltip = $"Burn estimate: {display} ({subtext})\nLast 60m token burn: {lastHourTokens:N0} tokens/hr";
    }

    private void ApplyQuotaWindows(IEnumerable<QuotaWindowInfo> windows)
    {
        QuotaWindows.Clear();
        var ordered = windows
            .OrderByDescending(w => w.IsSessionWindow)
            .ThenByDescending(w => w.IsWeeklyWindow);

        foreach (var q in ordered)
        {
            double clamped = Math.Clamp(q.PercentLeft, 0, 100);
            Brush barBrush = clamped < 20
                ? LowRedBrush
                : clamped < 45
                    ? WarnAmberBrush
                    : BarAccentBrush;

            QuotaWindows.Add(new QuotaWindowViewModel
            {
                Label = q.Label,
                PercentLeftText = $"{clamped:0.#}% left",
                ResetText = q.ResetText,
                FillWidth = new GridLength(Math.Max(0.001, clamped), GridUnitType.Star),
                RestWidth = new GridLength(Math.Max(0.001, 100.0 - clamped), GridUnitType.Star),
                BarBrush = barBrush
            });
        }
    }

    private void BuildPieSlices(ToolUsageReport report)
    {
        PieSlices.Clear();
        var palette = GetPiePalette(Tool);

        var sourceModels = report.WeeklyModels.Count > 0 ? report.WeeklyModels : report.Models;
        long total = sourceModels.Sum(m => m.TotalTokens);

        if (total <= 0)
        {
            PieChartTitle = "WEEK SHARE";
            return;
        }

        if (sourceModels.Count >= 2)
        {
            PieChartTitle = report.WeeklyModels.Count > 0 ? "WEEK MODEL SHARE" : "MODEL SHARE";
            var top3 = sourceModels.Take(3).ToList();
            long otherTokens = sourceModels.Skip(3).Sum(m => m.TotalTokens);

            for (int i = 0; i < top3.Count; i++)
            {
                var m = top3[i];
                double pct = (double)m.TotalTokens / total * 100.0;
                var (fill, textBrush) = palette[i % palette.Length];
                PieSlices.Add(new PieSliceViewModel
                {
                    Label = ShortenModelName(m.Model),
                    Percent = pct,
                    PercentDisplay = $"{pct:0.#}%",
                    Tooltip = $"{m.Model}: {UsageHelpers.FormatTokens(m.TotalTokens)} ({pct:0.#}%)",
                    SliceBrush = fill,
                    LabelTextBrush = textBrush
                });
            }

            if (otherTokens > 0)
            {
                double pct = (double)otherTokens / total * 100.0;
                var (fill, textBrush) = palette[3];
                PieSlices.Add(new PieSliceViewModel
                {
                    Label = "Other",
                    Percent = pct,
                    PercentDisplay = $"{pct:0.#}%",
                    Tooltip = $"Other models: {UsageHelpers.FormatTokens(otherTokens)} ({pct:0.#}%)",
                    SliceBrush = fill,
                    LabelTextBrush = textBrush
                });
            }
            return;
        }

        // Single-model week: break down by Input / Cached / Output so pie chart shows meaningful proportions
        PieChartTitle = $"{ShortenModelName(sourceModels[0].Model).ToUpperInvariant()} SPLIT";
        long fresh = sourceModels.Sum(m => m.FreshInputTokens);
        long cached = sourceModels.Sum(m => m.CachedTokens);
        long output = sourceModels.Sum(m => m.OutputTokens);
        long splitTotal = Math.Max(1, fresh + cached + output);

        var parts = new (string Name, long Val)[]
        {
            ("Cached", cached),
            ("New Input", fresh),
            ("Output", output)
        };

        int idx = 0;
        foreach (var (name, val) in parts.Where(p => p.Val > 0).OrderByDescending(p => p.Val))
        {
            double pct = (double)val / splitTotal * 100.0;
            var (fill, textBrush) = palette[idx % palette.Length];
            PieSlices.Add(new PieSliceViewModel
            {
                Label = name,
                Percent = pct,
                PercentDisplay = $"{pct:0.#}%",
                Tooltip = $"{name}: {UsageHelpers.FormatTokens(val)} ({pct:0.#}%)",
                SliceBrush = fill,
                LabelTextBrush = textBrush
            });
            idx++;
        }
    }

    private void NotifyDynamicProperties()
    {
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SubStatusText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SubStatusVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsCardLoading)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(CardLoadingVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EstimatedHoursLeftDisplay)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EstimatedHoursLeftSubtext)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(EstimatedHoursTooltip)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaWindows)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaBarsVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaStatusMessage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaBannerKind)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaAlertVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaAlertBgBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaAlertBorderBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaAlertFgBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaStatusMessageVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaFooterVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsAccountConnected)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsConnecting)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(NeedsReconnect)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AuthButtonText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AuthButtonAutomationName)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AuthButtonBgBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(AuthButtonBorderBrush)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(DisconnectVisibility)));
    }

    private static string ShortenModelName(string model)
    {
        if (string.IsNullOrWhiteSpace(model))
            return "unknown";
        var s = model.Trim();
        if (s.StartsWith("claude-", StringComparison.OrdinalIgnoreCase))
            s = s["claude-".Length..];
        if (s.StartsWith("gemini-", StringComparison.OrdinalIgnoreCase))
            s = "g-" + s["gemini-".Length..];
        // Strip trailing 8-digit date suffix like -20251001
        if (s.Length > 9 && s[^9] == '-' && s[^8..].All(char.IsDigit))
            s = s[..^9];
        return s;
    }

    private static (Brush Fill, Brush TextBrush)[] GetPiePalette(ToolKind tool) => tool switch
    {
        ToolKind.Claude => new[]
        {
            (FreezeBrush(Color.FromRgb(255, 107, 26)), (Brush)Brushes.White),
            (FreezeBrush(Color.FromRgb(224, 122, 95)), Brushes.White),
            (FreezeBrush(Color.FromRgb(233, 180, 114)), FreezeBrush(Color.FromRgb(10, 10, 14))),
            (FreezeBrush(Color.FromRgb(252, 211, 77)), FreezeBrush(Color.FromRgb(10, 10, 14)))
        },
        ToolKind.Antigravity => new[]
        {
            (FreezeBrush(Color.FromRgb(41, 182, 246)), (Brush)Brushes.White),
            (FreezeBrush(Color.FromRgb(0, 71, 171)), Brushes.White),
            (FreezeBrush(Color.FromRgb(74, 222, 168)), FreezeBrush(Color.FromRgb(10, 10, 14))),
            (FreezeBrush(Color.FromRgb(255, 138, 128)), FreezeBrush(Color.FromRgb(10, 10, 14)))
        },
        _ => new[]
        {
            (FreezeBrush(Color.FromRgb(82, 82, 91)), (Brush)Brushes.White),
            (FreezeBrush(Color.FromRgb(244, 244, 245)), FreezeBrush(Color.FromRgb(10, 10, 14))),
            (FreezeBrush(Color.FromRgb(16, 232, 138)), FreezeBrush(Color.FromRgb(10, 10, 14))),
            (FreezeBrush(Color.FromRgb(5, 150, 105)), Brushes.White)
        }
    };

    private static Brush CreateCardBorderBrush(ToolKind tool)
    {
        var brush = tool switch
        {
            ToolKind.Claude => new LinearGradientBrush(
                Color.FromRgb(255, 75, 43),
                Color.FromRgb(245, 158, 11),
                new Point(0, 0),
                new Point(1, 1)),
            ToolKind.Antigravity => new LinearGradientBrush(
                Color.FromRgb(0, 229, 255),
                Color.FromRgb(37, 99, 235),
                new Point(0, 0),
                new Point(1, 1)),
            _ => new LinearGradientBrush(
                Color.FromRgb(134, 239, 172),
                Color.FromRgb(5, 150, 105),
                new Point(0, 0),
                new Point(1, 1))
        };
        brush.Freeze();
        return brush;
    }

    private static Brush CreateBarAccentBrush(ToolKind tool)
    {
        var brush = tool switch
        {
            ToolKind.Claude => new LinearGradientBrush(
                Color.FromRgb(255, 107, 26),
                Color.FromRgb(245, 158, 11),
                new Point(0, 0),
                new Point(1, 1)),
            ToolKind.Antigravity => new LinearGradientBrush(
                Color.FromRgb(41, 182, 246),
                Color.FromRgb(37, 99, 235),
                new Point(0, 0),
                new Point(1, 1)),
            _ => new LinearGradientBrush(
                Color.FromRgb(16, 232, 138),
                Color.FromRgb(5, 150, 105),
                new Point(0, 0),
                new Point(1, 1))
        };
        brush.Freeze();
        return brush;
    }

    private static Brush FreezeBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}

public sealed class DashboardViewModel : INotifyPropertyChanged
{
    private readonly UsageScannerService _scanner = new();
    private readonly ClaudeOAuthService _claudeOAuth = new();
    private readonly CodexOAuthService _codexOAuth = new();
    private bool _isScanning;
    private bool _isSyncingLiveQuotas;
    private bool _autoRefresh = true;

    private string? _lastClaudeTokenFingerprint;
    private DateTimeOffset? _claudeRateLimitedUntilUtc;
    private string? _lastCodexTokenFingerprint;
    private DateTimeOffset? _codexRateLimitedUntilUtc;

    private CancellationTokenSource? _claudeConnectCts;
    private CancellationTokenSource? _codexConnectCts;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ToolCardViewModel ClaudeCard { get; } = new(ToolKind.Claude, "Claude", "Claude Code", "#FF6B1A");
    public ToolCardViewModel GeminiCard { get; } = new(ToolKind.Antigravity, "Gemini", "Antigravity", "#29B6F6");
    public ToolCardViewModel ChatGptCard { get; } = new(ToolKind.Codex, "ChatGPT", "Codex", "#10E88A");

    public bool AutoRefresh
    {
        get => _autoRefresh;
        set
        {
            if (_autoRefresh != value)
            {
                _autoRefresh = value;
                OnPropertyChanged();
            }
        }
    }

    public bool IsScanning
    {
        get => _isScanning;
        private set
        {
            _isScanning = value;
            OnPropertyChanged();
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(BusyProgressVisibility));
        }
    }

    public bool IsBusy => _isScanning || _isSyncingLiveQuotas;
    public Visibility BusyProgressVisibility => IsBusy ? Visibility.Visible : Visibility.Collapsed;

    public string SummarySessionTokens { get; private set; } = "—";
    public string SummaryWeekTokens { get; private set; } = "—";
    public string SummaryActive { get; private set; } = "Idle";
    public string LastUpdatedText { get; private set; } = "Updating...";

    public async Task RefreshAsync(bool includeLiveOAuthQuota = false)
    {
        if (IsScanning)
            return;

        IsScanning = true;
        try
        {
            var snapshot = await _scanner.ScanAsync(TimeRange.SevenDays);

            foreach (var report in snapshot.Tools)
            {
                switch (report.Tool)
                {
                    case ToolKind.Claude:
                        ClaudeCard.UpdateFrom(report);
                        break;
                    case ToolKind.Antigravity:
                        GeminiCard.UpdateFrom(report);
                        break;
                    case ToolKind.Codex:
                        ChatGptCard.UpdateFrom(report);
                        break;
                }
            }

            long totalSession = snapshot.Tools.Sum(t => t.SessionTokens);
            long totalWeek = snapshot.Tools.Sum(t => t.WeekTokens);

            SummarySessionTokens = UsageHelpers.FormatTokens(totalSession);
            SummaryWeekTokens = UsageHelpers.FormatTokens(totalWeek);
            SummaryActive = snapshot.ActiveToolCount > 0
                ? $"{snapshot.ActiveToolCount} active"
                : "Idle";
            LastUpdatedText = $"Updated {snapshot.CapturedAt:h:mm:ss tt}";

            OnPropertyChanged(nameof(SummarySessionTokens));
            OnPropertyChanged(nameof(SummaryWeekTokens));
            OnPropertyChanged(nameof(SummaryActive));
            OnPropertyChanged(nameof(LastUpdatedText));
        }
        catch (Exception ex)
        {
            LastUpdatedText = $"Scan error: {ex.Message}";
            OnPropertyChanged(nameof(LastUpdatedText));
        }
        finally
        {
            IsScanning = false;
        }

        await SyncLiveOAuthQuotasAsync(refreshExisting: includeLiveOAuthQuota, ignoreRateLimit: includeLiveOAuthQuota);
    }

    public async Task SyncLiveOAuthQuotasAsync(bool refreshExisting = false, bool ignoreRateLimit = false)
    {
        if (_isSyncingLiveQuotas)
            return;

        _isSyncingLiveQuotas = true;
        OnPropertyChanged(nameof(IsBusy));
        OnPropertyChanged(nameof(BusyProgressVisibility));
        try
        {
            var claudeTask = SyncClaudeQuotaInternalAsync(refreshExisting, ignoreRateLimit);
            var codexTask = SyncCodexQuotaInternalAsync(refreshExisting, ignoreRateLimit);
            await Task.WhenAll(claudeTask, codexTask);
        }
        finally
        {
            _isSyncingLiveQuotas = false;
            OnPropertyChanged(nameof(IsBusy));
            OnPropertyChanged(nameof(BusyProgressVisibility));
        }
    }

    private async Task SyncClaudeQuotaInternalAsync(bool refreshExisting, bool ignoreRateLimit)
    {
        var account = await Task.Run(() => ClaudeOAuthService.ReadAccountSnapshot());
        bool tokenChanged = !string.Equals(_lastClaudeTokenFingerprint, account.TokenFingerprint, StringComparison.Ordinal);
        _lastClaudeTokenFingerprint = account.TokenFingerprint;

        if (!account.IsConnected)
        {
            _claudeRateLimitedUntilUtc = null;
            ClaudeCard.ClearLiveQuota("Connect your Claude account above to display live hourly & weekly % limits left.");
            return;
        }

        if (!refreshExisting && !tokenChanged && ClaudeCard.HasLiveQuotaResult)
            return;

        if (!ignoreRateLimit && !tokenChanged &&
            _claudeRateLimitedUntilUtc.HasValue && DateTimeOffset.UtcNow < _claudeRateLimitedUntilUtc.Value)
        {
            return;
        }

        var result = await _claudeOAuth.FetchUsageAsync(account);
        if (result.IsRateLimited)
            _claudeRateLimitedUntilUtc = result.RetryAfterUtc ?? DateTimeOffset.UtcNow.AddMinutes(2);
        else
            _claudeRateLimitedUntilUtc = null;

        ClaudeCard.ApplyLiveQuota(
            isConnected: result.IsConnected,
            needsReconnect: result.NeedsReconnect,
            isRateLimited: result.IsRateLimited,
            keepExistingOnFailure: result.IsRateLimited,
            statusMessage: result.StatusMessage,
            accountSummary: result.AccountSummary,
            windows: result.Windows);
    }

    private async Task SyncCodexQuotaInternalAsync(bool refreshExisting, bool ignoreRateLimit)
    {
        var account = await Task.Run(CodexOAuthService.ReadAccountSnapshot);
        bool tokenChanged = !string.Equals(_lastCodexTokenFingerprint, account.TokenFingerprint, StringComparison.Ordinal);
        _lastCodexTokenFingerprint = account.TokenFingerprint;

        if (!account.IsConnected)
        {
            _codexRateLimitedUntilUtc = null;
            ChatGptCard.ClearLiveQuota("Connect your ChatGPT account or run Codex to display live 5h & weekly % limits left.");
            return;
        }

        if (!refreshExisting && !tokenChanged && ChatGptCard.HasLiveQuotaResult)
            return;

        if (!ignoreRateLimit && !tokenChanged &&
            _codexRateLimitedUntilUtc.HasValue && DateTimeOffset.UtcNow < _codexRateLimitedUntilUtc.Value)
        {
            return;
        }

        var result = await _codexOAuth.FetchUsageAsync(account);
        if (result.IsRateLimited)
            _codexRateLimitedUntilUtc = result.RetryAfterUtc ?? DateTimeOffset.UtcNow.AddMinutes(2);
        else
            _codexRateLimitedUntilUtc = null;

        ChatGptCard.ApplyLiveQuota(
            isConnected: result.IsConnected,
            needsReconnect: result.NeedsReconnect,
            isRateLimited: result.IsRateLimited,
            keepExistingOnFailure: result.IsRateLimited,
            statusMessage: result.StatusMessage,
            accountSummary: result.AccountSummary,
            windows: result.Windows);
    }

    public async Task ConnectOrCancelClaudeAsync(
        Func<string?, Task<string?>> promptCodeAsync,
        Func<Task<bool>> confirmInstallCliAsync)
    {
        if (_claudeConnectCts is not null)
        {
            _claudeConnectCts.Cancel();
            return;
        }

        var cts = new CancellationTokenSource();
        _claudeConnectCts = cts;
        var progress = new Progress<string>(msg => ClaudeCard.SetConnectingState(true, msg));

        try
        {
            ClaudeCard.SetConnectingState(true, "Checking Claude Code CLI...");
            var cliPath = await Task.Run(ClaudeOAuthService.FindClaudeCliPath, cts.Token);

            if (cliPath is null)
            {
                if (!await confirmInstallCliAsync())
                {
                    ClaudeCard.SetConnectingState(false, null);
                    return;
                }

                if (!await _claudeOAuth.InstallCliAsync(progress, cts.Token))
                {
                    ClaudeCard.SetConnectingState(false, null);
                    ClaudeCard.SetTransientQuotaMessage("Could not install Claude Code CLI.");
                    return;
                }

                cliPath = await Task.Run(ClaudeOAuthService.FindClaudeCliPath, cts.Token);
                if (cliPath is null)
                {
                    ClaudeCard.SetConnectingState(false, null);
                    ClaudeCard.SetTransientQuotaMessage("Claude Code CLI installed, executable not found.");
                    return;
                }
            }

            var (success, message) = await _claudeOAuth.ConnectAsync(cliPath, progress, promptCodeAsync, cts.Token);
            ClaudeCard.SetConnectingState(false, null);

            if (success)
            {
                _claudeRateLimitedUntilUtc = null;
                _lastClaudeTokenFingerprint = null;
                await RefreshAsync(includeLiveOAuthQuota: true);
            }
            else
            {
                ClaudeCard.SetTransientQuotaMessage(message);
            }
        }
        catch (OperationCanceledException)
        {
            ClaudeCard.SetConnectingState(false, null);
            ClaudeCard.SetTransientQuotaMessage("Claude sign-in cancelled.");
        }
        finally
        {
            if (ReferenceEquals(_claudeConnectCts, cts))
                _claudeConnectCts = null;
            cts.Dispose();
        }
    }

    public async Task DisconnectClaudeAsync(Func<string?, Task<bool>> confirmDisconnectAsync)
    {
        var account = await Task.Run(() => ClaudeOAuthService.ReadAccountSnapshot());
        if (!account.IsConnected)
            return;

        if (!await confirmDisconnectAsync(account.Email ?? account.AccountSummary))
            return;

        await _claudeOAuth.DisconnectAsync();
        _claudeRateLimitedUntilUtc = null;
        _lastClaudeTokenFingerprint = null;
        await RefreshAsync(includeLiveOAuthQuota: false);
    }

    public async Task ConnectOrCancelCodexAsync(Func<Task<bool>> confirmInstallCliAsync)
    {
        if (_codexConnectCts is not null)
        {
            _codexConnectCts.Cancel();
            return;
        }

        var cts = new CancellationTokenSource();
        _codexConnectCts = cts;
        try
        {
            ChatGptCard.SetConnectingState(true, "Checking Codex CLI...");
            var cliPath = await Task.Run(CodexOAuthService.FindCodexCliPath, cts.Token);

            if (cliPath is null)
            {
                if (!await confirmInstallCliAsync())
                {
                    ChatGptCard.SetConnectingState(false, null);
                    return;
                }

                ChatGptCard.SetConnectingState(true, "Installing Codex CLI...");
                if (!await _codexOAuth.InstallCliAsync(cts.Token))
                {
                    ChatGptCard.SetConnectingState(false, null);
                    ChatGptCard.SetTransientQuotaMessage("Could not install Codex CLI.");
                    return;
                }

                cliPath = await Task.Run(CodexOAuthService.FindCodexCliPath, cts.Token);
                if (cliPath is null)
                {
                    ChatGptCard.SetConnectingState(false, null);
                    ChatGptCard.SetTransientQuotaMessage("Codex CLI installed, executable not found.");
                    return;
                }
            }

            ChatGptCard.SetConnectingState(true, "Opening browser for ChatGPT sign-in...");
            var (success, message) = await _codexOAuth.ConnectAsync(cliPath, cts.Token);
            ChatGptCard.SetConnectingState(false, null);

            if (success)
            {
                _codexRateLimitedUntilUtc = null;
                _lastCodexTokenFingerprint = null;
                await RefreshAsync(includeLiveOAuthQuota: true);
            }
            else
            {
                ChatGptCard.SetTransientQuotaMessage(message);
            }
        }
        catch (OperationCanceledException)
        {
            ChatGptCard.SetConnectingState(false, null);
            ChatGptCard.SetTransientQuotaMessage("ChatGPT sign-in cancelled.");
        }
        finally
        {
            if (ReferenceEquals(_codexConnectCts, cts))
                _codexConnectCts = null;
            cts.Dispose();
        }
    }

    public async Task DisconnectCodexAsync(Func<string?, Task<bool>> confirmDisconnectAsync)
    {
        var account = await Task.Run(CodexOAuthService.ReadAccountSnapshot);
        if (!account.IsConnected)
            return;

        if (!await confirmDisconnectAsync("your ChatGPT / Codex account"))
            return;

        await _codexOAuth.DisconnectAsync();
        _codexRateLimitedUntilUtc = null;
        _lastCodexTokenFingerprint = null;
        await RefreshAsync(includeLiveOAuthQuota: false);
    }

    public void CancelPendingOperations()
    {
        try { _claudeConnectCts?.Cancel(); } catch { }
        try { _codexConnectCts?.Cancel(); } catch { }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
