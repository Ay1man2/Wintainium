using System.Windows;
using System.Windows.Automation;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>Asked once, at the first update, when a release's .exe could be a setup or the app itself. Cancel, Esc, X and Alt+F4 cancel the update.</summary>
public partial class SetupFileDialog : BoxWindow
{
    private bool? answer;

    private SetupFileDialog(Window? owner, SetupFileQuestion question)
    {
        InitializeComponent();
        Over(owner);
        Question = question.Update;
        About.Text = question.About;
        Head.Text = SetupFileQuestion.Title;
        SetupText.Text = SetupFileQuestion.SetupLabel;
        SetupNote.Text = SetupFileQuestion.SetupNote;
        ItselfText.Text = SetupFileQuestion.AppLabel;
        ItselfNote.Text = question.AppNote;
        Hint.Text = SetupFileQuestion.Hint;
        AutomationProperties.SetName(Setup, SetupText.Text);
        AutomationProperties.SetHelpText(Setup, SetupNote.Text);
        AutomationProperties.SetName(Itself, ItselfText.Text);
        AutomationProperties.SetHelpText(Itself, ItselfNote.Text);
        ContentRendered += (_, _) => Setup.Focus();
    }

    /// <summary>True for a setup, false for the app itself, null when cancelled or closed.</summary>
    public static bool? Ask(Window? owner, SetupFileQuestion question)
    {
        var d = new SetupFileDialog(owner, question);
        d.ShowDialog();
        return d.answer;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        answer = Setup.IsChecked == true;
        Answered();
    }
}
