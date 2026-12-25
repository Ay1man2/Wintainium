using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>Add app for Modrinth: one file that goes into a game folder, or is there already.</summary>
public sealed partial class AddApp
{
    /// <summary>What to say about a link that can't be followed, when there is more to say than usual; else null.</summary>
    public static string? WhyNotFollowed(string? text) =>
        CurseForgeLink().IsMatch((text ?? "").Trim())
            ? "CurseForge only lets approved programs with their own key look up its files, so Wintainium can't follow it. Many mods are on Modrinth or GitHub too: try that link."
            : null;

    /// <summary>The Modrinth project with every version, so the window can switch between them without asking again.</summary>
    private async Task<AddRelease> LookUpModAsync(AddSource source, bool prerelease, CancellationToken cancel)
    {
        ModrinthProject p = await modrinth!(source.Api, cancel).ConfigureAwait(false);
        if (p.Type == "modpack")
        {
            return new AddRelease(prerelease, null, $"{p.Title} is a modpack, a whole Minecraft setup. Add it in your launcher, which also updates it.");
        }

        return p.Versions.Count == 0
            ? new AddRelease(prerelease, null, $"{p.Title} has no versions on Modrinth.")
            : new AddRelease(prerelease, null, "", new ModPlan(p, instances?.Invoke() ?? [], source.Version));
    }

    private async Task<bool> AddModAsync(AppEntry def, AddPlan plan, CancellationToken cancel)
    {
        ILog log = ctx.Log;
        ModPlan mod = plan.Mod!;
        ModrinthProject project = mod.Project;
        def.Api = project.Api;
        def.Url = project.Page;
        def.Update = ["file", "page"];
        string game = mod.GameVersion;
        string loader = mod.Loader;
        if (plan.AlreadyInstalled)
        {
            string have = AppEntry.Expand(plan.InstalledAt);
            ModrinthVersion? known = await VersionOfAsync(project, have, cancel).ConfigureAwait(false);
            if (known is not null && !(known.GameVersions.Contains(game) && (loader.Length == 0 || known.Loaders.Contains(loader))))
            {
                // the file itself says what it is for
                game = project.GameVersions.FirstOrDefault(known.GameVersions.Contains) ?? game;
                loader = mod.NeedsLoader && !known.Loaders.Contains(loader) ? (known.Loaders.Count > 0 ? known.Loaders[0] : "") : loader;
            }

            if (mod.NeedsLoader && loader.Length == 0)
            {
                log.Write("  Modrinth doesn't know that file. Choose the Minecraft version and mod loader it is for.", LogColor.Yellow);
                return false;
            }

            def.Exe = WithoutOff(plan.InstalledAt);
            def.InstalledTag = known?.Release.Tag ?? "unknown";
            log.Write(known is null
                ? "  Modrinth doesn't know that file, so the next check offers the latest version."
                : $"  That file is {known.Release.Tag}, for {Modrinth.MadeFor(game, loader)}.");
        }
        else if (!await InstallModAsync(def, plan, cancel).ConfigureAwait(false))
        {
            return false;
        }

        def.GameVersion = game;
        if (loader.Length > 0)
        {
            def.Loader = loader;
        }

        // saved lookups are kept by name, and the same mod can be in several instances
        string name = def.Name;
        for (int n = 1; list.Contains(def.Name); n++)
        {
            def.Name = $"{name} ({Modrinth.MadeFor(game, loader).Replace("Minecraft ", "", StringComparison.Ordinal)}{(n > 1 ? $", {n}" : "")})";
        }

        return true;
    }

    private async Task<bool> InstallModAsync(AppEntry def, AddPlan plan, CancellationToken cancel)
    {
        ILog log = ctx.Log;
        ReleaseInfo latest = plan.Release.Latest!;
        ReleaseAsset file = plan.File!;
        if (!ModFile.IsAllowed(file.Name))
        {
            log.Write($"  {file.Name} is not a .jar or .zip file, so it isn't put into a game folder.", LogColor.Red);
            return false;
        }

        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppEntry.Expand(plan.Folder)));
        log.Write($"  Latest version for {Modrinth.MadeFor(plan.Mod!.GameVersion, plan.Mod.Loader)}: {latest.Tag}", LogColor.Cyan);

        // two versions of one mod stop the game from starting
        foreach (string there in Directory.Exists(dir) ? Directory.GetFiles(dir).Where(f => ModFile.IsAllowed(WithoutOff(f))) : [])
        {
            if (await VersionOfAsync(plan.Mod.Project, there, cancel).ConfigureAwait(false) is ModrinthVersion had)
            {
                def.Exe = WithoutOff(there);
                def.InstalledTag = had.Release.Tag;
                log.Write($"  {Path.GetFileName(there)} is already in that folder, so it is tracked as it is.", LogColor.Yellow);
                if (had.Release.Tag != latest.Tag)
                {
                    log.Write($"  Press UPDATE in the list to get {latest.Tag}.", LogColor.Yellow);
                }

                return true;
            }
        }

        var row = new AppRow
        {
            Entry = new AppEntry { Name = def.Name },
            Status = "",
            Installed = "",
            Latest = latest.Tag,
            LatestTag = latest.Tag,
            Released = "",
            Methods = ["file"],
            Page = latest.Page,
            Exe = "",
            Assets = [file],
        };
        if (await updater.GetAssetFileAsync(row, cancel).ConfigureAwait(false) is not string download)
        {
            return false;
        }

        string target = Path.Combine(dir, Path.GetFileName(download));
        if (File.Exists(target) || File.Exists(target + ModFile.OffSuffix))
        {
            log.Write($"  {target} is already there, but it isn't a file Modrinth knows. Nothing was changed.", LogColor.Red);
            return false;
        }

        string? topCreated = null;
        for (string? d = dir; d is not null && !Directory.Exists(d); d = Path.GetDirectoryName(d))
        {
            topCreated = d;
        }

        var before = new HashSet<string>(topCreated is null ? Directory.GetDirectories(dir, "*", SearchOption.AllDirectories) : [], StringComparer.OrdinalIgnoreCase);
        installed = new Installed(dir, topCreated, [target], download, before);
        cancel.ThrowIfCancellationRequested();
        Directory.CreateDirectory(dir);
        File.Copy(download, target);
        def.Exe = target;
        def.InstalledTag = latest.Tag;
        log.Write($"  Installed into {dir}", LogColor.Green);
        if (plan.Mod.Needs(plan.Prerelease) is { Length: > 0 } needs)
        {
            log.Write($"  It only works together with: {needs}. Add it the same way if you don't have it yet.", LogColor.Yellow);
        }

        return true;
    }

    private static async Task<ModrinthVersion?> VersionOfAsync(ModrinthProject project, string file, CancellationToken cancel) =>
        await ModFile.HashAsync(file, cancel).ConfigureAwait(false) is string hash ? project.Versions.FirstOrDefault(v => v.Hashes.Contains(hash)) : null;

    private static string WithoutOff(string file) =>
        file.EndsWith(ModFile.OffSuffix, StringComparison.OrdinalIgnoreCase) ? file[..^ModFile.OffSuffix.Length] : file;

    [GeneratedRegex(@"^https?://(?:[\w-]+\.)*curseforge\.com(?:[/?#]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex CurseForgeLink();
}
