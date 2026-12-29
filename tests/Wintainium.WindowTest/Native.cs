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
    private const uint WmClose = 0x0010;
    private const uint WmQueryEndSession = 0x0011;
    private const uint EndSessionLogoff = 0x80000000;

    private delegate bool EnumWindowsProc(IntPtr window, IntPtr param);

    /// <summary>Per-monitor DPI awareness, so clicks and screenshots use the same pixels UI Automation reports.</summary>
    public static void UseRealPixels() => SetProcessDpiAwarenessContext(-4);

    /// <summary>What a click on a window's X ends in. Doesn't wait for the window to handle it.</summary>
    public static void AskToClose(IntPtr window) => PostMessage(window, WmClose, IntPtr.Zero, IntPtr.Zero);

    /// <summary>
    /// What Windows asks every program when the user signs out. It goes to hidden windows too: WPF
    /// answers in one of those, by ending the app.
    /// </summary>
    public static void AskToEndSession(int processId) => EnumWindows(
        (w, unused) =>
        {
            _ = GetWindowThreadProcessId(w, out uint owner);
            if (owner == processId)
            {
                PostMessage(w, WmQueryEndSession, IntPtr.Zero, unchecked((IntPtr)(int)EndSessionLogoff));
            }

            return true;
        },
        IntPtr.Zero);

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

    /// <summary>Makes a window the active one, without a click: what Alt+Tab does. False when Windows refuses.</summary>
    public static bool Activate(IntPtr window)
    {
        // Windows only lets the active window's thread pass that on
        uint active = GetWindowThreadProcessId(GetForegroundWindow(), out _);
        uint own = GetCurrentThreadId();
        bool joined = active != own && AttachThreadInput(own, active, true);
        SetForegroundWindow(window);
        if (joined)
        {
            AttachThreadInput(own, active, false);
        }

        return IsActive(window);
    }

    public static bool IsActive(IntPtr window) => GetForegroundWindow() == window;

    public static void DoubleClick(System.Windows.Point at) => DoubleClick(at, TimeSpan.Zero);

    /// <summary>A double-click with a pause between its two clicks, as a hand makes it.</summary>
    public static void DoubleClick(System.Windows.Point at, TimeSpan pause)
    {
        MoveTo(at);
        for (int i = 0; i < 2; i++)
        {
            mouse_event(LeftDown, 0, 0, 0, UIntPtr.Zero);
            mouse_event(LeftUp, 0, 0, 0, UIntPtr.Zero);
            if (i == 0 && pause > TimeSpan.Zero)
            {
                Thread.Sleep(pause);
            }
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

    /// <summary>Replaces what is in the box that has the keyboard.</summary>
    public static void TypeOver(string text) => System.Windows.Forms.SendKeys.SendWait(
        "^a" + string.Concat(text.Select(c => "+^%~(){}[]".Contains(c, StringComparison.Ordinal) ? $"{{{c}}}" : c.ToString())));

    /// <summary>Saves the whole screen. False when the picture is a single colour, so there was no screen to see.</summary>
    public static bool Screenshot(string file)
    {
        using Bitmap picture = Capture(System.Windows.Forms.SystemInformation.VirtualScreen);
        picture.Save(file, ImageFormat.Png);
        int colors = Colors(picture, step: 8);
        Console.WriteLine($"      {System.IO.Path.GetFileName(file)}: {picture.Width}x{picture.Height}, {colors} colours sampled");
        return colors > 1;
    }

    /// <summary>False while a window's inside is still one colour: it is open but nothing was drawn in it.</summary>
    public static bool IsPainted(System.Windows.Rect window)
    {
        // without the title bar and borders, which Windows draws
        var inside = new Rectangle((int)window.X + 16, (int)window.Y + 48, (int)window.Width - 32, (int)window.Height - 64);
        if (inside.Width <= 0 || inside.Height <= 0)
        {
            return false;
        }

        using Bitmap picture = Capture(inside);
        return Colors(picture, step: 2) > 1;
    }

    private static Bitmap Capture(Rectangle area)
    {
        var picture = new Bitmap(area.Width, area.Height);
        using var g = Graphics.FromImage(picture);
        g.CopyFromScreen(area.Location, Point.Empty, area.Size);
        return picture;
    }

    private static int Colors(Bitmap picture, int step)
    {
        var colors = new HashSet<int>();
        for (int y = 0; y < picture.Height; y += step)
        {
            for (int x = 0; x < picture.Width; x += step)
            {
                colors.Add(picture.GetPixel(x, y).ToArgb());
            }
        }

        return colors.Count;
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

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);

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

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern bool AttachThreadInput(uint thread, uint to, bool attach);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetCurrentThreadId();
}
