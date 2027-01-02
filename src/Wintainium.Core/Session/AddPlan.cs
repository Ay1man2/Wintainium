using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>What a release lookup for Add app found.</summary>
/// <param name="Prerelease">Pre-releases were included.</param>
/// <param name="Latest">The release, or null when there is none to show.</param>
/// <param name="Problem">Why there is no release; "" when there is one or none was looked for (itch.io).</param>
public sealed record AddRelease(bool Prerelease, ReleaseInfo? Latest, string Problem)
{
    /// <summary>The Windows files, the best match for this PC first (A-06, X-19).</summary>
    public IReadOnlyList<ReleaseAsset> Files { get; } = AssetRanking.Order(
        [.. (Latest?.Assets ?? []).Where(a => a.Url.Length > 0 && AssetPicker.Matches(a.Name, AddApp.WindowsFiles))],
        RuntimeInformation.OSArchitecture);

    /// <summary>The file that is clearly the Windows download for this PC (the first of <see cref="Files"/>), or null (X-30).</summary>
    public ReleaseAsset? Suggested => AssetRanking.Suggested(Files, RuntimeInformation.OSArchitecture);

    /// <summary>The file to use when nobody picks one: the only one or the suggested one, else null.</summary>
    public ReleaseAsset? DefaultFile => Files.Count == 1 && !FileSystems.IsForAnother(Files[0].Name, RuntimeInformation.OSArchitecture) ? Files[0] : Suggested;
}

/// <summary>Where a setup is known to put an app.</summary>
/// <param name="Program">The program people open.</param>
/// <param name="Exe">The file its version is read from, mostly the same.</param>
public sealed record UsualPlace(string Program, string Exe);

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
    }

    public AddSource Source { get; }

    public AddRelease Release { get; private set; }

    public bool Prerelease => Release.Prerelease;

    /// <summary>The name as typed; empty means the picked program's own name, else the one in the link.</summary>
    public string Name { get; set; } = "";

    /// <summary>The name the picked program gives itself (<see cref="AddApp.ProgramNameOf"/>); "" when it has none to use (X-61).</summary>
    public string ProgramName { get; set; } = "";

    /// <summary>The user's own tags for the new entry.</summary>
    public IReadOnlyList<string> Tags { get; set; } = [];

    public string AppName => Name.Trim() is { Length: > 0 } n ? n : AlreadyInstalled && ProgramName.Length > 0 ? ProgramName : Source.ShortName;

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

    public string DefaultFolder => Path.Combine(installRoot, FolderName(AppName));

    public string Folder => Unquote(InstallDir) is { Length: > 0 } d ? d : DefaultFolder;

    /// <summary>The file to install. Null until one is picked when none is clearly right.</summary>
    public ReleaseAsset? File
    {
        get => file ?? Release.DefaultFile;
        set
        {
            file = value;
            RunSetup = null;
        }
    }

    /// <summary>Whether the file is a setup program, as answered by the person; null goes by its name.</summary>
    public bool? RunSetup { get; set; }

    /// <summary>Only an .exe can be either: an .msi always installs, and an archive never does.</summary>
    public bool CanBeEither => Path.GetExtension(File?.Name ?? "").Equals(".exe", StringComparison.OrdinalIgnoreCase);

    /// <summary>The file is run as a setup, which picks its own folder, instead of being put in <see cref="Folder"/> (X-36).</summary>
    public bool IsSetup => (CanBeEither ? RunSetup : null) ?? SetupFiles.ByName(File?.Name) ?? false;

    /// <summary>The answer to <see cref="NameQuestion"/>: give the file each new version's name, or not. Null when it wasn't asked; the first update asks then.</summary>
    public bool? RenameFile { get; set; }

    /// <summary>
    /// X-63: what to ask about the file's name after an update, or null when there is nothing to ask: the app isn't
    /// one .exe, its name has no version in it, or the release doesn't clearly have a new .exe for it.
    /// </summary>
    public RenameQuestion? NameQuestion()
    {
        if (AlreadyInstalled)
        {
            return NewProgram() is ReleaseAsset newest ? RenameQuestion.For(AppName, AppEntry.Expand(InstalledAt), newest.Name) : null;
        }

        return File is ReleaseAsset chosen && !IsSetup && InPlace.IsProgram(chosen.Name)
            ? RenameQuestion.For(AppName, Path.Combine(AppEntry.Expand(Folder), chosen.Name)) : null;
    }

    /// <summary>The release's file that would replace the installed program, when that is clear.</summary>
    internal ReleaseAsset? NewProgram()
    {
        if (!AlreadyInstalled || InstalledOnly || Release.Latest is null || IsFolder || !InstalledAt.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return null;
        }

        var app = new AppEntry { Name = AppName, Exe = InstalledAt, Update = [ExeInstaller.Method] };
        app.Source = Source.Source;
        return InPlace.NewFile(app, Release.Latest.Assets) is ReleaseAsset file && !InPlace.IsInstalled(app.ExpandedExe, Windows.Value) ? file : null;
    }

    /// <summary>What Windows lists as installed, read when it is needed.</summary>
    internal Lazy<IReadOnlyList<InstalledProgram>> Windows { get; init; } = new(() => []);

    /// <summary>The entry this installs the program of, when the list has it already without one (X-54); null adds a new entry.</summary>
    public AppEntry? Replaces { get; init; }

    /// <summary>Ask which program is the main one even when it seems clear.</summary>
    public bool AskMainProgram { get; set; }

    /// <summary>The "asset" pattern to save; "" makes one from the file's name (A-09).</summary>
    public string Asset { get; init; } = "";

    /// <summary>File names the main program is known to have.</summary>
    public IReadOnlyList<string> Programs { get; init; } = [];

    /// <summary>For a setup: where it is known to put the app, offered before anything else that is found.</summary>
    public IReadOnlyList<UsualPlace> Places { get; init; } = [];

    /// <summary>For one of several setups: which one it is (<see cref="InstalledQuestion.Step"/>).</summary>
    public string Step { get; set; } = "";

    /// <summary>With no program in the download, track it by release as a mod or data pack (A-07).</summary>
    public bool PackWithoutProgram { get; set; } = true;

    internal string InstalledAt => Unquote(InstalledPath);

    public bool IsFolder => InstalledAt.Length > 0 && Directory.Exists(AppEntry.Expand(InstalledAt));

    /// <summary>The install folder has something in it, so installing asks first.</summary>
    public bool FolderInUse
    {
        get
        {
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
        string before = File?.Name ?? "";
        Release = release ?? throw new ArgumentNullException(nameof(release));
        file = file is null ? null : release.Files.FirstOrDefault(f => f.Name == file.Name);
        if (File?.Name != before)
        {
            RunSetup = null; // it was the answer for another file
        }
    }

    /// <summary>What still stops this plan, in words for the window, or null when it can go ahead.</summary>
    public string? Missing()
    {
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

        if (IsSetup)
        {
            return null; // it asks for its folder itself
        }

        string dir = AppEntry.Expand(Folder);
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
