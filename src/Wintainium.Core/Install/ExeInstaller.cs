using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.SelfInstall;
using Wintainium.Core.Session;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>
/// Updates an app that is one .exe (X-62): the new file takes the old one's place, wherever that is. Only the
/// .exe is backed up and changed, because its folder can hold other tools. The backup is a folder next to it,
/// "&lt;file&gt;.exe.backup-yyyyMMdd-HHmm", with the same record as a zip update for "Undo last update".
/// </summary>
public static class ExeInstaller
{
    public const string Method = "replace";

    /// <summary>
    /// Where the new file is downloaded to: the download folder, or "new" in it when the app itself is there,
    /// so that the download never lands on the program it is for.
    /// </summary>
    internal static string DownloadFolder(AppEntry app, string downloads)
    {
        string folder = downloads;
        while (EntryEdits.SamePath(folder, Path.GetDirectoryName(app.ExpandedExe) ?? ""))
        {
            folder = Path.Combine(folder, "new");
        }

        return folder;
    }

    /// <summary>
    /// Puts <paramref name="file"/> in the place of the app's program. When the entry says so, it also gets the new
    /// file's name (X-63): <paramref name="renamed"/> then saves the new path, and when that fails nothing is changed.
    /// Cancelling works until the program is changed, and throws.
    /// </summary>
    public static UpdateResult Install(AppEntry app, string file, InstallContext ctx, UpdateVersions versions, Action<string> renamed, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(ctx);
        ArgumentNullException.ThrowIfNull(versions);
        ArgumentNullException.ThrowIfNull(renamed);
        ILog log = ctx.Log;
        string old = app.ExpandedExe;
        if (WhyNot(app, old, file) is string why)
        {
            log.Write($"  {why}", LogColor.Yellow);
            log.Write("  Nothing was changed.", LogColor.Yellow);
            ShowDownload(file, ctx);
            return UpdateResult.NotDone;
        }

        if (ZipInstaller.IsRunning(app, ctx.Shell))
        {
            log.Write($"  {app.Name} is running. Close it and try again.", LogColor.Red);
            return UpdateResult.Running;
        }

        old = Path.GetFullPath(old);
        string dir = Path.GetDirectoryName(old)!;
        string target = Target(app, old, file, log);
        bool rename = target != old;
        string backup = ZipInstaller.BackupName(target, ctx.Now());
        log.Write($"  Backing up {old}");
        log.Write($"          to {backup}");

        // Cancel is switched off before it is checked, so no click can land in between
        ctx.Progress?.Working(canCancel: false);
        cancel.ThrowIfCancellationRequested();
        void Sleep(TimeSpan wait) => ctx.Delay(wait, CancellationToken.None).GetAwaiter().GetResult();
        var changes = new ChangeStack();
        bool recorded;
        try
        {
            Directory.CreateDirectory(backup);
            string saved = Path.Combine(backup, Path.GetFileName(old));
            LockRetry.Run(() => File.Copy(old, saved, overwrite: true), Sleep);
            if (ZipInstaller.IsRunning(app, ctx.Shell))
            {
                Archives.TryDeleteTree(backup);
                log.Write($"  {app.Name} was started meanwhile. Nothing was changed. Close it and try again.", LogColor.Red);
                return UpdateResult.Running;
            }

            RecordedFile before = UpdateRecord.Describe(old, Path.GetFileName(old), existed: true);
            if (!rename && new FileInfo(old) is { IsReadOnly: true } locked)
            {
                locked.IsReadOnly = false;
            }

            FolderUpdate.ReplaceProgram(file, target, Sleep);
            changes.Push(target, () =>
            {
                if (rename)
                {
                    FolderUpdate.Delete(target);
                }
                else
                {
                    FolderUpdate.ReplaceProgram(saved, target, Sleep);
                }
            });
            recorded = SaveRecord(app, backup, versions, UpdateRecord.Describe(target, Path.GetFileName(target), existed: !rename), rename ? before : null);
            if (rename)
            {
                renamed(target);
            }
        }
#pragma warning disable CA1031 // whatever stopped it, the old program is put back
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"  {ex.Message}", LogColor.Red);
            if (changes.Undo(Sleep).Count > 0)
            {
                log.Write($"  The update stopped part-way, and {target} could not be put back. The old version is in {backup}", LogColor.Red);
                ShowDownload(file, ctx);
                return UpdateResult.NotDone;
            }

