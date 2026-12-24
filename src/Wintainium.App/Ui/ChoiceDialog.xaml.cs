using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;

namespace Wintainium.App.Ui;

/// <summary>
/// A question with one button per answer, plus Cancel. Enter takes the highlighted answer, or
/// cancels when none is highlighted; Esc, X and Alt+F4 always cancel.
/// </summary>
public partial class ChoiceDialog : Window
{
    private int? picked;

    private ChoiceDialog(Window? owner, string context, string title, IReadOnlyList<string> items, int? enterPicks)
    {
        InitializeComponent();
        DoubleClickGuard.Watch(this);
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            Icon = owner.Icon;
        }

        // on a small screen the list shrinks and scrolls, so Cancel stays visible
        MaxHeight = SystemParameters.WorkArea.Height;
        Ctx.Text = context;
        if (context.Length == 0)
        {
            Ctx.Visibility = Visibility.Collapsed;
        }

        PromptText.Text = title.Trim();
        Button first = CancelButton;
        for (int i = 0; i < items.Count; i++)
        {
            int index = i;
            bool enter = i == enterPicks;
            var b = new Button
            {
                Content = new TextBlock { Text = items[i], TextWrapping = TextWrapping.Wrap },
                Style = (Style)FindResource(enter ? "ChoiceDefault" : "Choice"),
            };
            AutomationProperties.SetName(b, items[i]);
            AutomationProperties.SetAutomationId(b, "Choice" + (i + 1).ToString(CultureInfo.InvariantCulture));
            b.Click += (_, _) =>
            {
                picked = index;
                DoubleClickGuard.ButtonPressed();
                Close();
            };
            Items.Children.Add(b);
            if (enter)
            {
                first = b;
            }
        }

        // Enter presses the button that has the focus, so the focus starts on the default answer
        first.IsDefault = true;
        ContentRendered += (_, _) => Keyboard.Focus(first);
    }

    /// <summary>The index of the clicked item, or null when cancelled or closed.</summary>
    public static int? Ask(Window? owner, string context, string title, IReadOnlyList<string> items, int? enterPicks)
    {
        var d = new ChoiceDialog(owner, context, title, items, enterPicks);
        d.ShowDialog();
        return d.picked;
    }
}
