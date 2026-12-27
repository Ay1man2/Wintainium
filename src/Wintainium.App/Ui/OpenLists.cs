using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;

namespace Wintainium.App.Ui;

/// <summary>
/// Windows draws open menus and lists above the windows of every program, so they close when
/// another program becomes the active one.
/// </summary>
internal static class OpenLists
{
    private static readonly HashSet<ContextMenu> Menus = [];

    public static void CloseWithApp(Application app)
    {
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.OpenedEvent, new RoutedEventHandler((s, _) => Menus.Add((ContextMenu)s)));
        EventManager.RegisterClassHandler(typeof(ContextMenu), ContextMenu.ClosedEvent, new RoutedEventHandler((s, _) => Menus.Remove((ContextMenu)s)));
        app.Deactivated += (_, _) =>
        {
            foreach (ContextMenu menu in Menus.ToArray())
            {
                menu.IsOpen = false;
            }
        };
    }

    public static void CloseWithApp(Application app, Popup popup) => app.Deactivated += (_, _) => popup.IsOpen = false;
}
