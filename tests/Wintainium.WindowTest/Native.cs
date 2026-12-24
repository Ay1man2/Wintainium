using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace Wintainium.WindowTest;

/// <summary>The few Win32 calls UI Automation has no equivalent for: mouse, Esc, finding windows, screenshots.</summary>
internal static class Native
{
    private const uint LeftDown = 0x0002;
    private const uint LeftUp = 0x0004;
    private const uint RightDown = 0x0008;
    private const uint RightUp = 0x0010;
    private const uint KeyUp = 0x0002;
    private const byte VkEscape = 0x1B;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr param);

    /// <summary>Per-monitor DPI awareness, so clicks and screenshots use the same pixels UI Automation reports.</summary>
    public static void UseRealPixels() => SetProcessDpiAwarenessContext(-4);

    /// <summary>The visible windows of one process with their titles; menus have an empty title.</summary>
    public static IReadOnlyList<(IntPtr Handle, string Title)> VisibleWindows(int processId)
    {
        var found = new List<(IntPtr, string)>();
        EnumWindows(
            (w, unused) =>
            {
                _ = GetWindowThreadProcessId(w, out uint owner);
                if (owner == processId && IsWindowVisible(w))
                {
                    char[] title = new char[256];
                    int length = GetWindowText(w, title, title.Length);
                    found.Add((w, new string(title, 0, length)));
                }

                return true;
            },
            IntPtr.Zero);
        return found;
    }

    /// <summary>Keeps the window above everything else on the desktop, so mouse clicks land on it.</summary>
    public static void KeepOnTop(IntPtr window) => SetWindowPos(window, -1, 0, 0, 0, 0, 0x0001 | 0x0002); // no size, no move

    public static void DoubleClick(System.Windows.Point at)
    {
        MoveTo(at);
        for (int i = 0; i < 2; i++)
        {
            mouse_event(LeftDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
        }
    }

    public static void RightClick(System.Windows.Point at)
    {
        MoveTo(at);
        mouse_event(RightDown, 0, 0, 0, UIntPtr.Zero);
        mouse_event(RightUp, 0, 0, 0, UIntPtr.Zero);
    }

    public static void PressEscape()
    {
        keybd_event(VkEscape, 0, 0, UIntPtr.Zero);
        keybd_event(VkEscape, 0, KeyUp, UIntPtr.Zero);
    }

    /// <summary>Saves the whole screen. False when the picture is a single colour, so there was no screen to see.</summary>
    public static bool Screenshot(string file)
    {
        Rectangle screen = System.Windows.Forms.SystemInformation.VirtualScreen;
        using var picture = new Bitmap(screen.Width, screen.Height);
        using (var g = Graphics.FromImage(picture))
        {
            g.CopyFromScreen(screen.Location, Point.Empty, screen.Size);
        }

        picture.Save(file, ImageFormat.Png);
        var colors = new HashSet<int>();
        for (int y = 0; y < picture.Height; y += 8)
        {
            for (int x = 0; x < picture.Width; x += 8)
            {
                colors.Add(picture.GetPixel(x, y).ToArgb());
            }
        }

        Console.WriteLine($"      {System.IO.Path.GetFileName(file)}: {picture.Width}x{picture.Height}, {colors.Count} colours sampled");
        return colors.Count > 1;
    }

    private static void MoveTo(System.Windows.Point at)
    {
        SetCursorPos((int)at.X, (int)at.Y);
        Thread.Sleep(100); // let the window see the mouse arrive before the click
    }

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetProcessDpiAwarenessContext(IntPtr context);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool EnumWindows(EnumWindowsProc callback, IntPtr param);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetWindowText(IntPtr window, [Out] char[] text, int max);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetCursorPos(int x, int y);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void keybd_event(byte key, byte scan, uint flags, UIntPtr extra);
}
