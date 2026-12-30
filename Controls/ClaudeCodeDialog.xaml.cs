using System.Diagnostics;
using System.Windows;
using AIUsageMonitor.Services;

namespace AIUsageMonitor.Controls;

public partial class ClaudeCodeDialog : Window
{
    private readonly string? _signInUrl;

    public string? EnteredCode { get; private set; }

    public ClaudeCodeDialog(string? signInUrl)
    {
        InitializeComponent();
        WindowBackdropHelper.ApplyWindows11Chrome(this);
        _signInUrl = signInUrl;
        OpenLinkButton.Visibility = string.IsNullOrWhiteSpace(signInUrl)
            ? Visibility.Collapsed
            : Visibility.Visible;
        Loaded += (_, _) => CodeInput.Focus();
    }

    private void OpenLink_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(_signInUrl))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _signInUrl,
                UseShellExecute = true
            });
        }
        catch
        {
            // Ignore shell open failures
        }
    }

    private void Submit_Click(object sender, RoutedEventArgs e)
    {
        EnteredCode = CodeInput.Text.Trim();
        DialogResult = true;
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        EnteredCode = null;
        DialogResult = false;
    }
}
