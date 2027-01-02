using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.SelfInstall;

namespace Wintainium.Core.Install;

/// <summary>
/// Takes an app's last zip update, or the last time its .exe was replaced (X-62), back (X-28). Only files that are still as the update left them are
/// changed: replaced ones come back from the backup, new ones go. Saves, settings and anything else
/// changed or added since stay. It works file by file, so links and junctions in the folder stay too.
/// The app's own program is put back last: an undo that is cut short can simply be run again.
/// </summary>
public sealed class UndoUpdate
{
    private readonly UpdateRecord record;

    private UndoUpdate(UpdateRecord record, string folder, string backup)
    {
        this.record = record;
        Folder = folder;
        Backup = backup;
    }

    /// <summary>The folder the update was unpacked into.</summary>
    public string Folder { get; }

    /// <summary>The backup made before the update.</summary>
    public string Backup { get; }

    public UpdateVersions Versions => record.Versions;

    /// <summary>"installedTag" before the update.</summary>
    public string OldTag => record.OldTag;

    /// <summary>"installedRelease" before the update, or null (X-71).</summary>
    public JsonNode? OldRelease => record.OldRelease;

    /// <summary>The program's full path before the update, when the update renamed it (X-63); null otherwise.</summary>
    public string? OldProgram => record.Previous.Length > 0 ? InFolder(record.Previous) : null;

    /// <summary>When the backup was made, local time.</summary>
    public DateTime BackupTime => DateTime.ParseExact(
        Path.GetFileName(Backup).AsSpan(Path.GetFileName(Backup).LastIndexOf(".backup-", StringComparison.Ordinal) + ".backup-".Length, 13), "yyyyMMdd-HHmm", CultureInfo.InvariantCulture);

    /// <summary>The app's last update that can be undone, or null with the reason why there is none to undo.</summary>
    public static UndoUpdate? Find(AppEntry app, out string whyNot)
    {
        ArgumentNullException.ThrowIfNull(app);
        whyNot = $"There is no update of {app.Name} to undo. Only updates that unpacked a zip or replaced the .exe can be undone.";
        string exe = app.ExpandedExe;
        if (exe.Length == 0 || !Path.IsPathFullyQualified(exe) || !Path.IsPathFullyQualified(ZipInstaller.AppFolder(app)))
        {
            return null;
        }

        // an archive that holds the whole app folder was unpacked one or more levels up (X-08)
        UndoUpdate? last = null;
        (long, int) newest = default;
        for (string? dir = EndTrimmed(Path.GetFullPath(ZipInstaller.AppFolder(app))); dir is not null; dir = Path.GetDirectoryName(dir))
        {
            Look(dir, dir);
        }

        // an app that is one .exe has its backups next to it (X-62)
        Look(Path.GetFullPath(exe), Path.GetDirectoryName(Path.GetFullPath(exe))!);

        void Look(string backedUp, string dir)
        {
            foreach ((string backup, (long, int) order) in BackupsOf(backedUp))
            {
                if (last is not null && order.CompareTo(newest) <= 0)
                {
                    break; // they come newest first
                }

                // a failed update keeps its backup but has no record; another app can share the folder
                if (UpdateRecord.Load(backup) is UpdateRecord r && SamePath(Path.Combine(dir, r.Program.Path), exe))
                {
                    (last, newest) = (new UndoUpdate(r, dir, backup), order);
                    break;
                }
            }
        }

        if (last is null)
        {
            return null;
        }

        bool otherTag = app.HasInstalledTag && !string.Equals(app.InstalledTag, last.Versions.To, StringComparison.OrdinalIgnoreCase);
        if (otherTag || (!last.record.Program.Existed && last.record.Previous.Length == 0) || !LooksUnchanged(exe, last.record.Program))
        {
            whyNot = WasChanged(app);
            return null;
        }

        whyNot = "";
        return last;
    }

