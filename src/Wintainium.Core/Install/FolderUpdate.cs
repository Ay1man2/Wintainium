using Wintainium.Core.SelfInstall;

namespace Wintainium.Core.Install;

/// <summary>
/// Copies an unpacked release over an app folder and can take every change back (X-33). A folder where
/// the release has a file, or a file where it has a folder, is renamed to "&lt;name&gt;.old", never deleted.
/// The app's own program is replaced last and in one step, so whatever interrupts the copy, it still
/// says the old version and the app goes on showing as an update.
/// </summary>
internal sealed class FolderUpdate
{
    private readonly string from;
    private readonly string to;
    private readonly string? backup;
    private readonly string program;
    private readonly IReadOnlyList<string> clashes;
    private readonly Stack<(string Path, Action Undo)> changes = new();
    private readonly List<(string Path, string KeptAs)> movedAside = [];
    private string? copying;

    /// <param name="backup">The copy of <paramref name="to"/> that replaced files are restored from; null when the folder is new.</param>
    /// <param name="program">Full path of the file the app is tracked by.</param>
    public FolderUpdate(string from, string to, string? backup, string program, IReadOnlyList<string> clashes)
    {
        this.from = from;
        this.to = to;
        this.backup = backup;
        this.program = program;
        this.clashes = clashes;
    }

    /// <summary>What was in the way of the new release, and the new name it was kept under.</summary>
    public IReadOnlyList<(string Path, string KeptAs)> MovedAside => movedAside;

    /// <summary>
    /// Relative paths that are a file on one side and a folder on the other, so a copy of
    /// <paramref name="from"/> over <paramref name="to"/> would stop there.
    /// </summary>
    public static IReadOnlyList<string> FindClashes(string from, string to) =>
        [.. Directory.GetFiles(from, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(from, f)).Where(r => Directory.Exists(Path.Combine(to, r)))
            .Concat(Directory.GetDirectories(from, "*", SearchOption.AllDirectories).Select(d => Path.GetRelativePath(from, d)).Where(r => File.Exists(Path.Combine(to, r))))
            .Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Makes the changes; when it throws, call <see cref="Undo"/>.</summary>
    public void Run(Action<string> copied, Action<TimeSpan>? sleep = null)
    {
        // first, because a folder with an open file in it can't be renamed
        foreach (string rel in clashes)
        {
            string path = Path.Combine(to, rel);
            string aside = Path.Combine(to, FreeName(rel));
            Directory.Move(path, aside); // also renames a file
            changes.Push((path, () => Directory.Move(aside, path)));
            movedAside.Add((path, aside));
        }

        MakeFolder(to);
        foreach (string d in Directory.GetDirectories(from, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase))
        {
            MakeFolder(Path.Combine(to, Path.GetRelativePath(from, d)));
        }

        string own = Path.GetFullPath(program);
        foreach ((string file, string dest, bool isProgram) in Directory.GetFiles(from, "*", SearchOption.AllDirectories)
            .Select(f => (File: f, Dest: Path.Combine(to, Path.GetRelativePath(from, f))))
            .Select(f => (f.File, f.Dest, IsProgram: string.Equals(Path.GetFullPath(f.Dest), own, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(f => f.IsProgram).ThenBy(f => f.File, StringComparer.OrdinalIgnoreCase))
        {
            bool existed = File.Exists(dest);
            if (isProgram)
            {
                ReplaceProgram(file, dest, sleep);
                changes.Push((dest, () => PutBack(dest, existed)));
            }
            else
            {
                copying = dest;
                changes.Push((dest, () => PutBack(dest, existed)));
                File.Copy(file, dest, overwrite: true);
                copying = null;
            }

            copied(dest);
        }

        foreach ((string Path, string KeptAs) m in movedAside.ToList())
        {
            // an empty folder holds nothing worth keeping
            if (Directory.Exists(m.KeptAs) && !Directory.EnumerateFiles(m.KeptAs, "*", SearchOption.AllDirectories).Any())
            {
                Archives.TryDeleteTree(m.KeptAs);
                movedAside.Remove(m);
            }
        }
    }

    /// <summary>Takes every change back, newest first. Returns what could not be put back.</summary>
    public IReadOnlyList<string> Undo(Action<TimeSpan>? sleep = null)
    {
        var failed = new List<string>();
        while (changes.TryPop(out (string Path, Action Undo) change))
        {
            try
            {
                if (failed.Count == 0)
                {
                    // antivirus may still be scanning a file that was just written
                    LockRetry.Run(change.Undo, sleep);
                }
                else
                {
                    change.Undo(); // waited long enough already
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                failed.Add(change.Path);
            }
        }

        return failed;
    }

    /// <summary>Written next to the old program and then renamed over it, so it is never half written.</summary>
    private static void ReplaceProgram(string file, string dest, Action<TimeSpan>? sleep)
    {
        string fresh = $"{dest}.{Guid.NewGuid():N}.new";
        try
        {
            File.Copy(file, fresh);
            LockRetry.Run(() => File.Move(fresh, dest, overwrite: true), sleep);
        }
        catch
        {
            TryDelete(fresh);
            throw;
        }
    }

    private static void TryDelete(string file)
    {
        try
        {
            Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the copy's own error is the one to report
        }
    }

    private void MakeFolder(string dir)
    {
        if (Directory.Exists(dir))
        {
            return;
        }

        Directory.CreateDirectory(dir);
        changes.Push((dir, () =>
        {
            if (Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any())
            {
                Directory.Delete(dir);
            }
        }));
    }

    private void PutBack(string dest, bool existed)
    {
        if (!existed)
        {
            Delete(dest);
            return;
        }

        var saved = new FileInfo(Path.Combine(backup!, Path.GetRelativePath(to, dest)));
        var now = new FileInfo(dest);
        if (dest == copying && now.Exists && saved.Exists && now.Length == saved.Length && now.LastWriteTimeUtc == saved.LastWriteTimeUtc)
        {
            // the file the copy stopped at, usually because it is in use, was never written to
            return;
        }

        if (now.Exists)
        {
            now.IsReadOnly = false;
        }

        saved.CopyTo(dest, overwrite: true);
    }

    private static void Delete(string file)
    {
        var f = new FileInfo(file);
        if (f.Exists)
        {
            f.IsReadOnly = false;
            f.Delete();
        }
    }

    /// <summary>"&lt;name&gt;.old", with -2, -3 ... when the app folder or the new release already has that.</summary>
    private string FreeName(string rel)
    {
        string name = rel + ".old";
        string candidate = name;
        for (int n = 2; Path.Exists(Path.Combine(to, candidate)) || Path.Exists(Path.Combine(from, candidate)); n++)
        {
            candidate = $"{name}-{n}";
        }

        return candidate;
    }
}
