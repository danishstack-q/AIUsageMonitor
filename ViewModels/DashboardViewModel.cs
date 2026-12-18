using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using AIUsageMonitor.Models;
using AIUsageMonitor.Services;

namespace AIUsageMonitor.ViewModels;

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
    public event PropertyChangedEventHandler? PropertyChanged;

    public ToolKind Tool { get; }
    public string DisplayName { get; }
    public Brush AccentBrush { get; }
    public Brush AccentSoftBrush { get; }

    public string StatusText { get; private set; } = "Scanning...";
    public Brush StatusBgBrush { get; private set; } = Brushes.Transparent;
    public Brush StatusFgBrush { get; private set; } = Brushes.White;
    public string? SubStatusText { get; private set; }
    public Visibility SubStatusVisibility => string.IsNullOrWhiteSpace(SubStatusText) ? Visibility.Collapsed : Visibility.Visible;

    public ObservableCollection<QuotaWindowViewModel> QuotaWindows { get; } = new();
    public Visibility QuotaBarsVisibility => QuotaWindows.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string? QuotaStatusMessage { get; private set; }
    public Visibility QuotaStatusMessageVisibility => QuotaWindows.Count == 0 && !string.IsNullOrWhiteSpace(QuotaStatusMessage)
        ? Visibility.Visible
        : Visibility.Collapsed;
    public string? WebUsageUrl { get; private set; }
    public Visibility WebUsageVisibility => !string.IsNullOrWhiteSpace(WebUsageUrl) ? Visibility.Visible : Visibility.Collapsed;
    public event Action? OpenClaudeBrowserRequested;

    public string TotalTokensDisplay { get; private set; } = "0";
    public string TotalTokensExact { get; private set; } = "0 tokens";
    public string FreshInputDisplay { get; private set; } = "0";
    public string CachedDisplay { get; private set; } = "0";
    public string OutputDisplay { get; private set; } = "0";
    public string SessionsTurnsDisplay { get; private set; } = "0 sessions · 0 turns";
    public string TopModelDisplay { get; private set; } = "—";
    public string LastActivityDisplay { get; private set; } = "Never";
    public string SourceSummary { get; private set; } = "";
    public string? SourcePath { get; private set; }
    public bool CanOpenSource => !string.IsNullOrWhiteSpace(SourcePath) && Directory.Exists(SourcePath);
    public Visibility OpenSourceVisibility => CanOpenSource ? Visibility.Visible : Visibility.Collapsed;
    public string? Note { get; private set; }
    public Visibility NoteVisibility => string.IsNullOrWhiteSpace(Note) ? Visibility.Collapsed : Visibility.Visible;

    // Split bar grid star lengths
    public GridLength FreshBarWidth { get; private set; } = new(1, GridUnitType.Star);
    public GridLength CachedBarWidth { get; private set; } = new(0, GridUnitType.Star);
    public GridLength OutputBarWidth { get; private set; } = new(0, GridUnitType.Star);
    public Visibility BarVisibility { get; private set; } = Visibility.Collapsed;

    public ToolCardViewModel(ToolKind tool, string displayName, string accentHex)
    {
        Tool = tool;
        DisplayName = displayName;
        var color = (Color)ColorConverter.ConvertFromString(accentHex);
        AccentBrush = new SolidColorBrush(color);
        AccentBrush.Freeze();
        var soft = Color.FromArgb(34, color.R, color.G, color.B);
        AccentSoftBrush = new SolidColorBrush(soft);
        AccentSoftBrush.Freeze();
    }

    public void UpdateFrom(ToolUsageReport report)
    {
        StatusText = report.StatusText;
        (StatusBgBrush, StatusFgBrush) = report.StatusText switch
        {
            "Active" => (FreezeBrush(Color.FromArgb(45, 16, 185, 129)), FreezeBrush(Color.FromRgb(52, 211, 153))),
            "Detected" => (FreezeBrush(Color.FromArgb(45, 59, 130, 246)), FreezeBrush(Color.FromRgb(96, 165, 250))),
            "Installed" => (FreezeBrush(Color.FromArgb(45, 245, 158, 11)), FreezeBrush(Color.FromRgb(251, 191, 36))),
            _ => (FreezeBrush(Color.FromArgb(40, 148, 163, 184)), FreezeBrush(Color.FromRgb(148, 163, 184)))
        };

        SubStatusText = report.SubStatusText;
        if (_liveWebResult is null)
        {
            QuotaStatusMessage = report.QuotaStatusMessage;
            ApplyQuotaWindows(report.QuotaWindows);
        }
        else
        {
            QuotaStatusMessage = _liveWebResult.StatusMessage;
            ApplyQuotaWindows(_liveWebResult.Windows);
        }
        WebUsageUrl = report.WebUsageUrl;

        TotalTokensDisplay = UsageHelpers.FormatTokens(report.TotalTokens);
        TotalTokensExact = $"{report.TotalTokens:N0} total tokens";
        FreshInputDisplay = UsageHelpers.FormatTokens(report.FreshInputTokens);
        CachedDisplay = UsageHelpers.FormatTokens(report.CachedTokens);
        OutputDisplay = UsageHelpers.FormatTokens(report.OutputTokens);
        SessionsTurnsDisplay = $"{report.SessionCount:N0} sessions · {report.TurnCount:N0} turns";
        TopModelDisplay = report.TopModel;
        LastActivityDisplay = UsageHelpers.FormatRelativeTime(report.LastActivityUtc);
        SourceSummary = report.SourceSummary;
        SourcePath = report.SourcePath;
        Note = report.Note;

        long total = report.TotalTokens;
        if (total > 0)
        {
            BarVisibility = Visibility.Visible;
            FreshBarWidth = new GridLength(Math.Max(0.01, (double)report.FreshInputTokens / total), GridUnitType.Star);
            CachedBarWidth = new GridLength(Math.Max(0.0, (double)report.CachedTokens / total), GridUnitType.Star);
            OutputBarWidth = new GridLength(Math.Max(0.01, (double)report.OutputTokens / total), GridUnitType.Star);
        }
        else
        {
            BarVisibility = Visibility.Collapsed;
            FreshBarWidth = new GridLength(1, GridUnitType.Star);
            CachedBarWidth = new GridLength(0, GridUnitType.Star);
            OutputBarWidth = new GridLength(0, GridUnitType.Star);
        }

        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
    }

    private ClaudeWebParseResult? _liveWebResult;

    public void ApplyLiveWebResult(ClaudeWebParseResult result)
    {
        _liveWebResult = result;
        QuotaStatusMessage = result.StatusMessage;
        if (result.Windows.Count > 0)
            SubStatusText = result.StatusMessage;
        ApplyQuotaWindows(result.Windows);
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SubStatusText)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SubStatusVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaWindows)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaBarsVisibility)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaStatusMessage)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(QuotaStatusMessageVisibility)));
    }

    private void ApplyQuotaWindows(IEnumerable<QuotaWindowInfo> windows)
    {
        QuotaWindows.Clear();
        foreach (var q in windows)
        {
            double clamped = Math.Clamp(q.PercentLeft, 0, 100);
            var barColor = clamped >= 50
                ? Color.FromRgb(16, 185, 129)
                : clamped >= 20
                    ? Color.FromRgb(245, 158, 11)
                    : Color.FromRgb(239, 68, 68);
            QuotaWindows.Add(new QuotaWindowViewModel
            {
                Label = q.Label,
                PercentLeftText = $"{clamped:0.#}% left",
                ResetText = q.ResetText,
                FillWidth = new GridLength(Math.Max(0.001, clamped), GridUnitType.Star),
                RestWidth = new GridLength(Math.Max(0.001, 100.0 - clamped), GridUnitType.Star),
                BarBrush = FreezeBrush(barColor)
            });
        }
    }

    public void OpenUsagePage()
    {
        if (string.IsNullOrWhiteSpace(WebUsageUrl))
            return;

        if (WebUsageUrl.StartsWith("internal://", StringComparison.OrdinalIgnoreCase))
        {
            OpenClaudeBrowserRequested?.Invoke();
            return;
        }

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = WebUsageUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open failures
        }
    }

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

    private static Brush FreezeBrush(Color color)
    {
        var b = new SolidColorBrush(color);
        b.Freeze();
        return b;
    }
}