    /// <summary>
    /// Does it. False when nothing changed; the log says why. <paramref name="renamed"/> saves the old path of a
    /// program that gets its old name back; when that fails, everything stays as the update left it.
    /// </summary>
    public bool Run(AppEntry app, InstallContext ctx, Action<string>? renamed = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(ctx);
        ILog log = ctx.Log;
        if (ZipInstaller.IsRunning(app, ctx.Shell))
        {
            log.Write($"  {app.Name} is running. Close it and try again.", LogColor.Red);
            return false;
        }

        void Sleep(TimeSpan wait) => ctx.Delay(wait, CancellationToken.None).GetAwaiter().GetResult();
        string program = InFolder(record.Program.Path);
        try
        {
            if (!IsUnchanged(program, record.Program, Sleep))
            {
                log.Write($"  {WasChanged(app)}", LogColor.Yellow);
                return false;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"  {program} can't be read, most likely because it is in use. Nothing was changed. Close any program using it and try again.", LogColor.Red);
            return false;
        }

        List<string> missing = [.. record.Files.Where(f => f.Existed && !File.Exists(InBackup(f.Path))).Select(f => f.Path)];
        if (missing.Count > 0)
        {
            log.Write($"  The backup {Backup} is not complete any more: {missing.Count} file(s) are missing, such as {missing[0]}. Nothing was changed.", LogColor.Red);
            return false;
        }

        ctx.Progress?.Working(canCancel: false);
        string aside = Path.Combine(ctx.TempDir, "wintainium-undo-" + Guid.NewGuid().ToString("N"));
        var changes = new ChangeStack();
        var kept = new List<string>();
        try
        {
            Directory.CreateDirectory(aside);
            PutBack(aside, changes, kept, Sleep);
            if (OldProgram is string oldProgram)
            {
                renamed?.Invoke(oldProgram);
            }
        }
#pragma warning disable CA1031 // whatever stopped it, the folder is put back
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"  {ex.Message}", LogColor.Red);
            IReadOnlyList<string> failed = changes.Undo(Sleep);
            if (failed.Count == 0)
            {
                Archives.TryDeleteTree(aside);
                log.Write($"  The undo stopped part-way, and {Folder} was put back as it was. Close any program using that folder and try again.", LogColor.Red);
            }
            else
            {
                log.Write($"  The undo stopped part-way, and {failed.Count} item(s) in {Folder} could not be put back, such as {Path.GetRelativePath(Folder, failed[0])}.", LogColor.Red);
                log.Write($"  Close any program using that folder and undo again, or update {app.Name} again. The backup is still at {Backup}, and the files taken out are in {aside}", LogColor.Red);
            }

