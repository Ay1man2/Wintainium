using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Wintainium.App.Ui;

/// <summary>
/// A question with one row per answer. A click or the arrow keys only select a row; Confirm or Enter
/// takes it, so a click by mistake starts nothing. Cancel, Esc, X and Alt+F4 cancel.
/// </summary>
public partial class ChoiceDialog : BoxWindow
{
    private int? picked;

    private ChoiceDialog(Window? owner, string context, string title, IReadOnlyList<string> items, int? selected)
    {
        InitializeComponent();
        Over(owner);
        Context = context;
        Question = title.Trim();
        foreach (string item in items)
        {
            var row = new ListBoxItem { Content = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap } };
            AutomationProperties.SetName(row, item);
            Choices.Items.Add(row);
        }

        // with nothing selected, Confirm stays off until a row is picked
        Choices.SelectedIndex = selected ?? -1;
        ContentRendered += (_, _) =>
        {
            // the arrow keys work from the start
            if (Choices.SelectedItem is ListBoxItem row)
            {
                row.Focus();
            }
            else
            {
                Choices.Focus();
            }
        };
    }

    /// <summary>The index of the confirmed item, or null when cancelled or closed.</summary>
    public static int? Ask(Window? owner, string context, string title, IReadOnlyList<string> items, int? selected)
    {
        var d = new ChoiceDialog(owner, context, title, items, selected);
        d.ShowDialog();
        return d.picked;
    }

    private void Choices_SelectionChanged(object sender, SelectionChangedEventArgs e) => ConfirmButton.IsEnabled = Choices.SelectedIndex >= 0;

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        picked = Choices.SelectedIndex;
        Answered();
    }
}
