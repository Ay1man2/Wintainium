using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>What the toolbar and context menu do with one row (Start-App, Remove-AppEntry, ...).</summary>
public static partial class RowActions
{
    public const string SelectFirst = "Select an app in the list first.";

    /// <summary>R-05: the message when an action needs a row and none is selected.</summary>
    public static AppRow? Require(AppRow? row, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (row is null)
        {
            log.Write(SelectFirst, LogColor.Yellow);
        }

        return row;
    }

    /// <summary>
    /// R-01: starts "launch" or the program in its own folder. A mod or data pack has nothing to
    /// run, so its folder opens instead.
    /// </summary>
    public static void Launch(AppRow row, IShell shell, ILog log)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(log);
        string start = row.Exe;
        if (row.Entry.Launch.Length > 0)
        {
            start = row.Entry.ExpandedLaunch;
        }
        else if (!Runnable().IsMatch(Path.GetExtension(start)))
        {
            string dir = ZipInstaller.AppFolder(row.Entry);
            if (Directory.Exists(dir))
            {
                log.Write($"  {row.App} has no program to start. Opening its folder.");
                shell.OpenFolder(dir);
            }
            else
            {
                log.Write($"  Folder not found: {dir}", LogColor.Red);
            }

            return;
        }

        if (!File.Exists(start) && !Directory.Exists(start))
        {
            log.Write($"  Not found: {start}", LogColor.Red);
            return;
        }

        log.Write($"  Starting {row.App}.");
        shell.TryStart(start, Path.GetDirectoryName(start) ?? "", log);
    }

    /// <summary>R-02: the app's folder in Explorer.</summary>
    public static void OpenFolder(AppRow row, IShell shell, ILog log)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(shell);
        ArgumentNullException.ThrowIfNull(log);
        string dir = ZipInstaller.AppFolder(row.Entry);
        if (Directory.Exists(dir))
        {
            shell.OpenFolder(dir);
        }
        else
        {
            log.Write($"Folder not found: {dir}", LogColor.Red);
        }
    }

    /// <summary>R-03: the release page, or a note that there is none.</summary>
    public static void OpenPage(AppRow row, IShell shell, ILog log)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(log);
        if (row.Page.Length > 0)
        {
            WebPage.Open(row.Page, shell, log);
        }
        else
        {
            log.Write($"No release page is set for {row.App}.", LogColor.Yellow);
        }
    }

    /// <summary>R-04: asks first; removes the entry and its saved lookup. Files stay. True when removed.</summary>
    public static bool Remove(AppRow row, AppSession session, IUserPrompts prompts)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(prompts);
        if (!prompts.Confirm($"Remove {row.App} from the list? Its files stay where they are."))
        {
            return false;
        }

        session.List.Remove(row.App);
        session.List.Save();
        if (session.Cache.Remove(row.App))
        {
            session.Cache.Save();
        }

        session.Log.Write($"  Removed {row.App} from the list.", LogColor.Green);
        return true;
    }

    /// <summary>Update selected: an app that isn't marked UPDATE is only updated after asking.</summary>
    public static bool ConfirmUpdate(AppRow row, IUserPrompts prompts)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(prompts);
        string question = row.Status == Statuses.ExeNotFound ? $"{row.App} wasn't found on this PC. Get its latest version?"
            : row.Status == Statuses.NoWindowsFile ? $"The latest release of {row.App} has no Windows file. Run its update anyway?"
            : row.Status == Statuses.Paused ? PausedQuestion(row)
            : $"{row.App} is {row.Status}. Run its update anyway?";
        return row.Status == Statuses.Update || prompts.Confirm(question);
    }

    /// <summary>X-70: says what the row said before the pause, so nobody installs the same version again unasked.</summary>
    private static string PausedQuestion(AppRow row) => row.StatusBeforePause switch
    {
        Statuses.UpToDate => $"Updates of {row.App} are paused, and it is already up to date. Run its update anyway?",
        Statuses.NoWindowsFile => $"Updates of {row.App} are paused, and its latest release has no Windows file. Run its update anyway?",
        Statuses.Skipped => $"Updates of {row.App} are paused, and {row.LatestTag} is skipped. Update it this once?",
        _ => $"Updates of {row.App} are paused. Update it this once?",
    } + " It stays paused afterwards.";

    /// <summary>X-28: the row's release is not shown as an update until a newer one comes out. True when saved.</summary>
    public static bool Skip(AppRow row, AppSession session)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(session);
        if (row.Status != Statuses.Update)
        {
            return false;
        }

        if (SkippedVersion.CannotSkip(row.Entry, row.LatestTag) is string why)
        {
            session.Log.Write($"  {why}", LogColor.Yellow);
            return false;
        }

        if (EntryEdits.Find(session, row) is not AppEntry entry)
        {
            return false;
        }

        entry.SkipTag = row.LatestTag;
        session.List.Save();
        session.Log.Write($"  {row.App} {row.LatestTag} is skipped. The next version will show as UPDATE again. To take this back, right-click it and choose Stop skipping.", LogColor.Green);
        return true;
    }

    /// <summary>X-28: the skipped release is offered again. True when saved.</summary>
    public static bool StopSkipping(AppRow row, AppSession session)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(session);
        if (EntryEdits.Find(session, row) is not AppEntry { SkipTag.Length: > 0 } entry)
        {
            return false;
        }

        session.Log.Write($"  {row.App} {entry.SkipTag} is no longer skipped.", LogColor.Green);
        entry.SkipTag = "";
        session.List.Save();
        return true;
    }

    /// <summary>X-70: nothing can be paused for an app without releases to look up, unless it already is.</summary>
    public static bool CanPause(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return row.Entry.Paused || row.Status != Statuses.CantTrack;
    }

    /// <summary>X-70: pauses the app's updates, or resumes them when they are paused. True when saved.</summary>
    public static bool PauseOrResume(AppRow row, AppSession session)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(session);
        bool pause = !row.Entry.Paused;
        if (!CanPause(row) || EntryEdits.Find(session, row) is not AppEntry entry)
        {
            return false;
        }

        entry.Paused = pause;
        session.List.Save();
        session.Log.Write(pause
            ? $"  Updates of {row.App} are paused. To get them again, right-click it and choose Resume updates."
            : $"  Updates of {row.App} are no longer paused.", LogColor.Green);
        return true;
    }

    /// <summary>K-06: turns the gold self row on or off, saves it, and updates the rows at once.</summary>
    public static void SetGold(AppSession session, bool on)
    {
        ArgumentNullException.ThrowIfNull(session);
        session.Settings.Save("goldSelf", on);
        foreach (AppRow r in session.Rows.Where(r => r.Self))
        {
            r.Gold = on;
        }
    }

    [GeneratedRegex(@"^\.(exe|bat|cmd|lnk)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Runnable();
}
