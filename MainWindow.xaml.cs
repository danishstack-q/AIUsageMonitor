using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using AIUsageMonitor.Controls;
using AIUsageMonitor.Services;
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
        WindowBackdropHelper.ApplyWindows11Chrome(this);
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
            ApplyResponsiveLayout(ActualWidth);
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

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) =>
        ApplyResponsiveLayout(e.NewSize.Width);

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5 || (e.Key == Key.R && (Keyboard.Modifiers & ModifierKeys.Control) == ModifierKeys.Control))
        {
            e.Handled = true;
            await _vm.RefreshAsync(includeLiveOAuthQuota: true);
        }
    }

    private void ApplyResponsiveLayout(double width)
    {
        if (width <= 0)
            return;

        // Adapt header actions wrapping below 920px so summary + controls never collide with title
        if (width < 920)
        {
            Grid.SetRow(HeaderActionsPanel, 1);
            Grid.SetColumn(HeaderActionsPanel, 0);
            Grid.SetColumnSpan(HeaderActionsPanel, 2);
            HeaderActionsPanel.HorizontalAlignment = HorizontalAlignment.Left;
            HeaderActionsPanel.Margin = new Thickness(0, 10, 0, 0);
        }
        else
        {
            Grid.SetRow(HeaderActionsPanel, 0);
            Grid.SetColumn(HeaderActionsPanel, 1);
            Grid.SetColumnSpan(HeaderActionsPanel, 1);
            HeaderActionsPanel.HorizontalAlignment = HorizontalAlignment.Right;
            HeaderActionsPanel.Margin = new Thickness(0);
        }

        // Adapt 3-card layout across wide / medium / compact widths
        if (width >= 980)
        {
            Col0.Width = new GridLength(1, GridUnitType.Star);
            GapCol1.Width = new GridLength(16);
            Col2.Width = new GridLength(1, GridUnitType.Star);
            GapCol3.Width = new GridLength(16);
            Col4.Width = new GridLength(1, GridUnitType.Star);

            Grid.SetRow(ClaudeCardControl, 0);
            Grid.SetColumn(ClaudeCardControl, 0);
            Grid.SetColumnSpan(ClaudeCardControl, 1);

            Grid.SetRow(GeminiCardControl, 0);
            Grid.SetColumn(GeminiCardControl, 2);
            Grid.SetColumnSpan(GeminiCardControl, 1);

            Grid.SetRow(ChatGptCardControl, 0);
            Grid.SetColumn(ChatGptCardControl, 4);
            Grid.SetColumnSpan(ChatGptCardControl, 1);
        }
        else if (width >= 680)
        {
            Col0.Width = new GridLength(1, GridUnitType.Star);
            GapCol1.Width = new GridLength(14);
            Col2.Width = new GridLength(1, GridUnitType.Star);
            GapCol3.Width = new GridLength(0);
            Col4.Width = new GridLength(0);

            Grid.SetRow(ClaudeCardControl, 0);
            Grid.SetColumn(ClaudeCardControl, 0);
            Grid.SetColumnSpan(ClaudeCardControl, 1);

            Grid.SetRow(GeminiCardControl, 0);
            Grid.SetColumn(GeminiCardControl, 2);
            Grid.SetColumnSpan(GeminiCardControl, 1);

            Grid.SetRow(ChatGptCardControl, 2);
            Grid.SetColumn(ChatGptCardControl, 0);
            Grid.SetColumnSpan(ChatGptCardControl, 3);
        }
        else
        {
            Col0.Width = new GridLength(1, GridUnitType.Star);
            GapCol1.Width = new GridLength(0);
            Col2.Width = new GridLength(0);
            GapCol3.Width = new GridLength(0);
            Col4.Width = new GridLength(0);

            Grid.SetRow(ClaudeCardControl, 0);
            Grid.SetColumn(ClaudeCardControl, 0);
            Grid.SetColumnSpan(ClaudeCardControl, 1);

            Grid.SetRow(GeminiCardControl, 2);
            Grid.SetColumn(GeminiCardControl, 0);
            Grid.SetColumnSpan(GeminiCardControl, 1);

            Grid.SetRow(ChatGptCardControl, 4);
            Grid.SetColumn(ChatGptCardControl, 0);
            Grid.SetColumnSpan(ChatGptCardControl, 1);
        }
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
