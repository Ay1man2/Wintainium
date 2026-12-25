using System.Globalization;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Install;

/// <summary>Zip updates with a backup first (Install-Zip, Get-AppFolder).</summary>
public static partial class ZipInstaller
{
    /// <summary>
    /// The folder an app lives in. Mods and data packs set "installDir", because the file they are
    /// tracked by can sit a few folders deep (e.g. &lt;mod&gt;\patches\&lt;file&gt;.ips).
    /// </summary>
    public static string AppFolder(AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.InstallDir.Length > 0 ? app.ExpandedInstallDir : Path.GetDirectoryName(app.ExpandedExe) ?? "";
    }

    /// <summary>
    /// Done when the new files were unpacked. <paramref name="yes"/> skips "Continue?"; the backup is
    /// always made. With <paramref name="offerFolder"/> false, leftover files are only listed in the log. Cancelling works until the backup starts and throws; the app folder is untouched then.
    /// </summary>
    public static async Task<UpdateResult> InstallAsync(AppEntry app, string file, InstallContext ctx, bool yes = false, bool offerFolder = true, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(ctx);
        ILog log = ctx.Log;
        string dir = AppFolder(app);
        string exe = app.ExpandedExe;
        if (!Archives.CanUnpack(file, ctx.SevenZip))
        {
            log.Write($"  I cannot unpack this file type here. It is saved at: {file}", LogColor.Yellow);
            ctx.Shell.ShowInExplorer(file);
            return UpdateResult.NotDone;
        }

        if (IsRunning(app, ctx.Shell))
        {
            log.Write($"  {app.Name} is running. Close it and try again.", LogColor.Red);
            return UpdateResult.Running;
        }

        log.Write($"  This will back up {dir}");
        log.Write($"                 to {BackupName(dir, ctx.Now())}");
        log.Write("  and then unpack the new files over the original folder.");
        if (!yes && !ctx.Prompts.Confirm("Continue?"))
        {
            log.Write("  Cancelled.");
            return UpdateResult.NotDone;
        }

        // The archive decides which folder is written (X-08 can move one level up), so the backup
        // is made of that folder, after unpacking to a temporary folder and before copying.
        string target = dir;
        string? backup = null;
        bool hadFolder = false;
        bool startedMeanwhile = false;

        // the app can be started while its update downloads, unpacks or is backed up; its files are locked then
        bool StartedMeanwhile()
        {
            startedMeanwhile = IsRunning(app, ctx.Shell);
            if (startedMeanwhile)
            {
                log.Write($"  {app.Name} was started meanwhile. Nothing was changed. Close it and try again.", LogColor.Red);
            }

            return startedMeanwhile;
        }

        bool Install(string unpackedTo, string into, Action<string> copied)
        {
            // Cancel is switched off before it is checked, so no click can land in between; from here on
            // the backup and the copy always run to the end.
            ctx.Progress?.Working(canCancel: false);
            cancel.ThrowIfCancellationRequested();
            if (StartedMeanwhile())
            {
                return false;
            }

            target = into;
            IReadOnlyList<string> clashes = FolderUpdate.FindClashes(unpackedTo, into);
            if (clashes.Select(c => Path.Combine(into, c)).FirstOrDefault(c => HoldsProgram(c, exe)) is string own)
            {
                log.Write($"  The new release has a {(File.Exists(own) ? "folder" : "file")} where {own} is now, which {app.Name} is tracked by.", LogColor.Red);
                log.Write($"  Nothing was changed. The download is saved at: {file}", LogColor.Red);
                return false;
            }

            hadFolder = Directory.Exists(into);
            return (!hadFolder || BackUp(into)) && Copy(new FolderUpdate(unpackedTo, into, backup, exe, clashes), copied);
        }

        bool BackUp(string into)
        {
            string name = BackupName(into, ctx.Now());
            if (!string.Equals(into, dir, StringComparison.OrdinalIgnoreCase))
            {
                log.Write($"  The archive holds the whole app folder, so the backup is of {into}");
                log.Write($"                 to {name}");
            }

            try
            {
                Archives.CopyTree(into, name);
                if (StartedMeanwhile())
                {
                    Archives.TryDeleteTree(name);
                    return false;
                }

                backup = name;
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Archives.TryDeleteTree(name);
                log.Write($"  Could not back up {into}: {ex.Message}", LogColor.Red);
                log.Write("  Nothing was changed. Close any program using that folder and try again.", LogColor.Red);
                return false;
            }
        }

        bool Copy(FolderUpdate update, Action<string> copied)
        {
            void Sleep(TimeSpan wait) => ctx.Delay(wait, CancellationToken.None).GetAwaiter().GetResult();
            try
            {
                update.Run(copied, Sleep);
            }
#pragma warning disable CA1031 // whatever stopped the copy, the folder is put back
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log.Write($"  {ex.Message}", LogColor.Red);
                ReportUndo(target, backup, update.Undo(Sleep), log);
                return false;
            }

            foreach ((string path, string keptAs) in update.MovedAside)
            {
                bool folder = Directory.Exists(keptAs);
                log.Write($"  {path} was a {(folder ? "folder" : "file")} and is a {(folder ? "file" : "folder")} in the new release. The old one was kept as {Path.GetFileName(keptAs)}.", LogColor.Yellow);
            }

            return true;
        }

