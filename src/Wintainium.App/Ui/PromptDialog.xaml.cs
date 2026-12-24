using System.Windows;

namespace Wintainium.App.Ui;

/// <summary>
/// The question box (Show-Prompt): recent log lines for context, the question, and Yes / No
/// buttons or a text box with OK / Cancel.
/// </summary>
public partial class PromptDialog : Window
{
    private readonly bool textMode;
    private string? text;
    private bool yes; // closing the box with X or Alt+F4 answers No, never Yes

    private PromptDialog(Window? owner, string context, string question, bool textMode, bool yesIsDefault = false)
    {
        InitializeComponent();
        DoubleClickGuard.Watch(this);
        if (owner is not null && owner.IsVisible)
        {
            Owner = owner;
            Icon = owner.Icon;
        }

        this.textMode = textMode;
        Ctx.Text = context;
        if (context.Length == 0)
        {
            Ctx.Visibility = Visibility.Collapsed;
        }

        PromptText.Text = question.Trim();
        if (textMode)
        {
            B1.Content = "OK";
            B1.IsDefault = true;
            B2.Content = "Cancel";
            B2.IsCancel = true;
            ContentRendered += (_, _) => Input.Focus();
        }
        else
        {
            Input.Visibility = Visibility.Collapsed;
            B1.Content = "Yes";
            B1.IsDefault = yesIsDefault;
            B2.Content = "No";
            B2.IsCancel = true;
        }
    }

    /// <summary>Yes or no. Closing the box is No; Enter is Yes only when <paramref name="yesIsDefault"/>.</summary>
    public static bool Ask(Window? owner, string context, string question, bool yesIsDefault = false)
    {
        var d = new PromptDialog(owner, context, question, textMode: false, yesIsDefault);
        d.ShowDialog();
        return d.yes;
    }

    /// <summary>A typed answer, or null when cancelled or closed.</summary>
    public static string? AskText(Window? owner, string context, string question)
    {
        var d = new PromptDialog(owner, context, question, textMode: true);
        d.ShowDialog();
        return d.text;
    }

    private void B1_Click(object sender, RoutedEventArgs e)
    {
        if (textMode)
        {
            text = Input.Text;
        }
        else
        {
            yes = true;
        }

        DoubleClickGuard.ButtonPressed();
        Close();
    }

    private void B2_Click(object sender, RoutedEventArgs e)
    {
        DoubleClickGuard.ButtonPressed();
        Close();
    }
}
