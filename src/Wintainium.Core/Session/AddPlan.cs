using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>What a release lookup for Add app found.</summary>
/// <param name="Prerelease">Pre-releases were included.</param>
/// <param name="Latest">The release, or null when there is none to show.</param>
/// <param name="Problem">Why there is no release; "" when there is one or none was looked for (itch.io).</param>
/// <param name="Mod">For Modrinth: the project and what its file must be made for, which decides <paramref name="Latest"/>.</param>
public sealed record AddRelease(bool Prerelease, ReleaseInfo? Latest, string Problem, ModPlan? Mod = null)
{
    /// <summary>The Windows files, the best match for this PC first (A-06, X-19).</summary>
    public IReadOnlyList<ReleaseAsset> Files { get; } = Mod is not null ? Latest?.Assets ?? [] : AssetRanking.Order(
        [.. (Latest?.Assets ?? []).Where(a => a.Url.Length > 0 && AssetPicker.Matches(a.Name, AddApp.WindowsFiles))],
        RuntimeInformation.OSArchitecture);

    /// <summary>The file that is clearly the Windows download for this PC (the first of <see cref="Files"/>), or null (X-30).</summary>
    public ReleaseAsset? Suggested => AssetRanking.Suggested(Files, RuntimeInformation.OSArchitecture);

    /// <summary>The file to use when nobody picks one: the only one or the suggested one, else null.</summary>
    public ReleaseAsset? DefaultFile => Files.Count == 1 ? Files[0] : Suggested;
}

/// <summary>
/// Every answer Add app needs, filled in with its default. The window shows them and changes the ones
/// the person edits; <see cref="AddApp.CarryOutAsync"/> does the rest.
/// </summary>
public sealed class AddPlan
{
    private readonly string installRoot;
    private ReleaseAsset? file;

    public AddPlan(AddSource source, string installRoot, AddRelease release)
    {
        Source = source ?? throw new ArgumentNullException(nameof(source));
        this.installRoot = installRoot ?? throw new ArgumentNullException(nameof(installRoot));
        Release = release ?? throw new ArgumentNullException(nameof(release));
        AlreadyInstalled = InstalledOnly;
        ModChanged(release.Prerelease);
    }

    /// <summary>Set for a Modrinth file. Call <see cref="ModChanged"/> after changing it.</summary>
    public ModPlan? Mod => Release.Mod;

    /// <summary>Picks the version again for what the Modrinth file must be made for. Nothing is looked up.</summary>
    public void ModChanged(bool prerelease)
    {
        if (Mod is not ModPlan mod)
        {
            return;
        }

        ReleaseInfo? latest = mod.NeedsLoader && mod.Loader.Length == 0 && mod.Loaders.Count > 0 ? null : mod.Latest(prerelease)?.Release;
        string problem = latest is not null ? ""
            : mod.Loaders.Count > 0 && mod.Fitting.Count > 0 ? "Choose which Prism instance it is for."
            : mod.Loaders.Count > 0 ? "Choose the mod loader your game uses."
            : $"{mod.Project.Title} has no version for {Modrinth.MadeFor(mod.GameVersion, mod.Loader)}.";
        Release = new AddRelease(prerelease, latest, problem, mod);
    }

    public AddSource Source { get; }

    public AddRelease Release { get; private set; }

    public bool Prerelease => Release.Prerelease;

    /// <summary>The name as typed; empty means the project's own name.</summary>
    public string Name { get; set; } = "";

    public string AppName => Name.Trim() is { Length: > 0 } n ? n : Source.ShortName;

    /// <summary>itch.io downloads go through its website, so only an installed copy can be tracked (A-03).</summary>
    public bool InstalledOnly => Source.Source == "itch";

    /// <summary>Track a copy that is on this PC instead of installing one.</summary>
    public bool AlreadyInstalled { get; set; }

    /// <summary>The installed program, or a mod's folder.</summary>
    public string InstalledPath { get; set; } = "";

    /// <summary>For a mod's folder: it holds the latest release.</summary>
    public bool FolderIsLatest { get; set; } = true;

    /// <summary>The install folder as typed; empty means the default one, which follows the name.</summary>
    public string InstallDir { get; set; } = "";

