using System.Windows;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>Asked once, at the first update of an app that is one .exe: keep its file name or not. Cancel, Esc, X and Alt+F4 cancel the update.</summary>
public partial class RenameDialog : BoxWindow
{
    private bool? answer;

    private RenameDialog(Window? owner, RenameQuestion question)
    {
        InitializeComponent();
        Over(owner);
        Question = question.Update;
        About.Text = question.About;
        Choice.Show(question);
        ContentRendered += (_, _) => Choice.FocusChoice();
    }

    /// <summary>True for the new version's name, false to keep it, null when cancelled or closed.</summary>
    public static bool? Ask(Window? owner, RenameQuestion question)
    {
        var d = new RenameDialog(owner, question);
        d.ShowDialog();
        return d.answer;
    }

    private void Update_Click(object sender, RoutedEventArgs e)
    {
        answer = Choice.RenameFile;
        Answered();
    }
}
