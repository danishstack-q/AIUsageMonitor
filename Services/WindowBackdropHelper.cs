using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace AIUsageMonitor.Services;

/// <summary>
/// Configures Windows 11 native dark title bar, caption/border tint, and Mica backdrop when supported.
/// </summary>
public static class WindowBackdropHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;
    private const int DwmwaSystemBackdropType = 38;
    private const int DwmsbtMainWindow = 2; // Mica

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attr,
        ref int attrValue,
        int attrSize);

    public static void ApplyWindows11Chrome(Window window, bool enableMica = false)
    {
        window.SourceInitialized += (_, _) => ApplyAttributes(window, enableMica);
        if (PresentationSource.FromVisual(window) is HwndSource)
            ApplyAttributes(window, enableMica);
    }

    private static void ApplyAttributes(Window window, bool enableMica)
    {
        try
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
                return;

            int dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            // COLORREF is 0x00BBGGRR: match Win11 dark surface #0B0D12 -> R=0B, G=0D, B=12
            int captionColor = 0x00120D0B;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref captionColor, sizeof(int));

            int textColor = 0x00FAF8F5; // #F5F8FA
            _ = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref textColor, sizeof(int));

            int borderColor = 0x002D221C; // subtle #1C222D
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref borderColor, sizeof(int));

            if (enableMica)
            {
                int backdrop = DwmsbtMainWindow;
                _ = DwmSetWindowAttribute(hwnd, DwmwaSystemBackdropType, ref backdrop, sizeof(int));
            }
        }
        catch
        {
            // Ignore on Windows builds that do not support these DWM attributes.
        }
    }
}
