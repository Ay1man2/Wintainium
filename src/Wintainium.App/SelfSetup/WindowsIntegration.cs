using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Wintainium.Core;
using Wintainium.Core.Logging;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.SelfSetup;

/// <summary>The taskbar ID, shortcuts and the Settings > Apps entry.</summary>
[SupportedOSPlatform("windows")]
internal static class WindowsIntegration
{
    /// <summary>The taskbar ID v0.3.0 used, so pinned shortcuts keep working (H-01).</summary>
    public const string AppId = "Ay1man2.Wintainium";

    public const string ShortcutDescription = "Wintainium: keep hand-installed apps up to date";

    /// <summary>H-01: this process and its windows share the shortcuts' taskbar button.</summary>
    public static void SetProcessAppId()
    {
        try
        {
            _ = SetCurrentProcessExplicitAppUserModelID(AppId);
        }
        catch (EntryPointNotFoundException)
        {
            // very old Windows: one button per process is still fine
        }
    }

    /// <summary>N-07 / H-01 / H-02: Desktop and Start menu shortcuts to <paramref name="exe"/>, with its icon and taskbar ID.</summary>
    public static void CreateShortcuts(string? exe, bool desktop, bool startMenu, ILog log)
    {
        if (exe is null)
        {
            log.Write("Could not create shortcuts: Wintainium's own location is unknown.", LogColor.Yellow);
            return;
        }

        foreach (string folder in ShortcutFolders(desktop, startMenu))
        {
            if (folder.Length == 0)
            {
                log.Write("Could not create a shortcut: Windows reports no folder for it.", LogColor.Yellow);
                continue;
            }

            try
            {
                ShellLink.Write(Path.Combine(folder, ShortcutRefresh.FileName), exe, "", Path.GetDirectoryName(exe) ?? "", ShortcutDescription, exe, AppId);
            }
#pragma warning disable CA1031 // one failed shortcut must not stop the other, whatever the shell throws
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log.Write($"Could not create a shortcut in {folder}: {ex.Message}", LogColor.Yellow);
            }
        }
    }

    /// <summary>
    /// X-44: after an install or update, puts right the user's own Wintainium shortcuts that are old
    /// or broken: Desktop, Start menu and taskbar pins. Never adds one, and never fails the update.
    /// </summary>
    public static void RefreshShortcuts(string exe)
    {
        foreach (string lnk in ExistingShortcuts())
        {
            try
            {
                if (ShortcutRefresh.Plan(ShellLink.Read(lnk), exe, AppId, ShortcutRefresh.IsGone) is ShortcutFix fix)
                {
                    ShellLink.Update(lnk, fix, exe, ShortcutDescription, AppId);
                }
            }
#pragma warning disable CA1031 // Wintainium is installed either way, whatever the shell throws for one shortcut
            catch (Exception)
#pragma warning restore CA1031
            {
                // it stays as it was; Setup can write a new one
            }
        }
    }

    /// <summary>
    /// The shortcuts that exist now. A test install (WINTAINIUM_INSTALL_DIR) never sees the real ones:
    /// it gets the Desktop, Programs and TaskBar folders inside WINTAINIUM_SHORTCUT_DIR, or none.
    /// </summary>
    private static List<string> ExistingShortcuts()
    {
        List<string> folders = ShortcutFolders(true, true);
        if (folders.Count == 0)
        {
            return [];
        }

        string pins = SelfInstaller.IsTestInstall()
            ? Path.Combine(Path.GetDirectoryName(folders[0])!, "TaskBar")
            : Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar");

        var found = new List<string>();
        foreach (string folder in folders)
        {
            string lnk = Path.Combine(folder, ShortcutRefresh.FileName);
            if (folder.Length > 0 && File.Exists(lnk))
            {
                found.Add(lnk);
            }
        }

        try
        {
            if (Directory.Exists(pins))
            {
                found.AddRange(Directory.GetFiles(pins, "*.lnk").Where(f => ShortcutRefresh.IsPinName(Path.GetFileName(f))));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the other shortcuts are still looked at
        }

        return found;
    }

    /// <summary>Which of the Desktop and Start menu shortcuts exist and open the copy in <paramref name="dir"/>.</summary>
    public static (bool Desktop, bool StartMenu) OwnShortcuts(string dir)
    {
        return (Has(ShortcutFolders(true, false)), Has(ShortcutFolders(false, true)));

        bool Has(List<string> folders)
        {
            if (folders.Count == 0 || folders[0].Length == 0)
            {
                return false;
            }

            string lnk = Path.Combine(folders[0], ShortcutRefresh.FileName);
            try
            {
                return File.Exists(lnk) && ShellLink.Target(lnk) is { Length: > 0 } target
                    && SelfInstaller.SameFolder(Path.GetDirectoryName(target) ?? "", dir);
            }
#pragma warning disable CA1031 // a shortcut that can't be read isn't ours, whatever the shell throws
            catch (Exception)
#pragma warning restore CA1031
            {
                return false;
            }
        }
    }

    /// <summary>I-06: deletes the Desktop and Start menu shortcuts that point into the install folder.</summary>
    public static void RemoveShortcuts(string dir, bool desktop = true, bool startMenu = true, ILog? log = null)
    {
        foreach (string folder in ShortcutFolders(desktop, startMenu))
        {
            if (folder.Length == 0)
            {
                continue;
            }

            string lnk = Path.Combine(folder, ShortcutRefresh.FileName);
            if (!File.Exists(lnk))
            {
                continue;
            }

            try
            {
                string? target = ShellLink.Target(lnk);
                if (!string.IsNullOrEmpty(target) && SelfInstaller.SameFolder(Path.GetDirectoryName(target) ?? "", dir))
                {
                    File.Delete(lnk);
                }
            }
#pragma warning disable CA1031 // uninstall goes on whatever the shell throws for one shortcut
            catch (Exception ex)
#pragma warning restore CA1031
            {
                // after an uninstall, a shortcut left behind only points at nothing
                log?.Write($"Could not remove the shortcut in {folder}: {ex.Message}", LogColor.Yellow);
            }
        }
    }

    /// <summary>I-05: the Settings > Apps entry, per user. Skipped for test installs.</summary>
    public static void Register(string dir, string exe, Version version)
    {
        if (SelfInstaller.IsTestInstall())
        {
            return;
        }

        try
        {
            using RegistryKey k = Registry.CurrentUser.CreateSubKey(SelfInstaller.UninstallKey);
            k.SetValue("DisplayName", AppInfo.Name);
            k.SetValue("DisplayVersion", SelfInstaller.ShortVersion(version));
            k.SetValue("Publisher", "Ay1man2");
            k.SetValue("DisplayIcon", exe + ",0");
            k.SetValue("InstallLocation", dir);
            k.SetValue("UninstallString", SelfInstaller.Quote(exe) + " --uninstall");
            k.SetValue("URLInfoAbout", "https://github.com/" + AppInfo.Repo);
            k.SetValue("NoModify", 1, RegistryValueKind.DWord);
            k.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            k.SetValue("EstimatedSize", SelfInstaller.SizeKb(dir), RegistryValueKind.DWord);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // the entry is a convenience; Wintainium works without it
        }
    }

    public static void Unregister()
    {
        if (SelfInstaller.IsTestInstall())
        {
            return;
        }

        try
        {
            Registry.CurrentUser.DeleteSubKeyTree(SelfInstaller.UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            // nothing more to do
        }
    }

    /// <summary>
    /// N1: folders a browser saves downloads into. A portable.txt there may have been put there by a
    /// website, so a Wintainium.exe there never runs in place.
    /// </summary>
    public static IReadOnlyList<string> DropFolders()
    {
        var folders = new List<string>
        {
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Path.GetTempPath(),
        };
        if (DownloadsFolder() is string downloads)
        {
            folders.Add(downloads);
        }

        return folders;
    }

    /// <summary>The user's Downloads folder, wherever they moved it; null when Windows reports none.</summary>
    public static string? DownloadsFolder()
    {
        if (SHGetKnownFolderPath(DownloadsFolderId, 0, IntPtr.Zero, out IntPtr p) != 0)
        {
            return null;
        }

        try
        {
            return Marshal.PtrToStringUni(p);
        }
        finally
        {
            Marshal.FreeCoTaskMem(p);
        }
    }

    private static readonly Guid DownloadsFolderId = new("374DE290-123F-4565-9164-39C4925E467B");

    /// <summary>True if another process is running that exe (an open Wintainium window).</summary>
    public static bool OtherInstanceRunning(string exe) => AnyInstance(exe, _ => true);

    /// <summary>
    /// X-60: asks every open copy of that exe to close, as its X button does. A copy that is still working asks
    /// first, and one with a question open doesn't close.
    /// </summary>
    public static void AskToClose(string exe) => AnyInstance(exe, p =>
    {
        p.CloseMainWindow();
        return false;
    });

    /// <summary>Goes through the other processes running that exe until <paramref name="stop"/> says true.</summary>
    private static bool AnyInstance(string exe, Func<Process, bool> stop)
    {
        int me = Environment.ProcessId;
        foreach (Process p in Process.GetProcessesByName("Wintainium"))
        {
            using (p)
            {
                try
                {
                    if (p.Id != me && p.MainModule?.FileName is string f && SelfInstaller.SameFolder(f, exe) && stop(p))
                    {
                        return true;
                    }
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
                {
                    // ended meanwhile, or not ours to look at
                }
            }
        }

        return false;
    }

    /// <summary>
    /// The Desktop and Start menu folders. A test install (WINTAINIUM_INSTALL_DIR) never touches the
    /// real ones: it gets those inside WINTAINIUM_SHORTCUT_DIR, or none.
    /// </summary>
    private static List<string> ShortcutFolders(bool desktop, bool startMenu)
    {
        string? test = Environment.GetEnvironmentVariable("WINTAINIUM_SHORTCUT_DIR");
        if (SelfInstaller.IsTestInstall() && string.IsNullOrEmpty(test))
        {
            return [];
        }

        var folders = new List<string>();
        if (desktop)
        {
            folders.Add(SelfInstaller.IsTestInstall() ? Path.Combine(test!, "Desktop") : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory));
        }

        if (startMenu)
        {
            folders.Add(SelfInstaller.IsTestInstall() ? Path.Combine(test!, "Programs") : Environment.GetFolderPath(Environment.SpecialFolder.Programs));
        }

        return folders;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SetCurrentProcessExplicitAppUserModelID(string appId);

    [DllImport("shell32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHGetKnownFolderPath([MarshalAs(UnmanagedType.LPStruct)] Guid rfid, uint flags, IntPtr token, out IntPtr path);
}
