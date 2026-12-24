using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Wintainium.App.Ui;

/// <summary>
/// A question with a tick box per item, all ticked at the start. Confirm or Enter takes the ticked ones
/// and is off while nothing is ticked. Cancel, Esc, X and Alt+F4 cancel.
/// </summary>
public partial class TickDialog : Window
{
    private readonly List<CheckBox> boxes = [];
    private IReadOnlyList<int>? picked;

    private TickDialog(Window? owner, string context, string title, IReadOnlyList<string> items)
    {
        InitializeComponent();
        DoubleClickGuard.Watch(this);
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            Icon = owner.Icon;
        }

        // on a small screen the list shrinks and scrolls, so the buttons stay visible
        MaxHeight = SystemParameters.WorkArea.Height;
        Ctx.Text = context;
        if (context.Length == 0)
        {
            Ctx.Visibility = Visibility.Collapsed;
        }

        PromptText.Text = title.Trim();
        foreach (string item in items)
        {
            var box = new CheckBox
            {
                Style = (Style)FindResource("Row"),
                Content = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap },
                IsChecked = true,
            };
            AutomationProperties.SetName(box, item);
            box.Click += (_, _) => ShowCount();
            boxes.Add(box);
            Choices.Children.Add(box);
        }

        ShowCount();
        ContentRendered += (_, _) => ConfirmButton.Focus();
    }

    /// <summary>The indexes of the ticked items, or null when cancelled or closed.</summary>
    public static IReadOnlyList<int>? Ask(Window? owner, string context, string title, IReadOnlyList<string> items)
    {
        var d = new TickDialog(owner, context, title, items);
        d.ShowDialog();
        return d.picked;
    }

    private void ShowCount()
    {
        ConfirmButton.IsEnabled = boxes.Any(b => b.IsChecked == true);
        AllButton.Content = boxes.All(b => b.IsChecked == true) ? "Untick all" : "Tick all";
    }

    private void All_Click(object sender, RoutedEventArgs e)
    {
        bool tick = boxes.Any(b => b.IsChecked != true);
        foreach (CheckBox b in boxes)
        {
            b.IsChecked = tick;
        }

        ShowCount();
    }

    private void Confirm_Click(object sender, RoutedEventArgs e)
    {
        picked = [.. Enumerable.Range(0, boxes.Count).Where(i => boxes[i].IsChecked == true)];
        DoubleClickGuard.ButtonPressed();
        Close();
    }
}
