using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wintainium.Core.Data;

namespace Wintainium.App.Ui;

/// <summary>Picks a tag's colour. As in every box, a click selects and Confirm takes it.</summary>
public partial class TagColorDialog : BoxWindow
{
    private string? picked;

    private TagColorDialog(Window owner, AppTag tag, string now)
    {
        InitializeComponent();
        Over(owner);
        Question = $"Which color for {tag.Text}?";
        foreach (string color in AppTags.Colors)
        {
            (Brush back, Brush text) = TagColors.Brushes(color);
            Choices.Children.Add(new RadioButton
            {
                Style = (Style)FindResource("Swatch"),
                Content = char.ToUpperInvariant(color[0]) + color[1..],
                Tag = color,
                Background = back,
                Foreground = text,
                IsChecked = color == now,
                ToolTip = color == AppTags.DefaultColor(tag) ? "The color it has at first" : null,
            });
        }

        ContentRendered += (_, _) => Picked?.Focus(); // the arrow keys work from the start
    }

    private RadioButton? Picked => Choices.Children.OfType<RadioButton>().FirstOrDefault(b => b.IsChecked == true);

    /// <summary>The confirmed colour's name, or null when cancelled or closed.</summary>
    public static string? Ask(Window owner, AppTag tag, string now)
    {
        var d = new TagColorDialog(owner, tag, now);
        d.ShowDialog();
        return d.picked;
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        picked = Picked?.Tag as string;
        Answered();
    }
}
