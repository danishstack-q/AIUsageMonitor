using System.IO;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using AIUsageMonitor.Models;
using AIUsageMonitor.Services;
using AIUsageMonitor.ViewModels;
using Microsoft.Web.WebView2.Core;

namespace AIUsageMonitor;

public partial class MainWindow : Window
{
    private const string ClaudeUsageUrl = "https://claude.ai/settings/usage";

    private readonly DashboardViewModel _vm = new();
    private readonly DispatcherTimer _localTimer = new();
    private readonly DispatcherTimer _claudeWebTimer = new();
    private bool _webViewReady;

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.ClaudeCard.OpenClaudeBrowserRequested += ShowClaudeBrowserTab;

        _localTimer.Interval = TimeSpan.FromSeconds(30);
        _localTimer.Tick += async (_, _) =>
        {
            if (_vm.AutoRefresh)
                await _vm.RefreshAsync();
        };

        _claudeWebTimer.Interval = TimeSpan.FromMinutes(5);
        _claudeWebTimer.Tick += (_, _) =>
        {
            if (_vm.AutoRefresh && _webViewReady)
                ReloadClaudeUsagePage();
        };

        Loaded += async (_, _) =>
        {
            await _vm.RefreshAsync();
            _localTimer.Start();
            await InitializeWebViewAsync();
            _claudeWebTimer.Start();
        };
    }

    private async Task InitializeWebViewAsync()
    {
        try
        {
            var userDataDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIUsageMonitor",
                "WebView2");
            Directory.CreateDirectory(userDataDir);

            var env = await CoreWebView2Environment.CreateAsync(null, userDataDir);
            await ClaudeWebView.EnsureCoreWebView2Async(env);

            ClaudeWebView.CoreWebView2.NavigationCompleted += async (_, args) =>
            {
                if (!args.IsSuccess)
                {
                    BrowserStatusText.Text = $"Load failed ({args.WebErrorStatus}) — will retry every 5m.";
                    return;
                }

                var currentUrl = ClaudeWebView.CoreWebView2.Source ?? "";
                BrowserStatusText.Text = $"Loaded: {currentUrl}";

                // Allow SPA content to render before reading visible text
                await Task.Delay(2500);
                await ExtractClaudeUsageFromWebViewAsync();
            };

            _webViewReady = true;
            ClaudeWebView.CoreWebView2.Navigate(ClaudeUsageUrl);
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = $"WebView2 error: {ex.Message}";
        }
    }

    private void ReloadClaudeUsagePage()
    {
        if (!_webViewReady || ClaudeWebView.CoreWebView2 is null)
            return;

        try
        {
            var current = ClaudeWebView.CoreWebView2.Source ?? "";
            if (current.Contains("claude.ai/settings/usage", StringComparison.OrdinalIgnoreCase))
                ClaudeWebView.CoreWebView2.Reload();
            else
                ClaudeWebView.CoreWebView2.Navigate(ClaudeUsageUrl);
        }
        catch
        {
            // Ignore reload failures
        }
    }

    private async Task ExtractClaudeUsageFromWebViewAsync()
    {
        if (!_webViewReady || ClaudeWebView.CoreWebView2 is null)
            return;

        try
        {
            var currentUrl = ClaudeWebView.CoreWebView2.Source ?? "";
            var rawJson = await ClaudeWebView.CoreWebView2.ExecuteScriptAsync("document.body ? document.body.innerText : ''");
            var pageText = JsonSerializer.Deserialize<string>(rawJson) ?? "";

            var parsed = ClaudeWebUsageParser.Parse(pageText);

            // If user just finished signing in on another claude.ai page, jump to /settings/usage automatically
            if (!parsed.NeedsLogin &&
                parsed.Windows.Count == 0 &&
                currentUrl.Contains("claude.ai", StringComparison.OrdinalIgnoreCase) &&
                !currentUrl.Contains("/settings/usage", StringComparison.OrdinalIgnoreCase) &&
                !currentUrl.Contains("/login", StringComparison.OrdinalIgnoreCase))
            {
                ClaudeWebView.CoreWebView2.Navigate(ClaudeUsageUrl);
                return;
            }

            _vm.ClaudeCard.ApplyLiveWebResult(parsed);
            BrowserStatusText.Text = parsed.Windows.Count > 0
                ? $"Synced {parsed.Windows.Count} limit(s) at {DateTimeOffset.Now:h:mm:ss tt} (next auto-sync in 5m)"
                : parsed.StatusMessage;
        }
        catch (Exception ex)
        {
            BrowserStatusText.Text = $"Sync read error: {ex.Message}";
        }
    }

    private void ShowOverviewTab()
    {
        OverviewTab.IsChecked = true;
        ClaudeBrowserTab.IsChecked = false;
        OverviewPanel.Visibility = Visibility.Visible;
        ClaudeBrowserPanel.Visibility = Visibility.Collapsed;
    }

    private void ShowClaudeBrowserTab()
    {
        OverviewTab.IsChecked = false;
        ClaudeBrowserTab.IsChecked = true;
        OverviewPanel.Visibility = Visibility.Collapsed;
        ClaudeBrowserPanel.Visibility = Visibility.Visible;
    }

    private void OverviewTab_Click(object sender, RoutedEventArgs e) => ShowOverviewTab();

    private void ClaudeBrowserTab_Click(object sender, RoutedEventArgs e) => ShowClaudeBrowserTab();

    private void BrowserGoUsage_Click(object sender, RoutedEventArgs e)
    {
        if (_webViewReady && ClaudeWebView.CoreWebView2 is not null)
            ClaudeWebView.CoreWebView2.Navigate(ClaudeUsageUrl);
    }

    private async void BrowserSyncNow_Click(object sender, RoutedEventArgs e) =>
        await ExtractClaudeUsageFromWebViewAsync();

    private async void Refresh_Click(object sender, RoutedEventArgs e)
    {
        await _vm.RefreshAsync();
        if (_webViewReady)
            ReloadClaudeUsagePage();
    }

    private void RangeToday_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.Today;

    private void RangeSevenDays_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.SevenDays;

    private void RangeThirtyDays_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.ThirtyDays;

    private void RangeAllTime_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.AllTime;
}