public sealed class ModelRowViewModel
{
    public ToolKind Tool { get; init; }
    public string ToolName { get; init; } = "";
    public Brush ToolDotBrush { get; init; } = Brushes.Gray;
    public string Model { get; init; } = "";
    public string Turns { get; init; } = "";
    public string FreshInput { get; init; } = "";
    public string Cached { get; init; } = "";
    public string Output { get; init; } = "";
    public string Total { get; init; } = "";
}

public sealed class DashboardViewModel : INotifyPropertyChanged
{
    private readonly UsageScannerService _scanner = new();
    private TimeRange _selectedRange = TimeRange.ThirtyDays;
    private bool _isScanning;
    private bool _autoRefresh = true;

    public event PropertyChangedEventHandler? PropertyChanged;

    public ToolCardViewModel ClaudeCard { get; } = new(ToolKind.Claude, "Claude", "#D97757");
    public ToolCardViewModel AntigravityCard { get; } = new(ToolKind.Antigravity, "Antigravity", "#4F8CFF");
    public ToolCardViewModel CodexCard { get; } = new(ToolKind.Codex, "Codex", "#10B981");

    public ObservableCollection<ModelRowViewModel> TopModels { get; } = new();

    public TimeRange SelectedRange
    {
        get => _selectedRange;
        set
        {
            if (_selectedRange != value)
            {
                _selectedRange = value;
                OnPropertyChanged();
                OnPropertyChanged(nameof(IsTodaySelected));
                OnPropertyChanged(nameof(IsSevenDaysSelected));
                OnPropertyChanged(nameof(IsThirtyDaysSelected));
                OnPropertyChanged(nameof(IsAllTimeSelected));
                _ = RefreshAsync();
            }
        }
    }

