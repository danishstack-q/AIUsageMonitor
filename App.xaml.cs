using System.IO;
using System.Windows;

namespace AIUsageMonitor;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        DispatcherUnhandledException += (_, args) =>
        {
            LogAndNotify("UI Error", args.Exception);
            args.Handled = true;
        };

        AppDomain.CurrentDomain.UnhandledException += (_, args) =>
        {
            if (args.ExceptionObject is Exception ex)
                LogAndNotify("Fatal Error", ex);
        };

        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogAndNotify("Background Task Error", args.Exception);
            args.SetObserved();
        };

        base.OnStartup(e);
    }

    private static void LogAndNotify(string title, Exception ex)
    {
        try
        {
            var logPath = Path.Combine(Path.GetTempPath(), "AIUsageMonitor-error.log");
            File.AppendAllText(logPath, $"[{DateTimeOffset.Now:O}] {title}: {ex}\n\n");
        }
        catch
        {
            // Ignore logging failures
        }

        try
        {
            MessageBox.Show(
                $"AI Usage Monitor encountered an error:\n\n{ex.Message}",
                $"AI Usage Monitor — {title}",
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
        }
        catch
        {
            // Ignore UI message failures
        }
    }
}
