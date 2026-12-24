using System.Runtime.InteropServices;
using System.Windows;

namespace Wintainium.App.Ui;

/// <summary>
/// A choice closes on the first click and the next question opens on the same spot, so the second
/// click of a double-click would answer it unseen. Boxes ignore the mouse for that long.
/// </summary>
internal static class DoubleClickGuard
{
    private static int? lastChoice;

    /// <summary>Call when a choice was clicked. UI thread only.</summary>
    public static void ChoiceMade() => lastChoice = Environment.TickCount;

    /// <summary>Drops left-button presses in this box that still belong to the click before it. The keyboard is not affected.</summary>
    public static void Watch(Window box) => box.PreviewMouseLeftButtonDown += (_, e) =>
    {
        // the time of the press itself, on the same clock: a slow start may handle it late
        if (lastChoice is int t && Math.Abs((long)unchecked(e.Timestamp - t)) <= GetDoubleClickTime())
        {
            e.Handled = true;
        }
    };

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetDoubleClickTime();
}
