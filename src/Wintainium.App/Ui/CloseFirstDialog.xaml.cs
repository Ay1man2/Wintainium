using System.Windows;
using System.Windows.Threading;
using Wintainium.App.SelfSetup;

namespace Wintainium.App.Ui;

/// <summary>
/// Shown while the installed copy is open and has to close first: for an update of Wintainium itself, or to remove
/// it (X-60). It asks that copy to close, the way its X button does, and goes on by itself once the copy is gone.
/// It never ends a process.
/// </summary>
public partial class CloseFirstDialog : BoxWindow
{
    /// <summary>
    /// A copy that is still open after this long is asking something, or can't close. Closing itself takes up to
    /// 3 seconds, when a file is being saved (App.OnExit).
    /// </summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly string installedExe;
    private readonly string doing;
    private readonly string next;
    private readonly Func<bool> busy;
    private readonly DispatcherTimer look = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private DateTime askedAt;
    private bool closing;
    private bool free;

    private CloseFirstDialog(string installedExe, string doing, string next, Func<bool> busy)
    {
        InitializeComponent();
        this.installedExe = installedExe;
        this.doing = doing;
        this.next = next;
        this.busy = busy;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        ShowInTaskbar = true;
        look.Tick += (_, _) => Look();
        Closed += (_, _) => look.Stop();
        Loaded += (_, _) =>
        {
            Activate();
            look.Start();
        };
    }

    /// <summary>Before an update: true once the installed exe can be replaced, false when cancelled.</summary>
    /// <param name="busy">True while the installed exe can't be replaced.</param>
    /// <param name="agreed">UPDATE was clicked in the installed copy, so nothing is asked again.</param>
    public static bool Update(string installedExe, string version, Func<bool> busy, bool agreed)
    {
        var d = new CloseFirstDialog(installedExe, $"Updating Wintainium to v{version}", "The update then goes on by itself.", busy);
        d.Question = $"Update Wintainium to v{version}?";
        d.Note.Text = "Wintainium is open. It will close and open again with the new version. Your app list and settings stay as they are.";
        d.MainButton.Content = "Update now";
        return d.Wait(agreed);
    }

    /// <summary>Before an uninstall that was already confirmed: true once no other copy is open, false when cancelled.</summary>
    public static bool Remove(string installedExe) =>
        new CloseFirstDialog(installedExe, "Removing Wintainium", "It is then removed.", () => WindowsIntegration.OtherInstanceRunning(installedExe)).Wait(agreed: true);

    private bool Wait(bool agreed)
    {
        if (agreed)
        {
            Loaded += (_, _) => AskToClose();
        }

        ShowDialog();
        return free;
    }

    private void Main_Click(object sender, RoutedEventArgs e) => AskToClose();

    private void AskToClose()
    {
        closing = true;
        askedAt = DateTime.UtcNow;
        MainButton.Content = "Try again";
        MainButton.IsEnabled = false;
        Question = doing;
        Note.Text = "Closing Wintainium...";
        WindowsIntegration.AskToClose(installedExe);
    }

    private void Look()
    {
        if (!busy())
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
                ? $"It may be asking you something, or still be working. Answer it or close its window. {next}"
                : $"Another program, such as your antivirus, is using it. Wait a moment. {next}";
            MainButton.IsEnabled = true;
        }
    }
}