            Archives.TryDeleteTree(backup);
            log.Write($"  Nothing was changed. {(ex is UnauthorizedAccessException ? $"Wintainium may not write in {dir}." : $"Close any program using {old} and try again.")}", LogColor.Red);
            ShowDownload(file, ctx);
            return UpdateResult.NotDone;
        }

        if (rename)
        {
            // last, so that there is a working program at every moment
            try
            {
                LockRetry.Run(() => FolderUpdate.Delete(old), Sleep);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                log.Write($"  The old file could not be removed: {old}", LogColor.Yellow);
            }

            log.Write($"  The file is called {Path.GetFileName(target)} now.");
            MoveShortcuts(old, target, ctx);
        }

        log.Write(
            recorded ? "  Done. If anything is wrong, right-click the app and choose Undo last update."
                : $"  Done. The old version is in {backup}",
            LogColor.Green);
        if (app.Hint.Length > 0)
        {
            log.Write($"  Then: {app.Hint}");
        }

        Prune(target, ctx.BackupsToKeep, log);
        return UpdateResult.Done;
    }

    /// <summary>A download that couldn't be put in place is still there to use by hand.</summary>
    private static void ShowDownload(string file, InstallContext ctx)
    {
        ctx.Log.Write($"  The download is saved at: {file}", LogColor.Yellow);
        ctx.Shell.ShowInExplorer(file);
    }

    /// <summary>Points the shortcuts to a renamed program at its new name and says which.</summary>
    internal static void MoveShortcuts(string from, string to, InstallContext ctx)
    {
        ShortcutChange done = ctx.Shortcuts?.Retarget(from, to) ?? ShortcutChange.None;
        if (done.Changed.Count > 0)
        {
            ctx.Log.Write($"  Shortcuts changed to the new name: {string.Join(", ", done.Changed)}");
        }

        if (done.Failed.Count > 0)
        {
            ctx.Log.Write($"  These shortcuts still open {Path.GetFileName(from)} and could not be changed: {string.Join(", ", done.Failed)}", LogColor.Yellow);
        }
    }

    /// <summary>
    /// Keeps the newest <paramref name="keep"/> backups of a program and deletes older ones. After a rename the
    /// older ones carry the old name; each record says which name came before.
    /// </summary>
    internal static void Prune(string exe, int keep, ILog log)
    {
        var all = new List<(string Path, (long, int) Order)>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var names = new Queue<string>([exe]);
        while (names.TryDequeue(out string? name))
        {
            if (!seen.Add(name))
            {
                continue;
            }

            foreach ((string path, (long, int) order) in ZipInstaller.Backups(name))
            {
                all.Add((path, order));
                if (UpdateRecord.Load(path)?.Previous is { Length: > 0 } previous)
                {
                    names.Enqueue(Path.Combine(Path.GetDirectoryName(exe)!, previous));
                }
            }
        }

        foreach ((string old, _) in all.OrderByDescending(b => b.Order).Skip(Math.Max(keep, 1)))
        {
            Archives.TryDeleteTree(old);
            if (!Directory.Exists(old))
            {
                log.Write($"  Removed an older backup: {old}", LogColor.DarkGray);
            }
        }
    }

    /// <summary>Why the download can't take the program's place, or null when it can.</summary>
    private static string? WhyNot(AppEntry app, string old, string file)
    {
        if (!IsExe(old) || !Path.IsPathFullyQualified(old) || !File.Exists(old))
        {
            return $"There is no .exe of {app.Name} to replace at {old}.";
        }

        string name = Path.GetFileName(file);
        if (!IsExe(file))
        {
            return $"{name} is not an .exe, so it can't replace {Path.GetFileName(old)}. To update another way, right-click the app and choose Edit.";
        }

        if (!IsProgram(file))
        {
            return $"{name} is not a Windows program.";
        }

        // some portable apps are packed with a setup builder too: then the old file looks like one as well
        return LooksLikeSetup(file) && !LooksLikeSetup(old)
            ? $"{name} looks like a setup, not the app itself. To run it when updating, right-click the app, choose Edit and pick installer."
            : null;
    }

    /// <summary>The path the new file gets: the old one, or with the new name when the app is set to that.</summary>
    private static string Target(AppEntry app, string old, string file, ILog log)
    {
        string name = Path.GetFileName(file);
        string oldName = Path.GetFileName(old);
        if (app.RenameFile != true || name.Equals(oldName, StringComparison.OrdinalIgnoreCase))
        {
            return old;
        }

        string dir = Path.GetDirectoryName(old)!;
        string target = Path.Combine(dir, name);
        if (Path.Exists(target))
        {
            log.Write($"  The file keeps the name {oldName}, because {dir} already has a {name}.", LogColor.Yellow);
            return old;
        }

        if (NamedAfter(old) is string own)
        {
            log.Write($"  The file keeps the name {oldName}, because {own} is named after it and may hold the app's settings.", LogColor.Yellow);
            return old;
        }

        return target;
    }

    /// <summary>A file or folder next to the program that carries its name, such as tool-1.2.ini, or null.</summary>
    private static string? NamedAfter(string exe)
    {
        string stem = Path.GetFileNameWithoutExtension(exe);
        return Directory.EnumerateFileSystemEntries(Path.GetDirectoryName(exe)!)
            .Select(p => Path.GetFileName(p)!)
            .Where(n => !n.Equals(Path.GetFileName(exe), StringComparison.OrdinalIgnoreCase) && !n.Contains(".backup-", StringComparison.OrdinalIgnoreCase))
            .Order(StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault(n => n.StartsWith(stem, StringComparison.OrdinalIgnoreCase) && (n.Length == stem.Length || n[stem.Length] is '.' or '_' or '-' or ' '));
    }

    private static bool SaveRecord(AppEntry app, string backup, UpdateVersions versions, RecordedFile program, RecordedFile? previous)
    {
        try
        {
            new UpdateRecord
            {
                Backup = Path.GetFileName(backup),
                Versions = versions,
                OldTag = app.HasInstalledTag ? app.InstalledTag : "",
                OldRelease = app.Json.GetField(InstalledRelease.Field),
                Program = program,
                Previous = previous?.Path ?? "",
                Files = previous is null ? [program] : [program, previous],
            }.Save(backup);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private static bool IsExe(string path) => Path.GetExtension(path).Equals(".exe", StringComparison.OrdinalIgnoreCase);

    private static bool LooksLikeSetup(string file) => SetupFiles.ByName(Path.GetFileName(file)) ?? SetupFiles.HasMarker(file);

    /// <summary>Every Windows program starts with "MZ"; an error page saved under the program's name doesn't.</summary>
    private static bool IsProgram(string file)
    {
        using FileStream s = File.OpenRead(file);
        return s.ReadByte() == 'M' && s.ReadByte() == 'Z';
    }
}
