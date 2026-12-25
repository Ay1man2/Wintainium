using System.Windows;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>Switches the font of every window, open ones included (X-31).</summary>
internal static class UiFonts
{
    /// <param name="font"><see cref="Settings.DefaultFont"/> or <see cref="Settings.OriginalFont"/>.</param>
    public static void Apply(string font) =>
        Application.Current.Resources["UiFont"] = Application.Current.FindResource(font == Settings.OriginalFont ? "SegoeFont" : "MontserratFont");
}
