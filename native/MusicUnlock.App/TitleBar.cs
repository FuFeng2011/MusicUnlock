using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;

namespace MusicUnlock.App;

/// <summary>Keeps the window frame rounded and its system-menu appearance in step with the page theme.</summary>
internal static class TitleBar
{
    [StructLayout(LayoutKind.Sequential)] private struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] private struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] private struct MonitorInfo { public int Size; public Rect Monitor; public Rect Work; public uint Flags; }
    [StructLayout(LayoutKind.Sequential)] private struct MinMaxInfo { public Point Reserved; public Point MaxSize; public Point MaxPosition; public Point MinTrack; public Point MaxTrack; }

    [DllImport("dwmapi.dll")]
    private static extern int DwmSetWindowAttribute(IntPtr hwnd, int attribute, ref int value, int size);
    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)]
    private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    /// <summary>WindowChrome maximized bounds include the monitor instead of its work area; keep the taskbar visible.</summary>
    public static void FitMaximizedBounds(IntPtr hwnd, IntPtr lParam)
    {
        try
        {
            var info = Marshal.PtrToStructure<MinMaxInfo>(lParam);
            IntPtr monitor = MonitorFromWindow(hwnd, 2);
            if (monitor == IntPtr.Zero) return;
            var screen = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetMonitorInfo(monitor, ref screen)) return;
            int screenWidth = screen.Monitor.Right - screen.Monitor.Left;
            int screenHeight = screen.Monitor.Bottom - screen.Monitor.Top;
            int borderX = Math.Max(0, (info.MaxSize.X - screenWidth) / 2);
            int borderY = Math.Max(0, (info.MaxSize.Y - screenHeight) / 2);
            info.MaxPosition.X = screen.Work.Left - borderX;
            info.MaxPosition.Y = screen.Work.Top - borderY;
            info.MaxSize.X = screen.Work.Right - screen.Work.Left + borderX * 2;
            info.MaxSize.Y = screen.Work.Bottom - screen.Work.Top + borderY * 2;
            Marshal.StructureToPtr(info, lParam, false);
        }
        catch (Exception)
        {
            // Leave Windows defaults in place if a monitor cannot be queried.
        }
    }

    public static void Apply(Window window, bool dark)
    {
        IntPtr hwnd = new WindowInteropHelper(window).Handle;
        if (hwnd == IntPtr.Zero) return;
        try
        {
            int build = Environment.OSVersion.Version.Build;
            int mode = dark ? 1 : 0;
            int darkAttr = build >= 18985 ? 20 : 19;
            if (DwmSetWindowAttribute(hwnd, darkAttr, ref mode, sizeof(int)) != 0)
                DwmSetWindowAttribute(hwnd, 19, ref mode, sizeof(int));
            if (build >= 22000)
            {
                int caption = dark ? 0x1E1E1E : 0xF3F3F3;
                DwmSetWindowAttribute(hwnd, 35, ref caption, sizeof(int));
                int corner = 2;
                DwmSetWindowAttribute(hwnd, 33, ref corner, sizeof(int));
            }
        }
        catch (Exception)
        {
            // Older Windows builds simply keep the standard frame.
        }
    }
}