using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>Which releases of a GitHub app count.</summary>
public enum Follow
{
    Stable,
    Prereleases,

    /// <summary>One rolling tag, such as "nightly".</summary>
    Tag,
}

/// <summary>What the Edit window shows and changes. Paths keep their %VARIABLES%.</summary>
public sealed record EntryForm
{
    public required string Name { get; init; }

    public required string Exe { get; init; }

    /// <summary>"" when the app's folder is simply the one its program is in.</summary>
    public required string InstallDir { get; init; }

    public required Follow Follow { get; init; }

    /// <summary>Only counts with <see cref="Follow.Tag"/>.</summary>
    public required string Tag { get; init; }

    /// <summary>The Minecraft version and mod loader a Modrinth file must be made for; "" for other sources.</summary>
    public string GameVersion { get; init; } = "";

    public string Loader { get; init; } = "";

    /// <summary>The file name pattern; "" asks when a release has several files.</summary>
    public required string Asset { get; init; }

    /// <summary>Null for the default.</summary>
    public required int? GraceDays { get; init; }

    /// <summary>Update methods in use, the first one first.</summary>
    public required IReadOnlyList<string> Methods { get; init; }

    /// <summary>The app's folder with %VARIABLES% expanded.</summary>
    public string Folder => InstallDir.Length > 0 ? AppEntry.Expand(InstallDir) : Path.GetDirectoryName(AppEntry.Expand(Exe)) ?? "";

    public static EntryForm From(AppEntry e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new EntryForm
        {
            Name = e.Name,
            Exe = e.Exe,
            InstallDir = e.InstallDir,
            Follow = e.Tag.Length > 0 ? Follow.Tag : e.Prerelease ? Follow.Prereleases : Follow.Stable,
            Tag = e.Tag,
            GameVersion = e.GameVersion,
            Loader = e.Loader,
            Asset = e.Asset,
            GraceDays = e.GraceDays,
            Methods = [.. e.Update.Distinct(StringComparer.OrdinalIgnoreCase)],
        };
    }
}

/// <summary>One way to update, as the Edit window lists it.</summary>
public sealed record MethodChoice(string Method, string Label, string About, bool First);

/// <summary>One answer to "which file": its text, and the pattern it saves.</summary>
public sealed record FileChoice(string Label, string Asset);

/// <summary>One answer to "how many days newer"; null is the default.</summary>
public sealed record GraceChoice(string Label, int? Days);

/// <summary>
/// The Edit window's work, without the window: what can be changed for an app, the checks, and
/// saving. Only fields that were changed are written; the others, and their order, stay as they are.
/// </summary>
public sealed partial class EditApp
{
    public const string AskForFile = "Ask when there are several files";

    private const string PickProgramFirst = "Pick the program first";

    private static readonly (string Method, string About)[] KnownMethods =
    [
        ("zip", "backs up the folder, unpacks the release"),
        ("installer", "downloads the installer and offers to run it"),
        ("file", "puts the new file in, moves the old one to a folder next to it"),
        ("download", "downloads the file and shows it in Explorer"),
        ("inapp", "starts the app, to use its own updater"),
        ("emudeck", "uses EmuDeck's own installer"),
        ("page", "opens the release page in your browser"),
    ];

    private static readonly int[] GraceSteps = [1, 2, 3, 5, 7, 10, 14, 21, 30, 45, 60, 90];

    private readonly AppSession session;
    private readonly AppRow row;
    private readonly IReadOnlyList<string> broad;

    // filled by lookups off the window's thread
    private readonly ConcurrentDictionary<string, ReleaseInfo> releases = new(StringComparer.Ordinal);

    /// <param name="broad">Folders that can't be one app's own; <see cref="EntryEdits.BroadFolders"/> when null.</param>
    public EditApp(AppSession session, AppRow row, IEnumerable<string>? broad = null)
    {
        this.session = session ?? throw new ArgumentNullException(nameof(session));
        this.row = row ?? throw new ArgumentNullException(nameof(row));
        this.broad = [.. broad ?? EntryEdits.BroadFolders()];
        Start = EntryForm.From(row.Entry);
        if (row.Assets.Count > 0)
        {
            releases[Key(Start)] = new ReleaseInfo { Tag = row.LatestTag, Assets = row.Assets };
        }
    }

    /// <summary>The entry as it is now.</summary>
    public EntryForm Start { get; }

    /// <summary>Why the program can't be changed, or null when it can.</summary>
    public string? NoExe => EntryEdits.CannotChangeExe(row);

