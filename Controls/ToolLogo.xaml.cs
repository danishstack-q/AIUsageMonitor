using System.Windows;
using System.Windows.Controls;
using AIUsageMonitor.Models;

namespace AIUsageMonitor.Controls;

public partial class ToolLogo : UserControl
{
    public static readonly DependencyProperty ToolProperty =
        DependencyProperty.Register(
            nameof(Tool),
            typeof(ToolKind),
            typeof(ToolLogo),
            new PropertyMetadata(ToolKind.Claude, OnToolChanged));

    public ToolKind Tool
    {
        get => (ToolKind)GetValue(ToolProperty);
        set => SetValue(ToolProperty, value);
    }

    public ToolLogo()
    {
        InitializeComponent();
        UpdateVisual();
    }

    private static void OnToolChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ToolLogo logo)
            logo.UpdateVisual();
    }

    private void UpdateVisual()
    {
        ClaudeIcon.Visibility = Tool == ToolKind.Claude ? Visibility.Visible : Visibility.Collapsed;
        AntigravityIcon.Visibility = Tool == ToolKind.Antigravity ? Visibility.Visible : Visibility.Collapsed;
        CodexIcon.Visibility = Tool == ToolKind.Codex ? Visibility.Visible : Visibility.Collapsed;
    }
}
