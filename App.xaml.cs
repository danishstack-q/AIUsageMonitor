using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using Microsoft.Web.WebView2.Core;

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

        PrepareWebView2Loader();
        base.OnStartup(e);
    }

    private static void PrepareWebView2Loader()
    {
        try
        {
            var nativeDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "AIUsageMonitor",
                "native");
            Directory.CreateDirectory(nativeDir);

            var loaderPath = Path.Combine(nativeDir, "WebView2Loader.dll");
            var asm = Assembly.GetExecutingAssembly();
            const string resName = "AIUsageMonitor.Assets.WebView2Loader.dll";
            using var stream = asm.GetManifestResourceStream(resName);
            if (stream != null)
            {
                if (!File.Exists(loaderPath) || new FileInfo(loaderPath).Length != stream.Length)
                {
                    using var fs = new FileStream(loaderPath, FileMode.Create, FileAccess.Write, FileShare.Read);
                    stream.CopyTo(fs);
                }
                CoreWebView2Environment.SetLoaderDllFolderPath(nativeDir);
                NativeLibrary.TryLoad(loaderPath, out _);
            }
        }
        catch
        {
            // Fallback to default probing if extraction fails
        }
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
