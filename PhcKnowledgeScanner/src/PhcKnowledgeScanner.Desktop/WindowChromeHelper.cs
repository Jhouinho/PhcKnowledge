using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace PhcKnowledgeScanner.Desktop;

/// <summary>
/// Alinha a barra de título do Windows ao tema escuro do portal (#10141A).
/// </summary>
internal static class WindowChromeHelper
{
    private const int DwmwaUseImmersiveDarkMode = 20;
    private const int DwmwaBorderColor = 34;
    private const int DwmwaCaptionColor = 35;
    private const int DwmwaTextColor = 36;

    // COLORREF = 0x00BBGGRR — portal HTML
    private const uint CaptionColor = 0x001A1410; // #10141A
    private const uint BorderColor = 0x0042352B;  // #2B3542
    private const uint TextColor = 0x00F3EDE8;    // #E8EDF3

    public static void ApplyDarkTitleBar(Window window)
    {
        ArgumentNullException.ThrowIfNull(window);

        void Apply()
        {
            var hwnd = new WindowInteropHelper(window).Handle;
            if (hwnd == IntPtr.Zero)
            {
                return;
            }

            var dark = 1;
            _ = DwmSetWindowAttribute(hwnd, DwmwaUseImmersiveDarkMode, ref dark, sizeof(int));

            var caption = CaptionColor;
            var border = BorderColor;
            var text = TextColor;
            _ = DwmSetWindowAttribute(hwnd, DwmwaCaptionColor, ref caption, sizeof(uint));
            _ = DwmSetWindowAttribute(hwnd, DwmwaBorderColor, ref border, sizeof(uint));
            _ = DwmSetWindowAttribute(hwnd, DwmwaTextColor, ref text, sizeof(uint));
        }

        if (new WindowInteropHelper(window).Handle != IntPtr.Zero)
        {
            Apply();
            return;
        }

        window.SourceInitialized += (_, _) => Apply();
    }

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref int value,
        int size);

    [DllImport("dwmapi.dll", PreserveSig = true)]
    private static extern int DwmSetWindowAttribute(
        IntPtr hwnd,
        int attribute,
        ref uint value,
        int size);
}
