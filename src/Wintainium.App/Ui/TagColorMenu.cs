using System.Windows;
using System.Windows.Controls;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>A tag's right-click menu.</summary>
internal static class TagColorMenu
{
    public static void Add(FrameworkElement shown, AppTag tag)
    {
        var item = new MenuItem { Header = "Change color..." };
        item.Click += (_, _) => TagColors.Current.Change(Window.GetWindow(shown), tag);
        shown.ContextMenu = new ContextMenu { Items = { item } };
    }
}
