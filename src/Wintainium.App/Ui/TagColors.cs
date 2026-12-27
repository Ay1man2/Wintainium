using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// The colours tags are drawn in (X-40): each has a default one, and the user can pick another. Tags on
/// screen are bound to <see cref="Version"/>, so all of them change at once.
/// </summary>
public sealed class TagColors : INotifyPropertyChanged
{
    private static readonly Dictionary<string, (Brush Back, Brush Text)> Named = new()
    {
        ["purple"] = Pair("#3A3154", "#D9C2FA"),
        ["blue"] = Pair("#28334F", "#89B4FA"),
        ["sky"] = Pair("#21394A", "#89DCEB"),
        ["teal"] = Pair("#223B3B", "#94E2D5"),
        ["green"] = Pair("#29402F", "#A6E3A1"),
        ["yellow"] = Pair("#443D28", "#F9E2AF"),
        ["orange"] = Pair("#43302A", "#FAB387"),
        ["red"] = Pair("#472A34", "#F38BA8"),
        ["pink"] = Pair("#432D3E", "#F5C2E7"),
        ["gray"] = Pair("#313244", "#BAC2DE"),
    };

    private AppSession? session;

    private TagColors()
    {
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    public static TagColors Current { get; } = new();

    /// <summary>Goes up when the colours changed.</summary>
    public int Version { get; private set; }

    /// <summary>The background and text brushes of a named colour.</summary>
    public static (Brush Back, Brush Text) Brushes(string color) => Named[color];

    /// <summary>The colours come from this session's settings, which may have been read again.</summary>
    public void Use(AppSession from)
    {
        session = from;
        Changed();
    }

    public string ColorOf(AppTag tag) => session?.Settings.TagColor(tag) ?? AppTags.DefaultColor(tag);

    /// <summary>Asks for a tag's colour and saves it.</summary>
    public void Change(Window owner, AppTag tag)
    {
        if (session is null || TagColorDialog.Ask(owner, tag, ColorOf(tag)) is not string color)
        {
            return;
        }

        try
        {
            session.Settings.SetTagColor(tag, color);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            session.Log.Write($"Error: the color of {tag.Text} could not be saved: {ex.Message}", LogColor.Red);
        }

        Changed();
    }

    private void Changed()
    {
        Version++;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Version)));
    }

    private static (Brush Back, Brush Text) Pair(string back, string text)
    {
        return (Make(back), Make(text));

        static SolidColorBrush Make(string hex)
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
    }
}

/// <summary>An <see cref="AppTag"/> (and <see cref="TagColors.Version"/>) to its background, or its text colour with <see cref="Text"/>.</summary>
public sealed class TagBrush : IMultiValueConverter
{
    public bool Text { get; set; }

    public object Convert(object[] values, Type targetType, object? parameter, CultureInfo culture)
    {
        if (values is not [AppTag tag, ..])
        {
            return DependencyProperty.UnsetValue; // not bound yet
        }

        (Brush back, Brush text) = TagColors.Brushes(TagColors.Current.ColorOf(tag));
        return Text ? text : back;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
