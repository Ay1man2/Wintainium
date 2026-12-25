using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;

namespace Wintainium.App.Ui;

/// <summary>
/// Opens a menu below a button. A press outside an open menu closes it, also when that press is on the
/// button itself, so the click that follows must not open it again.
/// </summary>
internal sealed class MenuOpener
{
    private readonly ContextMenu menu;
    private Button? closedBy;

    public MenuOpener(ContextMenu menu)
    {
        this.menu = menu;

        // IsOpen and not Closed, which waits for the closing animation
        DependencyPropertyDescriptor.FromProperty(ContextMenu.IsOpenProperty, typeof(ContextMenu)).AddValueChanged(menu, (_, _) =>
        {
            if (!menu.IsOpen)
            {
                closedBy = Mouse.LeftButton == MouseButtonState.Pressed && menu.PlacementTarget is Button b && IsUnderMouse(b) ? b : null;
            }
        });

        // a right-click opens it at the mouse again
        menu.Closed += (_, _) => menu.ClearValue(ContextMenu.PlacementProperty);
    }

    public void Open(Button button)
    {
        bool wasOpen = closedBy == button;
        closedBy = null;
        if (wasOpen)
        {
            return;
        }

        button.MouseLeave -= Button_MouseLeave;
        button.MouseLeave += Button_MouseLeave;
        menu.PlacementTarget = button;
        menu.Placement = PlacementMode.Bottom;
        menu.IsOpen = true;
    }

    private void Button_MouseLeave(object sender, MouseEventArgs e) => closedBy = null;

    private static bool IsUnderMouse(Button b) => new Rect(b.RenderSize).Contains(Mouse.GetPosition(b));
}
