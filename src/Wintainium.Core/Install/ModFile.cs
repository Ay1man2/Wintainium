using System.Security.Cryptography;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Install;

/// <summary>
/// Updates for a single file in a folder it shares with others, such as a mod in Minecraft's mods folder:
/// the new file goes in, the old one moves out to a folder next to it. Nothing else there is touched.
/// </summary>
public static class ModFile
{
    /// <summary>What launchers add to the name of a mod that is switched off.</summary>
    public const string OffSuffix = ".disabled";

    /// <summary>Only what the game itself loads from these folders: never a program or script.</summary>
    public static bool IsAllowed(string name)
    {
        string ext = Path.GetExtension(name);
        return ext.Equals(".jar", StringComparison.OrdinalIgnoreCase) || ext.Equals(".zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The file's name when it is switched on.</summary>
    public static string WithoutOff(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return file.EndsWith(OffSuffix, StringComparison.OrdinalIgnoreCase) ? file[..^OffSuffix.Length] : file;
    }

    /// <summary>The file as it is on disk: a mod switched off in the launcher has ".disabled" behind its name.</summary>
    public static string OnDisk(AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(app);
        string file = app.ExpandedExe;
        return file.Length > 0 && Is(app) && !File.Exists(file) && File.Exists(file + OffSuffix) ? file + OffSuffix : file;
    }

    public static bool Is(AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.Source.Equals("modrinth", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>Lowercase SHA-512, or null when the file can't be read.</summary>
    public static async Task<string?> HashAsync(string file, CancellationToken cancel = default)
    {
        try
        {
            await using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 81920, useAsync: true);
            return Convert.ToHexStringLower(await SHA512.HashDataAsync(s, cancel).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>
    /// Puts a checked download in the place of the app's file. Returns the new file's path without
    /// ".disabled", or null when nothing was changed. A mod that is switched off stays off.
    /// </summary>
    public static string? Replace(AppEntry app, string download, InstallContext ctx, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(ctx);
        ILog log = ctx.Log;
        string old = OnDisk(app);
        string dir = Path.GetDirectoryName(old) ?? "";
        string name = Path.GetFileName(download);
        if (!IsAllowed(name))
        {
            log.Write($"  {name} is not a .jar or .zip file, so it doesn't go into {dir}.", LogColor.Red);
            return null;
        }

        if (!File.Exists(old))
        {
            log.Write($"  {old} is gone, so there is nothing to replace. If it was moved or updated by another program, remove this entry and add it again.", LogColor.Red);
            return null;
        }

        string file = Path.Combine(dir, name);
        string target = old.EndsWith(OffSuffix, StringComparison.OrdinalIgnoreCase) ? file + OffSuffix : file;
        bool sameName = Path.GetFullPath(target).Equals(Path.GetFullPath(old), StringComparison.OrdinalIgnoreCase);
        if (!sameName && (File.Exists(file) || File.Exists(file + OffSuffix)))
        {
            log.Write($"  {file} is already there next to the old one. Nothing was changed. Remove one of the two, then try again.", LogColor.Red);
            return null;
        }

        ctx.Progress?.Working(canCancel: false);
        cancel.ThrowIfCancellationRequested();
        string part = target + ".new";
        string keptIn = KeepFolder(dir, app.Name);
        string kept = Free(Path.Combine(keptIn, Path.GetFileName(old)));
        bool moved = false;
        try
        {
            // the copy is complete before the old file moves, so a full disk changes nothing
            File.Copy(download, part, overwrite: true);
            Directory.CreateDirectory(keptIn);
            File.Move(old, kept);
            moved = true;
            File.Move(part, target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Downloader.TryDelete(part);
            log.Write($"  {ex.Message}", LogColor.Red);
            if (moved && !PutBack(kept, old))
            {
                log.Write($"  The old file could not be put back. It is here: {kept}", LogColor.Red);
                return null;
            }

            log.Write("  Nothing was changed. Close the game if it is running, then try again.", LogColor.Red);
            return null;
        }

        log.Write($"  Done. The old file was moved to {kept}", LogColor.Green);
        Prune(keptIn, ctx.BackupsToKeep);
        return file;
    }

    /// <summary>mods.backup\&lt;app&gt; next to mods: the game doesn't look there.</summary>
    internal static string KeepFolder(string dir, string app)
    {
        string safe = new([.. app.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c)]);
        safe = safe.Trim('.', ' ');
        return Path.Combine(dir.TrimEnd('\\', '/') + ".backup", safe.Length > 0 ? safe : "app");
    }

    private static string Free(string file)
    {
        string free = file;
        for (int n = 2; File.Exists(free); n++)
        {
            free = Path.Combine(Path.GetDirectoryName(file)!, $"{Path.GetFileNameWithoutExtension(file)}-{n}{Path.GetExtension(file)}");
        }

        return free;
    }

    private static bool PutBack(string kept, string old)
    {
        try
        {
            File.Move(kept, old);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    /// <summary>
    /// Keeps the newest files. Moving and copying keep a file's write time, which is when it was downloaded.
    /// </summary>
    private static void Prune(string dir, int keep)
    {
        foreach (string f in Directory.GetFiles(dir).OrderByDescending(File.GetLastWriteTimeUtc).Skip(Math.Max(keep, 1)))
        {
            Downloader.TryDelete(f);
        }
    }
}
