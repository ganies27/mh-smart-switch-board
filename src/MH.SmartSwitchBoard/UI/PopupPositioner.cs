using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Media;

namespace MH.SmartSwitchBoard.UI;

/// <summary>
/// Opens a window next to the mouse cursor (where the user just clicked on the wall),
/// kept inside the monitor's work area. Uses a few Win32 calls because WPF has no
/// "current mouse position on screen" that works before the window is shown.
/// </summary>
internal static class PopupPositioner
{
    [StructLayout(LayoutKind.Sequential)]
    private struct POINT { public int X; public int Y; }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT { public int Left; public int Top; public int Right; public int Bottom; }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public int dwFlags;
    }

    [DllImport("user32.dll")]
    private static extern bool GetCursorPos(out POINT point);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT point, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MONITORINFO info);

    private const uint MONITOR_DEFAULTTONEAREST = 2;

    /// <summary>Call before ShowDialog(). The window moves itself when its handle is created.</summary>
    public static void PlaceNearCursor(Window window)
    {
        window.WindowStartupLocation = WindowStartupLocation.Manual;
        window.SourceInitialized += (_, _) => Position(window);
    }

    private static void Position(Window window)
    {
        try
        {
            if (!GetCursorPos(out var cursor)) return;

            var monitor = MonitorFromPoint(cursor, MONITOR_DEFAULTTONEAREST);
            var info = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
            if (!GetMonitorInfo(monitor, ref info)) return;

            // Size of the window in device pixels. The window is not laid out yet, so measure its content.
            var dpi = VisualTreeHelper.GetDpi(window);
            double widthPx = 420 * dpi.DpiScaleX;
            double heightPx = 560 * dpi.DpiScaleY;
            if (window.Content is FrameworkElement content)
            {
                content.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
                widthPx = content.DesiredSize.Width * dpi.DpiScaleX;
                heightPx = content.DesiredSize.Height * dpi.DpiScaleY;
            }

            const int gap = 28; // pixels between the cursor and the window
            double x = cursor.X + gap;
            if (x + widthPx > info.rcWork.Right) x = cursor.X - gap - widthPx;   // no room on the right: open on the left
            double y = cursor.Y - heightPx / 2;                                  // vertically centred on the cursor

            x = Math.Max(info.rcWork.Left, Math.Min(x, info.rcWork.Right - widthPx));
            y = Math.Max(info.rcWork.Top, Math.Min(y, info.rcWork.Bottom - heightPx));

            window.Left = x / dpi.DpiScaleX;
            window.Top = y / dpi.DpiScaleY;
        }
        catch
        {
            // Positioning is cosmetic: on any failure Windows just uses its default position.
        }
    }
}