    /// <summary>Why the folder can't be changed, or null when it can.</summary>
    public string? NoFolder => row.Self ? "Wintainium's own row always points at itself." : null;

    /// <summary>Only GitHub releases have pre-releases and rolling tags to follow.</summary>
    public bool HasReleaseKinds => IsSource("github");

    /// <summary>A Modrinth file is made for one Minecraft version and mod loader.</summary>
    public bool HasGame => IsSource("modrinth");

    /// <summary>False when there are no release files to choose from, or "downloadUrl" already names the file.</summary>
    public bool HasFiles => row.Entry.DownloadUrl.Length == 0 && EntryEdits.HasDownloads(row.Entry);

    /// <summary>Grace days compare dates, which mods (compared by release) and manual apps don't use.</summary>
    public bool HasGraceDays => !IsSource("manual") && !row.Entry.HasInstalledTag;

    /// <summary>The methods in use, in order, then the others this app could use.</summary>
    public IReadOnlyList<MethodChoice> Methods()
    {
        var list = Start.Methods.Select((m, i) => Choice(m, first: i == 0)).ToList();
        list.AddRange(KnownMethods
            .Where(k => !Start.Methods.Contains(k.Method, StringComparer.OrdinalIgnoreCase) && Offers(k.Method))
            .Select(k => Choice(k.Method, first: false)));
        return list;

        static MethodChoice Choice(string method, bool first)
        {
            string label = StatusEngine.MethodLabel(method);
            string about = KnownMethods.FirstOrDefault(k => k.Method.Equals(method, StringComparison.OrdinalIgnoreCase)).About ?? "";
            return new MethodChoice(method, label.Length > 0 ? label : method, about, first);
        }
    }

    /// <summary>
    /// The methods when another one is picked to update by. One that was offered already moves to the front
    /// and the rest stay behind it; a new one takes the place of the first.
    /// </summary>
    public static IReadOnlyList<string> PutFirst(IReadOnlyList<string> offered, string method) =>
        [method, .. offered.Contains(method) ? offered.Where(m => m != method) : offered.Skip(1)];

    /// <summary>The methods with these offered behind the first one; the ones offered before keep their order.</summary>
    public static IReadOnlyList<string> Offer(IReadOnlyList<string> methods, IReadOnlyList<string> others) =>
        [methods[0], .. methods.Skip(1).Where(others.Contains), .. others.Where(m => !methods.Contains(m))];

    private bool Offers(string method) => method switch
    {
        "file" => HasGame,
        "zip" => EntryEdits.CannotSwitchToZip(row) is null,
        "installer" or "download" => EntryEdits.HasDownloads(row.Entry),
        "inapp" => !row.Self && !row.Entry.HasInstalledTag,
        "emudeck" => row.Entry.EmudeckFn.Length > 0,
        _ => true,
    };

    /// <summary>The form with another program, or why it can't be that one. A folder set apart that doesn't hold it is dropped.</summary>
    public (EntryForm Form, string? Problem) WithExe(EntryForm form, string path)
    {
        ArgumentNullException.ThrowIfNull(form);
        if ((NoExe ?? EntryEdits.CheckExe(path)) is string why)
        {
            return (form, why);
        }

        string full = Path.GetFullPath(path.Trim().Trim('"'));
        if (EntryEdits.SamePath(full, AppEntry.Expand(form.Exe)))
        {
            return (form, null);
        }

        bool keepFolder = form.InstallDir.Length > 0 && EntryEdits.IsInside(full, form.Folder);
        return (form with { Exe = EntryEdits.KeepVariables(form.Exe, full), InstallDir = keepFolder ? form.InstallDir : "" }, null);
    }

    /// <summary>
    /// The form with another folder, or why it can't be that one. When the app was moved, its program
    /// (a mod's tracked file) is found at the same place inside the new folder.
    /// </summary>
    public (EntryForm Form, string? Problem) WithFolder(EntryForm form, string path)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (NoFolder is string no)
        {
            return (form, no);
        }

        string picked = (path ?? "").Trim().Trim('"');
        string dir = picked.Length > 0 ? EntryEdits.Trimmed(Path.GetFullPath(picked)) : "";
        string exe = AppEntry.Expand(form.Exe);
        string newExe = form.Exe;
        if (dir.Length > 0 && exe.Length > 0 && form.Folder.Length > 0 && !EntryEdits.IsInside(exe, dir) && EntryEdits.IsInside(exe, form.Folder))
        {
            string moved = Path.Combine(dir, Path.GetRelativePath(Path.GetFullPath(form.Folder), Path.GetFullPath(exe)));
            if (File.Exists(moved))
            {
                newExe = EntryEdits.KeepVariables(form.Exe, moved);
                exe = moved;
            }
        }

