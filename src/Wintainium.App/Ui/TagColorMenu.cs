using System.Windows;
using System.Windows.Controls;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>A tag's right-click menu.</summary>
internal static class TagColorMenu
{
    /// <param name="delete">Adds "Delete tag..." when given.</param>
    public static void Add(FrameworkElement shown, AppTag tag, Action? delete = null)
    {
        var item = new MenuItem { Header = "Change color..." };
        item.Click += (_, _) => TagColors.Current.Change(Window.GetWindow(shown), tag);
        shown.ContextMenu = new ContextMenu { Items = { item } };
        if (delete is not null)
        {
            var remove = new MenuItem { Header = "Delete tag..." };
            remove.Click += (_, _) => delete();
            shown.ContextMenu.Items.Add(remove);
        }
    }
}
