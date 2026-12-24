using System.Windows;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>
/// The question box (Show-Prompt): recent log lines for context, the question, and Yes / No
/// (/ Cancel) buttons or a text box with OK / Cancel.
/// </summary>
public partial class PromptDialog : BoxWindow
{
    private readonly bool textMode;
    private string? text;
    private YesNoStop answer = YesNoStop.No; // closing the box with X or Alt+F4 answers No, never Yes

    private PromptDialog(Window? owner, string context, string question, bool textMode, bool offerStop, bool yesIsDefault = false)
    {
        InitializeComponent();
        Over(owner);
        this.textMode = textMode;
        Context = context;

        // of a long text only the last line asks something: it stays visible while the rest scrolls
        question = question.Trim();
        int lastLine = question.LastIndexOf('\n') + 1;
        Details = question[..lastLine].TrimEnd();
        Question = question[lastLine..];
        if (textMode)
        {
            B1.Content = "OK";
            B1.IsDefault = true;
            B2.Content = "Cancel";
            B2.IsCancel = true;
            B3.Visibility = Visibility.Collapsed;
            ContentRendered += (_, _) => Input.Focus();
        }
        else
        {
            Content = null; // no text box
            B1.Content = "Yes";
            B1.IsDefault = yesIsDefault;
            B2.Content = "No";
            B2.IsCancel = true;
            if (offerStop)
            {
                B3.Content = "Cancel"; // ends the whole run; No only skips this app
            }
            else
            {
                B3.Visibility = Visibility.Collapsed;
            }
        }
    }

    /// <summary>Yes / No (/ Cancel, the Stop answer). Closing the box is No; Enter is Yes only when <paramref name="yesIsDefault"/>.</summary>
    public static YesNoStop Ask(Window? owner, string context, string question, bool offerStop, bool yesIsDefault = false)
    {
        var d = new PromptDialog(owner, context, question, textMode: false, offerStop, yesIsDefault);
        d.ShowDialog();
        return d.answer;
    }

    /// <summary>A typed answer, or null when cancelled or closed.</summary>
    public static string? AskText(Window? owner, string context, string question)
    {
        var d = new PromptDialog(owner, context, question, textMode: true, offerStop: false);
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
            answer = YesNoStop.Yes;
        }

        Answered();
    }

    private void B2_Click(object sender, RoutedEventArgs e)
    {
        answer = YesNoStop.No;
        text = null;
        Answered();
    }

    private void B3_Click(object sender, RoutedEventArgs e)
    {
        answer = YesNoStop.Stop;
        Answered();
    }
}
