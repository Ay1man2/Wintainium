using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;
using Wintainium.Core.Token;
using Wintainium.Core.VirusTotal;

namespace Wintainium.App.Ui;

/// <summary>The 5-step setup wizard: welcome, folders, free keys, scan, shortcuts (Show-SetupWizard).</summary>
public partial class SetupWizard : Window
{
    private readonly AppSession session;
    private readonly IShell shell;
    private readonly Func<Window, IReadOnlyList<string>, int> scan;
    private readonly Action<bool, bool> makeShortcuts;
    private readonly UIElement[] pages;
    private int page = 1;
    private int scanned;
    private bool keysOnly;
    private bool keySaved;

    /// <param name="scan">Opens the scan window over the wizard with extra folders; returns how many apps were added.</param>
    /// <param name="makeShortcuts">Creates the Desktop and/or Start menu shortcut.</param>
    public SetupWizard(Window owner, AppSession session, IShell shell, Func<Window, IReadOnlyList<string>, int> scan, Action<bool, bool> makeShortcuts)
    {
        ArgumentNullException.ThrowIfNull(owner);
        InitializeComponent();
        Owner = owner;
        Icon = owner.Icon;
        this.session = session;
        this.shell = shell;
        this.scan = scan;
        this.makeShortcuts = makeShortcuts;
        pages = [P1, P2, P3, P4, P5];
        InstallBox.Text = session.InstallRoot;
        DownloadBox.Text = session.DownloadDir;
        session.Token.ReadSaved(NullLog.Instance);
        ShowResult(TokenResult, SetupSteps.TokenStatus(session.Token.HasSavedToken, session.Token.Expires), Palette.Muted);
        ShowResult(KeyResult, VirusTotalKeyCheck.Status(session.VirusTotal.Keys.HasSavedKey), Palette.Muted);
        (session.Settings.Font == Settings.OriginalFont ? FontSegoe : FontMontserrat).IsChecked = true;
        FontMontserrat.Checked += (_, _) => PickFont(Settings.DefaultFont);
        FontSegoe.Checked += (_, _) => PickFont(Settings.OriginalFont);
        SetPage(1);
    }

    /// <summary>Shows the wizard; closing or cancelling still counts as seen (N-08).</summary>
    public static void Run(Window owner, AppSession session, IShell shell, Func<Window, IReadOnlyList<string>, int> scan, Action<bool, bool> makeShortcuts)
    {
        new SetupWizard(owner, session, shell, scan, makeShortcuts).ShowDialog();
        SetupSteps.MarkSeen(session);
    }

    /// <summary>Only the step with the keys, from a VirusTotal box. True when a VirusTotal key was saved.</summary>
    public static bool RunKeys(Window owner, AppSession session, IShell shell)
    {
        var w = new SetupWizard(owner, session, shell, (_, _) => 0, (_, _) => { }) { keysOnly = true };
        w.SetPage(3);
        w.StepLabel.Visibility = Visibility.Collapsed;
        w.WBack.Visibility = Visibility.Collapsed;
        w.WNext.Content = "Done";
        w.KeyBox.Focus();
        w.ShowDialog();
        return w.keySaved;
    }

    /// <summary>X-31: used and saved at once, so Finish isn't needed for it.</summary>
    private void PickFont(string font)
    {
        UiFonts.Apply(font);
        try
        {
            session.Settings.Save("font", font);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or InvalidOperationException)
        {
            FontNote.Text = $"{ex.Message} The font is back to the earlier one the next time Wintainium starts.";
            FontNote.Foreground = Palette.Red;
        }
    }

    private void SetPage(int n)
    {
        page = n;
        for (int i = 0; i < pages.Length; i++)
        {
            pages[i].Visibility = i + 1 == n ? Visibility.Visible : Visibility.Collapsed;
        }

        StepLabel.Text = SetupSteps.StepLabel(n);
        WBack.Visibility = n > 1 ? Visibility.Visible : Visibility.Hidden;
        WNext.Content = n == SetupSteps.Pages ? "Finish" : "Next";
    }

    private void WBack_Click(object sender, RoutedEventArgs e)
    {
        if (page > 1)
        {
            SetPage(page - 1);
        }
    }

