using System.IO;
using System.Windows;
using System.Windows.Interop;
using Wintainium.App.SelfSetup;
using Wintainium.Core;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.Ui;

/// <summary>Says that a download updated this installed copy, and removes that download when asked to (X-59).</summary>
public partial class UpdatedDialog : BoxWindow
{
    private readonly OwnUpdate update;
    private readonly string ownExe;
    private bool deleted;

    private UpdatedDialog(Window owner, OwnUpdate update, string ownExe)
    {
        InitializeComponent();
        Over(owner);
        this.update = update;
        this.ownExe = ownExe;
        From.Text = "v" + SelfInstaller.ShortVersion(update.From);
        To.Text = "v" + AppInfo.Version;
        string where = update.Where(WindowsIntegration.DownloadsFolder(), Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        Note.Text = $"You don't need the downloaded file any more. Feel free to delete {Path.GetFileName(update.File)} {where}.";
        if (!File.Exists(update.File))
        {
            Note.Visibility = DeleteButton.Visibility = Visibility.Collapsed;
        }
    }

    /// <summary>True when the download was deleted: to the Recycle Bin, or for good where Windows has none and asked first.</summary>
    public static bool Tell(Window owner, OwnUpdate update, string ownExe)
    {
        var d = new UpdatedDialog(owner, update, ownExe);
        d.ShowDialog();
        return d.deleted;
    }

    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        DeleteButton.IsEnabled = false;
        Problem.Visibility = Visibility.Collapsed;
        try
        {
            bool same = await Task.Run(() =>
            {
                // the download started this copy and may need a moment to exit
                for (int i = 0; i < 20 && SelfInstaller.InUse(update.File); i++)
                {
                    Thread.Sleep(100);
                }

                return update.IsStillTheDownload(ownExe);
            });
            if (!IsVisible)
            {
                return; // OK was pressed meanwhile: nothing is deleted
            }

            if (!same)
            {
                Say("That file has changed since the update, so Wintainium left it alone.");
                return;
            }

            if (RecycleBin.Move(update.File, new WindowInteropHelper(this).Handle))
            {
                deleted = true;
                Answered();
                return;
            }

            DeleteButton.IsEnabled = true;
        }
        catch (FileNotFoundException)
        {
            Say("The file is already gone.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Say($"The file could not be deleted: {ex.Message}");
            DeleteButton.IsEnabled = true;
        }
    }

    private void Say(string problem)
    {
        Problem.Text = problem;
        Problem.Visibility = Visibility.Visible;
    }
}