        ctx.Progress?.Working(canCancel: true);
        UnpackResult? unpacked;
        try
        {
            string exeName = app.InstallDir.Length > 0 ? "" : Path.GetFileName(exe);
            unpacked = await Archives.ExpandAsync(file, dir, ctx, exeName, Install, cancel: cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is UnsafeArchiveException or InvalidDataException or IOException or UnauthorizedAccessException)
        {
            log.Write($"  {ex.Message}", LogColor.Red);
            return UpdateResult.NotDone;
        }

        if (unpacked is null)
        {
            return startedMeanwhile ? UpdateResult.Running : UpdateResult.NotDone;
        }

        log.Write($"  Done. If anything is wrong, delete {target} and rename the backup back.", LogColor.Green);
        if (app.Hint.Length > 0)
        {
            log.Write($"  Then: {app.Hint}");
        }

        PruneBackups(target, ctx.BackupsToKeep, log);
        if (hadFolder)
        {
            ReportLeftovers(app, target, Leftovers(target, unpacked.Files), ctx, offerFolder);
        }

        return UpdateResult.Done;
    }

    /// <summary>True when <paramref name="path"/> is the file the app is tracked by, or a folder it is in.</summary>
    private static bool HoldsProgram(string path, string exe) =>
        File.Exists(exe) && (Path.GetFullPath(exe) + Path.DirectorySeparatorChar)
            .StartsWith(Path.GetFullPath(path) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);

    private static void ReportUndo(string dir, string? backup, IReadOnlyList<string> notPutBack, ILog log)
    {
        if (notPutBack.Count == 0)
        {
            log.Write(
                backup is null ? "  The update stopped part-way. The files it had unpacked were removed again."
                    : $"  The update stopped part-way. {dir} was put back as it was. The backup was kept too: {backup}",
                LogColor.Red);
            log.Write("  Close any program using that folder and update again.", LogColor.Red);
            return;
        }

        log.Write($"  The update stopped part-way, and {notPutBack.Count} item(s) in {dir} could not be put back:", LogColor.Red);
        foreach (string f in notPutBack.Take(LeftoversListed))
        {
            log.Write("    " + Path.GetRelativePath(dir, f), LogColor.Red);
        }

        if (notPutBack.Count > LeftoversListed)
        {
            log.Write($"    ...and {notPutBack.Count - LeftoversListed} more", LogColor.Red);
        }

        log.Write(
            backup is null ? "  Close any program using that folder and update again."
                : $"  To go back, rename {dir} to something else and rename {backup} back. Or close any program using that folder and update again.",
            LogColor.Red);
    }