    private async void WNext_Click(object sender, RoutedEventArgs e)
    {
        if (keysOnly)
        {
            // a key that was pasted but not checked yet isn't dropped
            if (KeyBox.Password.Trim().Length == 0 || await CheckKeyAsync())
            {
                Close();
            }

            return;
        }

        if (page < SetupSteps.Pages)
        {
            SetPage(page + 1);
            return;
        }

        SetupSteps.Finish(session, InstallBox.Text, DownloadBox.Text);
        makeShortcuts(SCDesktop.IsChecked == true, SCStart.IsChecked == true);
        Close();
    }

    private void WCancel_Click(object sender, RoutedEventArgs e) => Close();

    private void BrowseInstall_Click(object sender, RoutedEventArgs e) => PickFolder(InstallBox);

    private void BrowseDownload_Click(object sender, RoutedEventArgs e) => PickFolder(DownloadBox);

    private void PickFolder(TextBox box)
    {
        var d = new OpenFolderDialog();
        string current = box.Text.Trim();
        if (current.Length > 0 && Directory.Exists(current))
        {
            d.InitialDirectory = current;
        }

        if (d.ShowDialog(this) == true)
        {
            box.Text = d.FolderName;
        }
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e) => WebPage.Open(GitHubTokenCheck.TokenPageUrl, shell, session.Log);

    private void OpenVirusTotal_Click(object sender, RoutedEventArgs e) => WebPage.Open(VirusTotalKeyCheck.KeyPageUrl, shell, session.Log);

    private async void CheckKey_Click(object sender, RoutedEventArgs e) => await CheckKeyAsync();

    /// <summary>True when the key works and was saved.</summary>
    private async Task<bool> CheckKeyAsync()
    {
        if (!CheckKey.IsEnabled)
        {
            return false; // still checking
        }

        ShowResult(KeyResult, "Checking with VirusTotal...", Palette.Muted);
        CheckKey.IsEnabled = false;
        try
        {
            string plain = KeyBox.Password;
            VirusTotalReports vt = session.VirusTotal;
            (string text, bool saved) = await Task.Run(() => VirusTotalKeyCheck.CheckAndSaveAsync(vt.Http, vt.Keys, vt.Limit, plain));
            ShowResult(KeyResult, text, saved ? Palette.Green : Palette.Red);
            if (saved)
            {
                keySaved = true;
                KeyBox.Password = "";
            }

            return saved;
        }
#pragma warning disable CA1031 // saving can fail (disk, DPAPI): say so in the wizard
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ShowResult(KeyResult, $"{ex.Message} Nothing was saved.", Palette.Red);
            return false;
        }
        finally
        {
            CheckKey.IsEnabled = true;
        }
    }

    /// <summary>A line under a key's box, which takes no room while it is empty.</summary>
    private static void ShowResult(TextBlock line, string text, Brush color)
    {
        line.Text = text;
        line.Foreground = color;
        line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void CheckToken_Click(object sender, RoutedEventArgs e)
    {
        ShowResult(TokenResult, "Checking with GitHub...", Palette.Muted);
        CheckToken.IsEnabled = false;
        try
        {
            string plain = TokenBox.Password;
            (string text, bool saved) = await Task.Run(() => SetupSteps.CheckAndSaveTokenAsync(session.Http, session.Token, plain));
            ShowResult(TokenResult, text, saved ? Palette.Green : Palette.Red);
            if (saved)
            {
                TokenBox.Password = "";
            }
        }
#pragma warning disable CA1031 // saving can fail (disk, DPAPI): say so in the wizard
        catch (Exception ex)
#pragma warning restore CA1031
        {
            ShowResult(TokenResult, $"{ex.Message} Nothing was saved.", Palette.Red);
        }
        finally
        {
            CheckToken.IsEnabled = true;
        }
    }

    private void ScanNow_Click(object sender, RoutedEventArgs e)
    {
        // the scan should look in the folder picked on step 2 as well
        string inst = InstallBox.Text.Trim();
        scanned += scan(this, inst.Length > 0 ? [inst] : []);
        ScanResultText.Text = SetupSteps.ScanResult(scanned);
    }
}
