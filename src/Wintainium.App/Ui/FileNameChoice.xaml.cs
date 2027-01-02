using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>The two answers to "What should the file be called after an update?" (X-63), in Add app and at the first update.</summary>
public partial class FileNameChoice : UserControl
{
    public FileNameChoice()
    {
        InitializeComponent();
        Head.Text = RenameQuestion.Title;
        KeepText.Text = RenameQuestion.KeepLabel;
        RenameText.Text = RenameQuestion.RenameLabel;
        AutomationProperties.SetName(Keep, RenameQuestion.KeepLabel);
        AutomationProperties.SetName(Rename, RenameQuestion.RenameLabel);
        Keep.IsChecked = true;
    }

    /// <summary>The person picked one of the two.</summary>
    public event EventHandler? Changed;

    /// <summary>True for the new version's name.</summary>
    public bool RenameFile
    {
        get => Rename.IsChecked == true;
        set => (value ? Rename : Keep).IsChecked = true;
    }

    /// <summary>Fills the file names in.</summary>
    public void Show(RenameQuestion question)
    {
        ArgumentNullException.ThrowIfNull(question);
        KeepNote.Text = question.KeepNote;
        RenameNote.Text = question.RenameNote;
        AutomationProperties.SetHelpText(Keep, question.KeepNote);
        AutomationProperties.SetHelpText(Rename, question.RenameNote);
    }

    public void FocusChoice() => (RenameFile ? Rename : Keep).Focus();

    private void Choice_Checked(object sender, RoutedEventArgs e) => Changed?.Invoke(this, EventArgs.Empty);
}
