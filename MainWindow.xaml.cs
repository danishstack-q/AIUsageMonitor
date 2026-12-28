using System.Windows;
using System.Windows.Threading;
using AIUsageMonitor.Controls;
using AIUsageMonitor.ViewModels;

namespace AIUsageMonitor;

public partial class MainWindow : Window
{
    private readonly DashboardViewModel _vm = new();
    private readonly DispatcherTimer _localTimer = new();
    private readonly DispatcherTimer _oauthQuotaTimer = new();

    public MainWindow()
    {
        InitializeComponent();
        DataContext = _vm;

        _vm.ClaudeCard.ConnectRequested += async () =>
            await _vm.ConnectOrCancelClaudeAsync(PromptClaudeCodeAsync, ConfirmInstallClaudeCliAsync);
        _vm.ClaudeCard.DisconnectRequested += async () =>
            await _vm.DisconnectClaudeAsync(ConfirmDisconnectAsync);

        _vm.ChatGptCard.ConnectRequested += async () =>
            await _vm.ConnectOrCancelCodexAsync(ConfirmInstallCodexCliAsync);
        _vm.ChatGptCard.DisconnectRequested += async () =>
            await _vm.DisconnectCodexAsync(ConfirmDisconnectAsync);

        _localTimer.Interval = TimeSpan.FromSeconds(30);
        _localTimer.Tick += async (_, _) =>
        {
            if (_vm.AutoRefresh)
                await _vm.RefreshAsync(includeLiveOAuthQuota: false);
        };

        _oauthQuotaTimer.Interval = TimeSpan.FromMinutes(5);
        _oauthQuotaTimer.Tick += async (_, _) =>
        {
            if (_vm.AutoRefresh)
                await _vm.SyncLiveOAuthQuotasAsync(refreshExisting: true, ignoreRateLimit: false);
        };

        Loaded += async (_, _) =>
        {
            await _vm.RefreshAsync(includeLiveOAuthQuota: true);
            _localTimer.Start();
            _oauthQuotaTimer.Start();
        };

        Closed += (_, _) =>
        {
            _localTimer.Stop();
            _oauthQuotaTimer.Stop();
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

    private Task<bool> ConfirmInstallCodexCliAsync()
    {
        var res = MessageBox.Show(
            this,
            "Codex CLI is needed to sign in with your ChatGPT account.\n\nInstall Codex CLI now (official installer from chatgpt.com/codex/install.ps1) and connect your account?",
            "Connect ChatGPT Account",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        return Task.FromResult(res == MessageBoxResult.Yes);
    }

    private Task<bool> ConfirmDisconnectAsync(string? accountLabel)
    {
        var target = string.IsNullOrWhiteSpace(accountLabel)
            ? "your connected account"
            : accountLabel;

        var res = MessageBox.Show(
            this,
            $"Sign out of {target} on this PC?",
            "Disconnect Account",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);
        return Task.FromResult(res == MessageBoxResult.Yes);
    }

    private async void Refresh_Click(object sender, RoutedEventArgs e) =>
        await _vm.RefreshAsync(includeLiveOAuthQuota: true);
}