    /// <summary>True when the app is a program that is running now, so its files are in use.</summary>
    public static bool IsRunning(AppEntry app, IShell shell)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(shell);
        string exe = app.ExpandedExe;
        return Path.GetExtension(exe).Equals(".exe", StringComparison.OrdinalIgnoreCase) && shell.IsRunning(Path.GetFileNameWithoutExtension(exe));
    }

    /// <summary>Most leftover files listed by name; the rest are counted.</summary>
    public const int LeftoversListed = 15;

    /// <summary>
    /// Files in the app folder that the new release did not write: files an older release had,
    /// and the user's own saves or settings. They are never deleted (X-12), only reported.
    /// Paths are relative to <paramref name="dir"/>, sorted.
    /// </summary>
    public static IReadOnlyList<string> Leftovers(string dir, IEnumerable<string> written)
    {
        ArgumentNullException.ThrowIfNull(written);
        if (!Directory.Exists(dir))
        {
            return [];
        }

        var wrote = new HashSet<string>(written.Select(Path.GetFullPath), StringComparer.OrdinalIgnoreCase);
        return Directory.GetFiles(dir, "*", SearchOption.AllDirectories)
            .Where(f => !wrote.Contains(Path.GetFullPath(f)))
            .Select(f => Path.GetRelativePath(dir, f))
            .Order(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static void ReportLeftovers(AppEntry app, string dir, IReadOnlyList<string> left, InstallContext ctx, bool offerFolder)
    {
        if (left.Count == 0)
        {
            return;
        }

        ctx.Log.Write($"  {left.Count} file(s) in {dir} are not in the new release. They were kept.", LogColor.Yellow);
        if (!offerFolder)
        {
            foreach (string f in left.Take(LeftoversListed))
            {
                ctx.Log.Write("    " + f, LogColor.DarkGray);
            }

            if (left.Count > LeftoversListed)
            {
                ctx.Log.Write($"    ...and {left.Count - LeftoversListed} more", LogColor.DarkGray);
            }

            return;
        }

        var text = new System.Text.StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture, $"{left.Count} file(s) in {dir} are not part of the new {app.Name} release.");
        text.AppendLine("They may be your own saves or settings, or files an older release had that it no longer needs.");
        text.AppendLine("Nothing was deleted. If you know they are not needed, you can delete them yourself.");
        text.AppendLine();
        foreach (string f in left.Take(LeftoversListed))
        {
            text.AppendLine("  " + f);
        }

        if (left.Count > LeftoversListed)
        {
            text.AppendLine(CultureInfo.InvariantCulture, $"  ...and {left.Count - LeftoversListed} more");
        }

        text.AppendLine();
        text.Append("Open the folder now?");
        if (ctx.Prompts.Confirm(text.ToString()))
        {
            ctx.Shell.OpenFolder(dir);
        }
    }

    /// <summary>&lt;folder&gt;.backup-yyyyMMdd-HHmm, with -2, -3 ... when one already exists that minute.</summary>
    public static string BackupName(string dir, DateTime now)
    {
        string name = $"{dir.TrimEnd('\\', '/')}.backup-{now.ToString("yyyyMMdd-HHmm", CultureInfo.InvariantCulture)}";
        string candidate = name;
        for (int n = 2; Directory.Exists(candidate) || File.Exists(candidate); n++)
        {
            candidate = $"{name}-{n}";
        }

        return candidate;
    }

    /// <summary>Keeps the newest <paramref name="keep"/> update backups of a folder and deletes older ones (X-12).</summary>
    public static IReadOnlyList<string> PruneBackups(string dir, int keep, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        string trimmed = dir.TrimEnd('\\', '/');
        string? parent = Path.GetDirectoryName(trimmed);
        if (parent is null || !Directory.Exists(parent))
        {
            return [];
        }

        string leaf = Path.GetFileName(trimmed);
        var backups = Directory.GetDirectories(parent, leaf + ".backup-*")
            .Where(d => BackupSuffix().IsMatch(Path.GetFileName(d)[(leaf.Length + ".backup-".Length)..]))
            .OrderByDescending(d => BackupOrder(Path.GetFileName(d)[(leaf.Length + ".backup-".Length)..]))
            .ToList();
        var removed = new List<string>();
        foreach (string old in backups.Skip(Math.Max(keep, 1)))
        {
            Archives.TryDeleteTree(old);
            if (!Directory.Exists(old))
            {
                removed.Add(old);
                log.Write($"  Removed an older backup: {old}", LogColor.DarkGray);
            }
        }

        return removed;
    }

    /// <summary>yyyyMMdd-HHmm[-n] as a number that sorts by time, then by counter (so -10 comes after -9).</summary>
    private static (long Stamp, int Counter) BackupOrder(string suffix)
    {
        long stamp = long.Parse(suffix[..8] + suffix[9..13], CultureInfo.InvariantCulture);
        int counter = suffix.Length <= 13 ? 1
            : int.TryParse(suffix[14..], NumberStyles.None, CultureInfo.InvariantCulture, out int n) ? n : int.MaxValue;
        return (stamp, counter);
    }

    [GeneratedRegex(@"^\d{8}-\d{4}(-\d+)?$")]
    private static partial Regex BackupSuffix();
}