    public bool IsTodaySelected => SelectedRange == TimeRange.Today;
    public bool IsSevenDaysSelected => SelectedRange == TimeRange.SevenDays;
    public bool IsThirtyDaysSelected => SelectedRange == TimeRange.ThirtyDays;
    public bool IsAllTimeSelected => SelectedRange == TimeRange.AllTime;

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
        }
    }

    public string SummaryTotalTokens { get; private set; } = "—";
    public string SummarySplit { get; private set; } = "Scanning local usage logs...";
    public string SummarySessions { get; private set; } = "0 sessions";
    public string SummaryActive { get; private set; } = "0 active";
    public string LastUpdatedText { get; private set; } = "Updating...";
    public Visibility EmptyModelsVisibility => TopModels.Count == 0 ? Visibility.Visible : Visibility.Collapsed;

    public async Task RefreshAsync()
    {
        if (IsScanning)
            return;

        IsScanning = true;
        try
        {
            var snapshot = await _scanner.ScanAsync(SelectedRange);

            foreach (var report in snapshot.Tools)
            {
                switch (report.Tool)
                {
                    case ToolKind.Claude:
                        ClaudeCard.UpdateFrom(report);
                        break;
                    case ToolKind.Antigravity:
                        AntigravityCard.UpdateFrom(report);
                        break;
                    case ToolKind.Codex:
                        CodexCard.UpdateFrom(report);
                        break;
                }
            }

            SummaryTotalTokens = UsageHelpers.FormatTokens(snapshot.TotalTokens);
            SummarySplit = $"Input {UsageHelpers.FormatTokens(snapshot.TotalFreshInput)}  ·  Cached {UsageHelpers.FormatTokens(snapshot.TotalCached)}  ·  Output {UsageHelpers.FormatTokens(snapshot.TotalOutput)}";
            SummarySessions = $"{snapshot.TotalSessions:N0} sessions · {snapshot.TotalTurns:N0} turns";
            SummaryActive = snapshot.ActiveToolCount > 0
                ? $"{snapshot.ActiveToolCount} active now"
                : "Idle";
            LastUpdatedText = $"Updated {snapshot.CapturedAt:h:mm:ss tt}";

            TopModels.Clear();
            var allModels = snapshot.Tools
                .SelectMany(t => t.Models.Select(m => (Tool: t, Model: m)))
                .OrderByDescending(x => x.Model.TotalTokens)
                .ThenByDescending(x => x.Model.Turns)
                .Take(12);

            foreach (var item in allModels)
            {
                var color = (Color)ColorConverter.ConvertFromString(item.Tool.AccentColorHex);
                var brush = new SolidColorBrush(color);
                brush.Freeze();
                TopModels.Add(new ModelRowViewModel
                {
                    Tool = item.Tool.Tool,
                    ToolName = item.Tool.DisplayName,
                    ToolDotBrush = brush,
                    Model = item.Model.Model,
                    Turns = item.Model.Turns > 0 ? item.Model.Turns.ToString("N0") : "—",
                    FreshInput = UsageHelpers.FormatTokens(item.Model.FreshInputTokens),
                    Cached = UsageHelpers.FormatTokens(item.Model.CachedTokens),
                    Output = UsageHelpers.FormatTokens(item.Model.OutputTokens),
                    Total = UsageHelpers.FormatTokens(item.Model.TotalTokens)
                });
            }

            OnPropertyChanged(nameof(SummaryTotalTokens));
            OnPropertyChanged(nameof(SummarySplit));
            OnPropertyChanged(nameof(SummarySessions));
            OnPropertyChanged(nameof(SummaryActive));
            OnPropertyChanged(nameof(LastUpdatedText));
            OnPropertyChanged(nameof(EmptyModelsVisibility));
        }
        catch (Exception ex)
        {
            SummarySplit = $"Scan error: {ex.Message}";
            LastUpdatedText = "Scan failed";
            OnPropertyChanged(nameof(SummarySplit));
            OnPropertyChanged(nameof(LastUpdatedText));
        }
        finally
        {
            IsScanning = false;
        }
    }

    private void OnPropertyChanged([CallerMemberName] string? name = null) =>
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
