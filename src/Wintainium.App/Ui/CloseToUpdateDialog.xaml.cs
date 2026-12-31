using System.Windows;
using System.Windows.Threading;
using Wintainium.App.SelfSetup;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.Ui;

/// <summary>
/// Shown by a new Wintainium.exe while the installed copy is open (X-60). It asks that copy to close, the way its X
/// button does, and goes on by itself once the copy is gone. It never ends a process.
/// </summary>
public partial class CloseToUpdateDialog : BoxWindow
{
    /// <summary>A copy that is still open after this long is asking something, or can't close.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(4);

    private readonly string installedExe;
    private readonly string version;
    private readonly DispatcherTimer look = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime askedAt;
    private bool closing;
    private bool free;

    private CloseToUpdateDialog(string installedExe, string version, bool agreed)
    {
        InitializeComponent();
        this.installedExe = installedExe;
        this.version = version;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        Question = $"Update Wintainium to v{version}?";
        Note.Text = "Wintainium is open. It will close and open again with the new version. Your app list and settings stay as they are.";
        look.Tick += (_, _) => Look();
        Closed += (_, _) => look.Stop();
        Loaded += (_, _) =>
        {
            Activate();
            look.Start();
            if (agreed)
            {
                AskToClose();
            }
        };
    }

    /// <summary>True once the installed exe can be replaced; false when cancelled.</summary>
    /// <param name="agreed">The person clicked UPDATE in the installed copy, so nothing is asked again.</param>
    public static bool Wait(string installedExe, string version, bool agreed)
    {
        var d = new CloseToUpdateDialog(installedExe, version, agreed);
        d.ShowDialog();
        return d.free;
    }

    private void Main_Click(object sender, RoutedEventArgs e) => AskToClose();

    private void AskToClose()
    {
        closing = true;
        askedAt = DateTime.UtcNow;
        MainButton.IsEnabled = false;
        Question = $"Updating Wintainium to v{version}";
        Note.Text = "Closing Wintainium...";
        WindowsIntegration.AskToClose(installedExe);
    }

    private void Look()
    {
        if (!SelfInstaller.InUse(installedExe))
        {
            free = true;
            Answered();
        }
        else if (closing && DateTime.UtcNow - askedAt > Patience)
        {
            closing = false;
            bool open = WindowsIntegration.OtherInstanceRunning(installedExe);
            Question = open ? "Wintainium is still open" : "Wintainium's file is still in use";
            Note.Text = open
                ? "It may be asking you something, or still be working. Answer it or close its window. The update then goes on by itself."
                : "Another program, such as your antivirus, is using it. The update goes on by itself as soon as it's free.";
            MainButton.Content = "Try again";
            MainButton.IsEnabled = true;
        }
    }
}