            return false;
        }

        Archives.TryDeleteTree(aside);
        try
        {
            // the update before this one can be undone next
            File.Delete(Path.Combine(Backup, UpdateRecord.FileName));
            if (kept.Count == 0 && IsExeBackup)
            {
                Archives.TryDeleteTree(Backup); // it only held the program that was just put back
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the program no longer matches it, so it isn't offered again either
        }

        log.Write($"  Done. {app.Name} is back to {Versions.From}.", LogColor.Green);
        if (kept.Count > 0)
        {
            log.Write($"  {kept.Count} file(s) had changed after the update and stay as they are now. Older copies, where there were any, are in {Backup}", LogColor.Yellow);
            ZipInstaller.ListFiles(kept, ZipInstaller.LeftoversListed, log);
        }

        return true;
    }

    private bool IsExeBackup => Path.GetFileName(Backup).StartsWith(Path.GetFileName(record.Program.Path) + ".backup-", StringComparison.OrdinalIgnoreCase)
        && SamePath(Path.GetDirectoryName(Backup)!, Folder);

    private void PutBack(string aside, ChangeStack changes, List<string> kept, Action<TimeSpan> sleep)
    {
        var restore = new List<RecordedFile>();
        int n = 0;
        string Aside() => Path.Combine(aside, (n++).ToString(CultureInfo.InvariantCulture));
        foreach (RecordedFile f in record.Files)
        {
            string path = InFolder(f.Path);
            if (!Path.Exists(path))
            {
                if (f.Existed)
                {
                    restore.Add(f);
                }
            }
            else if (!IsUnchanged(path, f, sleep) || (!f.Existed && new FileInfo(path).LinkTarget is not null))
            {
                // an undo that was cut short may have put it back already
                if (!f.Existed || !WhenReadable(() => UpdateRecord.SameContent(path, InBackup(f.Path)), sleep))
                {
                    kept.Add(f.Path);
                }
            }
            else if (f.Existed)
            {
                restore.Add(f);
            }
            else
            {
                string copy = Aside();
                Writable(path);
                File.Move(path, copy);
                changes.Push(path, () => File.Move(copy, path));
            }
        }

        foreach (string dir in record.NewFolders.Reverse().Select(InFolder))
        {
            if (Directory.Exists(dir) && new DirectoryInfo(dir).LinkTarget is null && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
                changes.Push(dir, () => Directory.CreateDirectory(dir));
            }
        }

        foreach ((string rel, string keptAs) in record.MovedAside)
        {
            string path = InFolder(rel);
            string old = InFolder(keptAs);
            if (!Path.Exists(path) && Path.Exists(old))
            {
                Directory.Move(old, path); // also renames a file
                changes.Push(path, () => Directory.Move(path, old));
            }
            else if (Path.Exists(old))
            {
                kept.Add(keptAs);
            }
            else if (!Path.Exists(path))
            {
                // the renamed one is gone, but the backup has it too
                RestoreMoved(rel, path, changes);
            }
        }

        foreach (RecordedFile f in restore.OrderBy(f => f.Path.Equals(record.Program.Path, StringComparison.OrdinalIgnoreCase)))
        {
            string path = InFolder(f.Path);
            string saved = InBackup(f.Path);
            if (!File.Exists(path))
            {
                MakeFolder(Path.GetDirectoryName(path)!, changes);
                Put(saved, path, sleep);
                changes.Push(path, () => FolderUpdate.Delete(path));
                continue;
            }

            string copy = Aside();
            File.Copy(path, copy);
            if (new FileInfo(path).LinkTarget is null)
            {
                // in one step: when it fails, for a file in use, there is nothing to take back
                Put(saved, path, sleep);
                changes.Push(path, () => Put(copy, path, sleep));
            }
            else
            {
                // written in place, so it can stop half-way
                changes.Push(path, () =>
                {
                    if (!UpdateRecord.SameContent(copy, path))
                    {
                        Put(copy, path, sleep);
                    }
                });
                Put(saved, path, sleep);
            }
        }
    }

    private void RestoreMoved(string rel, string path, ChangeStack changes)
    {
        string saved = InBackup(rel);
        if (Directory.Exists(saved))
        {
            changes.Push(path, () => Directory.Delete(path, recursive: true));
            Archives.CopyTree(saved, path);
        }
        else if (File.Exists(saved))
        {
            MakeFolder(Path.GetDirectoryName(path)!, changes);
            changes.Push(path, () => FolderUpdate.Delete(path));
            File.Copy(saved, path);
        }
    }

    /// <summary>In one step, except through a link, where the file it points to is written.</summary>
    private static void Put(string from, string to, Action<TimeSpan> sleep)
    {
        Writable(to);
        if (new FileInfo(to).LinkTarget is null)
        {
            FolderUpdate.ReplaceProgram(from, to, sleep);
        }
        else
        {
            File.Copy(from, to, overwrite: true);
        }
    }

    private static void MakeFolder(string dir, ChangeStack changes)
    {
        if (!Directory.Exists(dir))
        {
            MakeFolder(Path.GetDirectoryName(dir)!, changes);
            Directory.CreateDirectory(dir);
            changes.Push(dir, () => Directory.Delete(dir));
        }
    }

    private static IReadOnlyList<(string Path, (long Stamp, int Counter) Order)> BackupsOf(string dir)
    {
        try
        {
            return ZipInstaller.Backups(dir);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // a folder further up that can't be read
        }
    }

    private static void Writable(string path)
    {
        var f = new FileInfo(path);
        if (f.Exists && f.IsReadOnly)
        {
            f.IsReadOnly = false;
        }
    }

    /// <summary>By content. Throws when the file can't be read: whether it holds something of the user's isn't known then.</summary>
    private static bool IsUnchanged(string path, RecordedFile file, Action<TimeSpan> sleep) =>
        WhenReadable(() => UpdateRecord.Unchanged(path, file, quick: false), sleep);

    /// <summary>Waits for a short lock, such as an antivirus scan.</summary>
    private static bool WhenReadable(Func<bool> check, Action<TimeSpan> sleep)
    {
        bool result = false;
        LockRetry.Run(() => result = check(), sleep);
        return result;
    }

    /// <summary>The quick check that decides whether undo is offered.</summary>
    private static bool LooksUnchanged(string path, RecordedFile file)
    {
        try
        {
            return UpdateRecord.Unchanged(path, file, quick: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // can't tell, so it isn't offered
        }
    }

    private static string WasChanged(AppEntry app) => $"{app.Name} was changed after its last update, so that update can't be undone.";

    private string InFolder(string rel) => Path.Combine(Folder, rel);

    private string InBackup(string rel) => Path.Combine(Backup, rel);

    private static string EndTrimmed(string dir) => dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool SamePath(string a, string b) => string.Equals(Path.GetFullPath(a), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
}
