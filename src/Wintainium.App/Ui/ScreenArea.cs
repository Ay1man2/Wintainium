using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;

namespace Wintainium.App.Ui;

/// <summary>The part of a window's own monitor that the taskbar leaves free.</summary>
internal static class ScreenArea
{
    private const uint NearestMonitor = 2; // MONITOR_DEFAULTTONEAREST

    /// <summary>The work area of the monitor <paramref name="window"/> is on, in the window's own units. The window must have been shown.</summary>
    public static Rect Of(Window window)
    {
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(MonitorFromWindow(new WindowInteropHelper(window).Handle, NearestMonitor), ref info))
        {
            return SystemParameters.WorkArea;
        }

        DpiScale dpi = VisualTreeHelper.GetDpi(window);
        return new Rect(
            new Point(info.Work.Left / dpi.DpiScaleX, info.Work.Top / dpi.DpiScaleY),
            new Point(info.Work.Right / dpi.DpiScaleX, info.Work.Bottom / dpi.DpiScaleY));
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern nint MonitorFromWindow(nint window, uint flags);

    [DllImport("user32.dll", EntryPoint = "GetMonitorInfoW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfo(nint monitor, ref MonitorInfo info);

    [StructLayout(LayoutKind.Sequential)]
    private struct Edges
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Edges Monitor;
        public Edges Work;
        public uint Flags;
    }
}
