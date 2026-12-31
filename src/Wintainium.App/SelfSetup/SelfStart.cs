using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using System.Windows;
using Wintainium.Core;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.SelfSetup;

/// <summary>
/// What the v0.3.0 launcher did before Wintainium opened: install or update the per-user copy,
/// --install-only and --uninstall (I-01 to I-11).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class SelfStart
{
    private static Version Own => Assembly.GetExecutingAssembly().GetName().Version ?? new Version(0, 0, 0);

    /// <summary>
    /// A published Wintainium.exe carries its code inside, so its assembly has no file of its own; a
    /// development build loads Wintainium.dll from disk and always runs in place. A Wintainium.dll put
    /// next to the published exe doesn't change this.
    /// </summary>
#pragma warning disable IL3000 // an empty Location is exactly what this checks for
    private static bool SingleFile => string.IsNullOrEmpty(typeof(SelfStart).Assembly.Location);
#pragma warning restore IL3000

    /// <summary>The installed exe's own file version, for an install whose marker is missing or unreadable.</summary>
    private static Version? ExeVersion(string exe)
    {
        try
        {
            FileVersionInfo fi = FileVersionInfo.GetVersionInfo(exe);
            var v = new Version(fi.FileMajorPart, fi.FileMinorPart, fi.FileBuildPart, fi.FilePrivatePart);
            return v == new Version(0, 0, 0, 0) ? null : v;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Installs or starts the installed copy when needed. Returns null when this process should go
    /// on to open the window here, otherwise the exit code.
    /// </summary>
    public static int? Run(IReadOnlyList<string> args, bool installOnly)
    {
        string here = AppContext.BaseDirectory;
        string dir = SelfInstaller.InstallDir();
        string? ownExe = Environment.ProcessPath;
        bool agreed = OwnUpdate.TakeAgreed(Path.Combine(dir, SelfInstaller.ExeName)); // always, so the copy started next doesn't get it
        switch (SelfInstaller.Decide(here, dir, SingleFile, Own, WindowsIntegration.DropFolders(), ExeVersion))
        {
            case StartMode.RunHere:
                bool ok = RefreshInstalledCopy(here, dir, ownExe, installOnly);
                return installOnly ? (ok ? 0 : 1) : null;
            case StartMode.InstallAndStart:
                bool first = !installOnly && SelfInstaller.IsFirstInstall(dir);
                OwnUpdate? update = ownExe is null ? null : OwnUpdate.Before(dir, Own, ownExe, ExeVersion);
                if (ownExe is null || !(first ? AskAndInstall(ownExe, dir) : Install(ownExe, dir, installOnly, agreed)))
                {
                    return 1;
                }

                return installOnly ? 0 : StartInstalled(dir, args, first, update);
        }

        return installOnly ? 0 : StartInstalled(dir, args, justInstalled: false);
    }

    /// <summary>The installed copy, replaced by hand with a newer exe, updates its marker, Settings > Apps entry and shortcuts.</summary>
    private static bool RefreshInstalledCopy(string here, string dir, string? ownExe, bool quiet)
    {
        if (ownExe is null || !SelfInstaller.SameFolder(here, dir))
        {
            return true;
        }

        Version? mark = SelfInstaller.ReadMarker(here);
        if (mark is null || Own <= mark)
        {
            return true;
        }

        try
        {
            File.WriteAllText(Path.Combine(here, SelfInstaller.Marker), Own.ToString());
            SelfInstaller.RemoveLegacyFiles(here);
            WindowsIntegration.Register(here, ownExe, Own);
            if (SingleFile)
            {
                WindowsIntegration.RefreshShortcuts(ownExe);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!quiet)
            {
                MessageBox.Show("Wintainium could not update its files:\n\n" + ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            }

            return false;
        }
    }

    /// <summary>The first install: a window says what will happen and asks for the shortcuts. False when cancelled or failed.</summary>
    private static bool AskAndInstall(string ownExe, string dir)
    {
        // an app list kept by an earlier uninstall also kept the font
        ShowBoxes(dir);
        var problems = new MemoryLog();
        var window = new Ui.InstallWindow(SelfInstaller.ShortVersion(Own), dir, (desktop, startMenu) =>
        {
            if (!Install(ownExe, dir, quiet: false))
            {
                return false;
            }

            WindowsIntegration.CreateShortcuts(Path.Combine(dir, SelfInstaller.ExeName), desktop, startMenu, problems);
            if (problems.Lines.Count > 0)
            {
                MessageBox.Show(
                    $"Wintainium is installed, but not every shortcut could be made.\n\n{string.Join("\n\n", problems.Lines.Select(l => l.Text))}\n\nYou can try again later with More > Setup.",
                    AppInfo.Name,
                    MessageBoxButton.OK,
                    MessageBoxImage.Warning);
            }

            return true;
        });
        window.ShowDialog();
        return window.Installed;
    }

    /// <summary>
    /// True once in the copy that the install window started: Setup then leaves out what that window
    /// asked already. Cleared at once, so apps started from Wintainium don't get it.
    /// </summary>
    public static bool TakeJustInstalled()
    {
        bool yes = Environment.GetEnvironmentVariable(JustInstalled) == "1";
        Environment.SetEnvironmentVariable(JustInstalled, null);
        return yes;
    }

    private const string JustInstalled = "WINTAINIUM_JUST_INSTALLED";

    /// <summary>I-01 to I-04: installs or updates the copy in the install folder. False when cancelled or failed.</summary>
    private static bool Install(string ownExe, string dir, bool quiet, bool agreed = false)
    {
        string target = Path.Combine(dir, SelfInstaller.ExeName);
        bool wasOpen = SelfInstaller.InUse(target);
        if (wasOpen && (quiet || !WaitUntilClosed(target, dir, agreed)))
        {
            return false;
        }

        try
        {
            string exe = SelfInstaller.Install(ownExe, dir, Own);
            WindowsIntegration.Register(dir, exe, Own);
            WindowsIntegration.RefreshShortcuts(exe);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            if (!quiet)
            {
                MessageBox.Show($"Wintainium could not be installed to\n{dir}\n\n{ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            }

            if (wasOpen && File.Exists(target))
            {
                // it was closed for this update, so it opens again as it was
                StartInstalled(dir, [], justInstalled: false);
            }

            return false;
        }
    }

    /// <summary>X-60: asks the open copy to close, and waits for it. False when cancelled.</summary>
    private static bool WaitUntilClosed(string target, string dir, bool agreed) => Application.Current.Dispatcher.Invoke(() =>
    {
        ShowBoxes(dir);
        return Ui.CloseFirstDialog.Update(target, SelfInstaller.ShortVersion(Own), () => SelfInstaller.InUse(target), agreed);
    });

    /// <summary>Gets Wintainium's own boxes ready before the main window: the chosen font, and closing one doesn't end the app.</summary>
    private static void ShowBoxes(string dir)
    {
        Ui.UiFonts.Apply(Settings.Load(new DataFolder(dir).SettingsFile).Font);
        Application.Current.ShutdownMode = ShutdownMode.OnExplicitShutdown;
    }

    /// <summary>Starts the installed copy and lets this one exit, so the download can be deleted.</summary>
    private static int StartInstalled(string dir, IReadOnlyList<string> args, bool justInstalled, OwnUpdate? update = null)
    {
        try
        {
            var psi = new ProcessStartInfo(Path.Combine(dir, SelfInstaller.ExeName)) { UseShellExecute = false, WorkingDirectory = dir };
            foreach (string a in args)
            {
                psi.ArgumentList.Add(a);
            }

            if (justInstalled)
            {
                psi.Environment[JustInstalled] = "1";
            }

            update?.Give(psi.Environment);

            using Process? p = Process.Start(psi);
            return 0;
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            MessageBox.Show($"Wintainium was installed to\n{dir}\nbut could not be started:\n\n{ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            return 1;
        }
    }

    /// <summary>I-06: removes the installed copy (asks first). The apps it tracks are never touched.</summary>
    public static int Uninstall()
    {
        // only ever the install folder: a marker file elsewhere doesn't make a folder an install
        string dir = SelfInstaller.InstallDir();
        if (SelfInstaller.ReadMarker(dir) is null)
        {
            MessageBox.Show("No installed copy of Wintainium was found in\n" + dir, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);
            return 1;
        }

        string installedExe = Path.Combine(dir, SelfInstaller.ExeName);
        if (MessageBox.Show(
                "Remove Wintainium from this PC?\n\nThe apps it tracks are not touched; only Wintainium itself is removed."
                    + (WindowsIntegration.OtherInstanceRunning(installedExe) ? "\n\nWintainium is open and will be closed first." : ""),
                AppInfo.Name,
                MessageBoxButton.OKCancel,
                MessageBoxImage.Question) != MessageBoxResult.OK)
        {
            return 1;
        }

        bool deleteData = MessageBox.Show(
            "Also delete your app list, settings, saved GitHub token and cache?\n\n" +
            $"Choose No to keep them in\n{dir}\nso a later install picks up where you left off.",
            AppInfo.Name,
            MessageBoxButton.YesNo,
            MessageBoxImage.Question) == MessageBoxResult.Yes;

        if (!SelfInstaller.SafeForCmd(dir))
        {
            MessageBox.Show(
                $"Wintainium can't remove its folder automatically because its name has a %, ! or \" in it:\n{dir}\n\nClose Wintainium and delete that folder yourself.",
                AppInfo.Name,
                MessageBoxButton.OK,
                MessageBoxImage.Warning);
            return 1;
        }

        // X-60: only now, so that Cancel above leaves an open window alone
        if (WindowsIntegration.OtherInstanceRunning(installedExe))
        {
            ShowBoxes(dir);
            if (!Ui.CloseFirstDialog.Remove(installedExe))
            {
                return 1;
            }
        }

        WindowsIntegration.RemoveShortcuts(dir);
        WindowsIntegration.Unregister();
        MessageBox.Show("Wintainium has been removed.", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Information);

        // last of all: this exe may be the installed one, so a short-lived cmd.exe removes the files,
        // retrying the exe until this process has exited
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "cmd.exe"), SelfInstaller.RemovalCommand(dir, deleteData))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetTempPath(),
        };
        try
        {
            using (Process.Start(psi))
            {
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            MessageBox.Show($"Some files could not be removed:\n{dir}\n\n{ex.Message}", AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Warning);
            return 1;
        }

        return 0;
    }
}
