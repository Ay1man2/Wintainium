using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>
/// Launchers such as Prism update mods too, and the new file has another name. When a Modrinth entry's
/// file is gone, this looks for another version of the same mod in its folder. Only the SHA-512 decides,
/// compared here with the ones Modrinth lists for that mod; file names don't count, and nothing about the
/// other files is sent anywhere.
/// </summary>
public sealed class ModFollower(Func<string, CancellationToken, Task<ModrinthProject>> project, AppList list, ReleaseCache cache, ILog log)
{
    /// <summary>True when the entry follows a new file now, which is saved. Otherwise the log says that the file is gone.</summary>
    public async Task<bool> FollowAsync(AppEntry app, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        string old = app.ExpandedExe;
        string dir = Path.GetDirectoryName(old) ?? "";
        List<string> files = Candidates(app, dir);
        if (files.Count == 0)
        {
            SayGone(app, old, dir);
            return false;
        }

        ModrinthProject p;
        try
        {
            p = await project(app.Api, cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            log.Write($"{app.Name}: its file {Path.GetFileName(old)} is gone from {dir}. Modrinth couldn't be asked whether another file there is a newer version of it: {ex.Message}", LogColor.Yellow);
            return false;
        }

        var found = new List<(string File, ModrinthVersion Version)>();
        foreach (string f in files)
        {
            if (await p.VersionOfAsync(f, cancel).ConfigureAwait(false) is ModrinthVersion v)
            {
                found.Add((f, v));
            }
        }

        if (found.Count == 0)
        {
            SayGone(app, old, dir);
            return false;
        }

        (string file, ModrinthVersion now) = found.MaxBy(f => f.Version.Release.Date ?? DateTime.MinValue);
        (string game, string loader) = p.FitTo(now, app.GameVersion, app.Loader, PrismInstances.Of(dir));
        if (game != app.GameVersion || loader != app.Loader)
        {
            // the saved answer is about files for another Minecraft version or loader
            cache.Remove(app.Name);
            app.GameVersion = game;
            app.Loader = loader;
        }

        app.Exe = Path.Combine(Path.GetDirectoryName(app.Exe) ?? "", Path.GetFileName(ModFile.WithoutOff(file)));
        app.InstalledTag = now.Release.Tag;
        try
        {
            list.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"{app.Name}: its new file could not be saved to the list: {ex.Message}", LogColor.Yellow);
        }

        log.Write($"{app.Name}: its file was replaced outside Wintainium. It is {Path.GetFileName(app.Exe)} now ({now.Release.Tag}, for {Modrinth.MadeFor(game, loader)}).", LogColor.Cyan);
        if (found.Count > 1)
        {
            log.Write($"{app.Name}: there are {found.Count} versions of it in {dir}. The game may not start until only one is left.", LogColor.Yellow);
        }

        return true;
    }

    /// <summary>The files in the folder that could be it: not the ones other entries follow.</summary>
    private List<string> Candidates(AppEntry app, string dir)
    {
        try
        {
            var taken = new HashSet<string>(list.Entries.Where(e => !ReferenceEquals(e, app)).Select(e => e.ExpandedExe), StringComparer.OrdinalIgnoreCase);
            return Directory.Exists(dir)
                ? [.. Directory.GetFiles(dir).Where(f => ModFile.IsAllowed(ModFile.WithoutOff(f)) && !taken.Contains(ModFile.WithoutOff(f)))]
                : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private void SayGone(AppEntry app, string old, string dir) =>
        log.Write($"{app.Name}: its file {Path.GetFileName(old)} is gone, and no other version of it is in {dir}. If you removed the mod, remove it from this list too. If you moved it, choose Edit and pick its new folder.", LogColor.Yellow);
}