    public string DefaultFolder => Mod is not null ? Mod.Folder : Path.Combine(installRoot, FolderName(AppName));

    public string Folder => Unquote(InstallDir) is { Length: > 0 } d ? d : DefaultFolder;

    /// <summary>The file to install. Null until one is picked when none is clearly right.</summary>
    public ReleaseAsset? File
    {
        get => file ?? Release.DefaultFile;
        set => file = value;
    }

    /// <summary>Ask which program is the main one even when it seems clear.</summary>
    public bool AskMainProgram { get; set; }

    /// <summary>The "asset" pattern to save; "" makes one from the file's name (A-09).</summary>
    public string Asset { get; init; } = "";

    /// <summary>File names the main program is known to have.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];

    /// <summary>With no program in the download, track it by release as a mod or data pack (A-07).</summary>
    public bool PackWithoutProgram { get; set; } = true;

    internal string InstalledAt => Unquote(InstalledPath);

    public bool IsFolder => Mod is null && InstalledAt.Length > 0 && Directory.Exists(AppEntry.Expand(InstalledAt));

    /// <summary>The install folder has something in it, so installing asks first.</summary>
    public bool FolderInUse
    {
        get
        {
            if (Mod is not null)
            {
                // a mods folder is shared, and nothing in it is replaced
                return false;
            }

            try
            {
                string dir = AppEntry.Expand(Folder);
                return Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any();
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return true;
            }
        }
    }

    /// <summary>Takes a new lookup's answer. A picked file is kept when the new release has it too.</summary>
    public void Take(AddRelease release)
    {
        Release = release ?? throw new ArgumentNullException(nameof(release));
        file = file is null ? null : release.Files.FirstOrDefault(f => f.Name == file.Name);
    }

    /// <summary>What still stops this plan, in words for the window, or null when it can go ahead.</summary>
    public string? Missing()
    {
        if (Mod is null && Source.Source == "modrinth")
        {
            return Release.Problem;
        }

        if (AlreadyInstalled)
        {
            return MissingInstalled();
        }

        if (Release.Latest is null)
        {
            return Release.Problem;
        }

        if (Release.Files.Count == 0)
        {
            return "This release has no Windows download. If you already have the app, choose Edit and point to it.";
        }

        if (File is null)
        {
            return "Pick which file to download.";
        }

        string dir = AppEntry.Expand(Folder);
        if (Mod is not null && dir.Length == 0)
        {
            return "Choose where it goes: a Prism instance, or your game's own folder.";
        }

        if (!Path.IsPathFullyQualified(dir))
        {
            return "The install folder must be a full path. Use Browse to pick one.";
        }

        return System.IO.File.Exists(dir) ? $"{dir} is a file, not a folder." : null;
    }

    private string? MissingInstalled()
    {
        string path = InstalledAt;
        if (path.Length == 0)
        {
            return InstalledOnly
                ? "itch.io downloads go through its website. Install the app from there, then pick its .exe here."
                : Mod is not null ? "Pick the file in your game's folder."
                : "Pick the app's .exe, or a mod's folder.";
        }

        if (IsFolder)
        {
            return InstalledOnly ? "Pick the app's .exe, not a folder."
                : Release.Latest is null ? Release.Problem
                : null;
        }

        string full = AppEntry.Expand(path);
        if (!System.IO.File.Exists(full))
        {
            return $"Not found: {path}";
        }

        if (Mod is not null)
        {
            string name = full.EndsWith(ModFile.OffSuffix, StringComparison.OrdinalIgnoreCase) ? full[..^ModFile.OffSuffix.Length] : full;
            return ModFile.IsAllowed(name) ? null : "Pick a .jar or .zip file.";
        }

        return Path.GetExtension(full).Equals(".lnk", StringComparison.OrdinalIgnoreCase)
            ? "That is a shortcut. Pick the program it opens (the .exe) instead."
            : null;
    }

    private static string Unquote(string text) => (text ?? "").Trim().Trim('"');

    /// <summary>The app's name as one folder below the install folder, also when it holds characters a folder can't.</summary>
    private static string FolderName(string name)
    {
        string safe = new([.. name.Select(c => c < ' ' || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal) ? '_' : c)]);
        safe = safe.TrimEnd('.', ' ');
        return safe.Length > 0 ? safe : "app";
    }
}
