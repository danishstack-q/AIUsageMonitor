using System.Windows;
using System.Windows.Controls;
using AIUsageMonitor.ViewModels;

namespace AIUsageMonitor.Controls;

public partial class ToolUsageCard : UserControl
{
    public ToolUsageCard()
    {
        InitializeComponent();
    }

    private void OpenFolder_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ToolCardViewModel vm)
            vm.OpenSourceFolder();
    }

    private void ClaudeAuthAction_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ToolCardViewModel vm)
            vm.RequestClaudeConnectOrCancel();
    }

    private void ClaudeDisconnect_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is ToolCardViewModel vm)
            vm.RequestClaudeDisconnect();
    }
}
