using System.Windows;
using System.Windows.Threading;
using AIUsageMonitor.Controls;
using AIUsageMonitor.Models;
using AIUsageMonitor.ViewModels;

namespace AIUsageMonitor;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel _vm = new();
    private readonly DispatcherTimer _localTimer = new();
    private readonly DispatcherTimer _claudeQuotaTimer = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.ClaudeCard.ClaudeConnectRequested += async () =>
            await _vm.ConnectOrCancelClaudeAsync(PromptClaudeCodeAsync, ConfirmInstallClaudeCliAsync);

        _vm.ClaudeCard.ClaudeDisconnectRequested += async () =>
            await _vm.DisconnectClaudeAsync(ConfirmDisconnectClaudeAsync);

        _localTimer.Interval = TimeSpan.FromSeconds(30);
        _localTimer.Tick += async (_, _) =>
        {
            if (_vm.AutoRefresh)
                await _vm.RefreshAsync(includeLiveClaudeQuota: false);
        };

        _claudeQuotaTimer.Interval = TimeSpan.FromMinutes(5);
        _claudeQuotaTimer.Tick += async (_, _) =>
        {
            if (_vm.AutoRefresh)
                await _vm.RefreshClaudeQuotaAsync(force: false);
        };

        Loaded += async (_, _) =>
        {
            await _vm.RefreshAsync(includeLiveClaudeQuota: true);
            _localTimer.Start();
            _claudeQuotaTimer.Start();
        };

        Closed += (_, _) =>
        {
            _localTimer.Stop();
            _claudeQuotaTimer.Stop();
            _vm.CancelPendingOperations();
        };
    }

    private Task<string?> PromptClaudeCodeAsync(string? signInUrl)
    {
        var dlg = new ClaudeCodeDialog(signInUrl) { Owner = this };
        return Task.FromResult(dlg.ShowDialog() == true ? dlg.EnteredCode : null);
    }

    private Task<bool> ConfirmInstallClaudeCliAsync()
    {
        var res = MessageBox.Show(
            this,
            "Claude Code CLI is needed to sign in via Anthropic OAuth.\n\nInstall Claude Code now (official installer from claude.ai/install.ps1) and connect your account?",
            "Connect Claude Account",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        return Task.FromResult(res == MessageBoxResult.Yes);
    }

    private Task<bool> ConfirmDisconnectClaudeAsync(string? accountLabel)
    {
        var target = string.IsNullOrWhiteSpace(accountLabel)
            ? "your connected Claude account"
            : accountLabel;

        var res = MessageBox.Show(
            this,
            $"Sign out of {target} on this PC?",
            "Disconnect Claude Account",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        return Task.FromResult(res == MessageBoxResult.Yes);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await _vm.RefreshAsync(includeLiveClaudeQuota: true);

    private void RangeToday_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.Today;

    private void RangeSevenDays_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.SevenDays;

    private void RangeThirtyDays_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.ThirtyDays;

    private void RangeAllTime_Click(object sender, RoutedEventArgs e) =>
        _vm.SelectedRange = TimeRange.AllTime;
}