        if (CheckFolder(dir, exe) is string why)
        {
            return (form, why);
        }

        if (EntryEdits.SamePath(dir, form.Folder))
        {
            return (form, null);
        }

        // "installDir" only when the folder isn't simply the program's own (mods always keep theirs)
        bool own = !row.Entry.HasInstalledTag && EntryEdits.SamePath(dir, Path.GetDirectoryName(exe) ?? "");
        string old = form.InstallDir.Length > 0 ? form.InstallDir : form.Exe;
        return (form with { Exe = newExe, InstallDir = own ? "" : EntryEdits.KeepVariables(old, dir) }, null);
    }

    /// <summary>The answers to "which file" for a release, best file for this PC first.</summary>
    public IReadOnlyList<FileChoice> Files(EntryForm form, ReleaseInfo? release)
    {
        ArgumentNullException.ThrowIfNull(form);
        IReadOnlyList<ReleaseAsset> assets = release?.Assets ?? [];
        var list = new List<FileChoice> { new(AskForFile, "") };
        string[] rules = [.. new[] { form.Asset, Start.Asset }.Where(r => r.Length > 0).Distinct()];
        var only = rules.ToDictionary(r => r, r => Matching(r, assets) is [ReleaseAsset one] ? one : null);
        list.AddRange(rules.Where(r => only[r] is null).Select(r => new FileChoice($"Files that match: {r}", r)));

        Architecture os = RuntimeInformation.OSArchitecture;
        foreach (ReleaseAsset a in AssetRanking.Order([.. assets.Where(a => a.Url.Length > 0)], os))
        {
            // a file the current pattern already finds keeps that pattern
            string pattern = rules.FirstOrDefault(r => only[r] == a) ?? PatternFor(a, release!);
            list.Add(new FileChoice(a.Name, pattern));
        }

        return list;
    }

    /// <summary>
    /// The pattern saved for a file: Add app's, which allows any version number, with dates, build
    /// numbers and commit ids allowed to change too. When that also finds another file of the release
    /// (app-2.0.0.zip and app-2.0.0-arm64.zip), one that allows less in the version's place.
    /// </summary>
    private static string PatternFor(ReleaseAsset file, ReleaseInfo release)
    {
        string plain = AddApp.AssetPattern(file.Name, release.Tag);
        string wide = BuildNumber().Replace(plain, "[0-9a-f-]+");
        string[] tries = [wide, wide.Replace(".+", @"\d[\w.]*", StringComparison.Ordinal), wide.Replace(".+", @"[\d.]+", StringComparison.Ordinal), plain];
        return tries.FirstOrDefault(p => Matching(p, release.Assets) is [ReleaseAsset one] && one == file) ?? plain;
    }

    /// <summary>What to know about the chosen file, or "" when there is nothing to say.</summary>
    public static string FileNote(EntryForm form, ReleaseInfo? release)
    {
        ArgumentNullException.ThrowIfNull(form);
        if (release is null)
        {
            return "";
        }

        IReadOnlyList<ReleaseAsset> found = Matching(form.Asset, release.Assets);
        if (found.Count == 0)
        {
            return release.Assets.Count == 0
                ? "The latest release has no files."
                : "No file of the latest release matches, so updates would open the release page.";
        }

        if (form.Methods.Contains("zip", StringComparer.OrdinalIgnoreCase) && !found.Any(a => EntryEdits.IsArchive(a.Name)))
        {
            return "Zip install needs a .zip or .7z file.";
        }

        return found.Count > 1 && form.Asset.Length > 0 ? $"{found.Count} files of the latest release match, so you will be asked which one." : "";
    }

    /// <summary>The answers to "how many days newer".</summary>
    public IReadOnlyList<GraceChoice> GraceDays(EntryForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        IEnumerable<int> days = GraceSteps.Concat(new[] { form.GraceDays, Start.GraceDays }.OfType<int>()).Distinct().Order();
        return [new GraceChoice($"Default ({Days(session.Settings.GraceDays)})", null), .. days.Select(d => new GraceChoice(Days(d), d))];

        static string Days(int d) => d == 1 ? "1 day" : string.Create(CultureInfo.InvariantCulture, $"{d} days");
    }

    /// <summary>The release already known for what the form follows, or null when it must be looked up.</summary>
    public ReleaseInfo? Known(EntryForm form) => releases.GetValueOrDefault(Key(form));

    /// <summary>Looks up the latest release of what the form follows, or says why that failed.</summary>
    public async Task<(ReleaseInfo? Release, string? Problem)> LookUpAsync(EntryForm form, CancellationToken cancel = default)
    {
        if (Known(form) is ReleaseInfo known)
        {
            return (known, null);
        }

        AppEntry trial = Trial();
        WriteFollow(trial, form);
        try
        {
            ReleaseInfo? found = await session.LatestReleaseAsync(trial, cancel).ConfigureAwait(false);
            if (found is null)
            {
                return (null, "no release was found.");
            }

            releases[Key(form)] = found;
            return (found, null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            // as in ReleaseLookup: any failure only means there are no files to show
            return (null, ex.Message);
        }
    }

    /// <summary>The tags to choose a rolling tag from, or why they can't be read.</summary>
    public async Task<(IReadOnlyList<string> Tags, string? Problem)> TagsAsync(CancellationToken cancel = default)
    {
        try
        {
            IReadOnlyList<string> tags = await session.ReleaseTagsAsync(Trial(), cancel).ConfigureAwait(false);
            return (tags, tags.Count == 0 ? "it has no releases." : null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            return ([], ex.Message);
        }
    }

    /// <summary>The Modrinth project, to choose another Minecraft version or loader from, or why it can't be read.</summary>
    public async Task<(ModrinthProject? Project, string? Problem)> ProjectAsync(CancellationToken cancel = default)
    {
        try
        {
            return (await session.ModrinthAsync(row.Entry.Api, cancel).ConfigureAwait(false), null);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            return (null, ex.Message);
        }
    }

    /// <summary>The form for another Minecraft version. The loader stays when that version has it, else the first one there is.</summary>
    public static EntryForm WithGameVersion(EntryForm form, ModrinthProject project, string gameVersion)
    {
        ArgumentNullException.ThrowIfNull(form);
        ArgumentNullException.ThrowIfNull(project);
        IReadOnlyList<string> loaders = project.LoadersFor(gameVersion);
        bool keep = form.Loader.Length == 0 || loaders.Count == 0 || loaders.Contains(form.Loader);
        return form with { GameVersion = gameVersion, Loader = keep ? form.Loader : loaders[0] };
    }

    /// <summary>Why the form can't be saved, or null when it can. Fields that weren't changed are not checked.</summary>
    public string? Check(EntryForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        string name = form.Name.Trim();
        if (name.Length == 0)
        {
            return "The app needs a name.";
        }

        if (name != Start.Name && session.List.Entries.Any(e => !ReferenceEquals(e, row.Entry) && e.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
        {
            return $"Another app is already called {name}.";
        }

        if (form.Follow == Follow.Tag && form.Tag.Trim().Length == 0)
        {
            return "Pick the rolling tag to follow, or another kind of release.";
        }

        if (form.Methods.Count == 0)
        {
            return "Pick a way to update.";
        }

        // zip updates write into the folder, so it is checked whenever that is new
        bool newZip = form.Methods.Contains("zip", StringComparer.OrdinalIgnoreCase)
            && (!Start.Methods.Contains("zip", StringComparer.OrdinalIgnoreCase)
                || (IsZip(form.Methods[0]) && !IsZip(Start.Methods[0]))
                || form.Exe != Start.Exe
                || form.InstallDir != Start.InstallDir);
        return newZip ? CheckFolder(form.Folder, AppEntry.Expand(form.Exe)) : null;

        static bool IsZip(string method) => method.Equals("zip", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Writes the changed fields and saves the list. The saved lookup moves along with a new name; it
    /// is dropped when other releases are followed. True when something changed; when saving fails the
    /// entry is put back as it was.
    /// </summary>
    public bool Save(EntryForm form)
    {
        ArgumentNullException.ThrowIfNull(form);
        ILog log = session.Log;
        if (Check(form) is string why)
        {
            log.Write($"  {why}", LogColor.Yellow);
            return false;
        }

        AppEntry? entry = EntryEdits.Find(session, row);
        if (entry is null)
        {
            return false;
        }

        string oldName = entry.Name;
        var before = (JsonObject)entry.Json.DeepClone();
        bool otherReleases = Write(entry, form with { Name = form.Name.Trim(), Tag = form.Tag.Trim() });
        if (JsonNode.DeepEquals(before, entry.Json))
        {
            log.Write($"  Nothing was changed for {oldName}.");
            return false;
        }

        try
        {
            session.List.Save();
        }
        catch
        {
            entry.Json.Clear();
            foreach ((string field, JsonNode? value) in before)
            {
                entry.Json[field] = value?.DeepClone();
            }

            throw;
        }

        MoveSavedLookup(oldName, entry.Name, otherReleases);
        log.Write(oldName == entry.Name ? $"  Saved the changes to {oldName}." : $"  Saved the changes to {entry.Name} (it was called {oldName}).", LogColor.Green);
        if (entry.Exe != Start.Exe && entry.Launch.Length > 0)
        {
            log.Write($"  Launch still starts {entry.ExpandedLaunch} (its \"launch\" in wintainium-apps.json).", LogColor.Yellow);
        }

        return true;
    }

    /// <summary>Returns true when the entry now follows other releases than before.</summary>
    private bool Write(AppEntry entry, EntryForm form)
    {
        if (form.Name != Start.Name)
        {
            entry.Name = form.Name;
        }

        if (form.Exe != Start.Exe)
        {
            entry.Exe = form.Exe;
        }

        if (form.InstallDir != Start.InstallDir)
        {
            WriteText(entry, "installDir", form.InstallDir);
        }

        if (form.Asset != Start.Asset)
        {
            WriteText(entry, "asset", form.Asset);
        }

        if (form.GraceDays != Start.GraceDays)
        {
            if (form.GraceDays is int days)
            {
                entry.Json.SetField("graceDays", JsonValue.Create(days));
            }
            else
            {
                entry.Json.RemoveField("graceDays");
            }
        }

        if (!form.Methods.SequenceEqual(Start.Methods))
        {
            entry.Update = form.Methods;
        }

        return WriteFollow(entry, form);
    }

    private bool WriteFollow(AppEntry entry, EntryForm form)
    {
        if (Key(form) == Key(Start))
        {
            return false;
        }

        // skipped among the releases followed until now
        entry.SkipTag = "";

        // a rolling tag wins over "prerelease", which is then left as it is
        WriteText(entry, "gameVersion", form.GameVersion);
        WriteText(entry, "loader", form.Loader);
        WriteText(entry, "tag", form.Follow == Follow.Tag ? form.Tag.Trim() : "");
        if (form.Follow == Follow.Prereleases)
        {
            entry.Prerelease = true;
        }
        else if (form.Follow == Follow.Stable)
        {
            entry.Json.RemoveField("prerelease");
        }

        return true;
    }

    private static void WriteText(AppEntry entry, string field, string value)
    {
        if (value.Length > 0)
        {
            entry.Json.SetField(field, JsonValue.Create(value));
        }
        else
        {
            entry.Json.RemoveField(field);
        }
    }

    /// <summary>The cache is keyed by name, so a new name takes its saved answer along.</summary>
    private void MoveSavedLookup(string oldName, string newName, bool otherReleases)
    {
        if (oldName == newName && !otherReleases)
        {
            return;
        }

        if (otherReleases)
        {
            session.Cache.Remove(oldName);
        }

        if (session.List.Contains(oldName) && !oldName.Equals(newName, StringComparison.OrdinalIgnoreCase))
        {
            // another entry has the old name too: the answer may be its
            session.Cache.Remove(newName);
        }
        else
        {
            session.Cache.Rename(oldName, newName);
        }

        session.Cache.Save();
    }

    private string? CheckFolder(string dir, string exe) => EntryEdits.CheckZipFolder(dir, row.App, exe, row.Entry.HasInstalledTag ? null : PickProgramFirst, broad);

    private static IReadOnlyList<ReleaseAsset> Matching(string pattern, IReadOnlyList<ReleaseAsset> assets) =>
        [.. assets.Where(a => a.Url.Length > 0 && (pattern.Length == 0 || AssetPicker.Matches(a.Name, pattern)))];

    private AppEntry Trial() => new((JsonObject)row.Entry.Json.DeepClone());

    /// <summary>The same text for forms that follow the same releases.</summary>
    private static string Key(EntryForm form) =>
        (form.Follow == Follow.Tag ? "tag " + form.Tag.Trim() : form.Follow.ToString()) + (form.GameVersion.Length > 0 ? $" {form.GameVersion} {form.Loader}" : "");

    private bool IsSource(string source) => row.Entry.Source.Equals(source, StringComparison.OrdinalIgnoreCase);

    /// <summary>A date (2026-12-24), a commit id with a digit in it, or a number of four digits or more.</summary>
    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}|(?<![0-9a-z])(?=[a-f]*\d)[0-9a-f]{7,40}(?![0-9a-z])|\d{4,}", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex BuildNumber();
}
