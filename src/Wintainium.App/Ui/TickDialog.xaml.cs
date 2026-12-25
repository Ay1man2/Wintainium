using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;

namespace Wintainium.App.Ui;

/// <summary>
/// A question with a tick box per item. Confirm or Enter takes the ticked ones. Cancel, Esc, X and Alt+F4 cancel.
/// </summary>
public partial class TickDialog : BoxWindow
{
    private readonly List<CheckBox> boxes = [];
    private readonly bool needsOne;
    private IReadOnlyList<int>? picked;

    private TickDialog(Window? owner, string context, string title, IReadOnlyList<string> items, IReadOnlyList<int>? ticked)
    {
        needsOne = ticked is null;
        InitializeComponent();
        Over(owner);
        Context = context;
        Question = title.Trim();
        foreach (string item in items)
        {
            var box = new CheckBox
            {
                Style = (Style)FindResource("BoxTick"),
                Content = new TextBlock { Text = item, TextWrapping = TextWrapping.Wrap },
                IsChecked = ticked?.Contains(boxes.Count) ?? true,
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
    /// <param name="ticked">What starts ticked, where none is an answer too; null: everything, and Confirm needs at least one.</param>
    public static IReadOnlyList<int>? Ask(Window? owner, string context, string title, IReadOnlyList<string> items, IReadOnlyList<int>? ticked = null)
    {
        var d = new TickDialog(owner, context, title, items, ticked);
        d.ShowDialog();
        return d.picked;
    }

    private void ShowCount()
    {
        ConfirmButton.IsEnabled = !needsOne || boxes.Any(b => b.IsChecked == true);
        AllButton.Content = boxes.All(b => b.IsChecked == true) ? "Deselect all" : "Select all";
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
        Answered();
    }
}
