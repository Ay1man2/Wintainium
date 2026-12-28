using System.Windows;
using Wintainium.Core.VirusTotal;

namespace Wintainium.App.Ui;

/// <summary>What a click in the VirusTotal column says when it can't just show the score, and the details of a score.</summary>
public partial class VirusTotalBox : BoxWindow
{
    private Answer answer = Answer.Close;

    private VirusTotalBox(Window owner, VirusTotalBoxText text)
    {
        InitializeComponent();
        Over(owner);
        Question = text.Title;
        Body.Text = text.Text;
        Note.Text = text.Note;
        Extra.Content = text.Extra == VirusTotalExtra.AddKey ? "Add a key" : "Check again";
        Extra.Visibility = text.Extra == VirusTotalExtra.None ? Visibility.Collapsed : Visibility.Visible;
    }

    public enum Answer
    {
        Close,
        OpenReport,

        /// <summary>The button at the bottom left (<see cref="VirusTotalBoxText.Extra"/>).</summary>
        Extra,
    }

    public static Answer Ask(Window owner, VirusTotalBoxText text)
    {
        ArgumentNullException.ThrowIfNull(text);
        var d = new VirusTotalBox(owner, text);
        d.ShowDialog();
        return d.answer;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Answered();

    private void Report_Click(object sender, RoutedEventArgs e) => Finish(Answer.OpenReport);

    private void Extra_Click(object sender, RoutedEventArgs e) => Finish(Answer.Extra);

    private void Finish(Answer a)
    {
        answer = a;
        Answered();
    }
}
