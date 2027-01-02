using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Scan;
using Wintainium.Core.SelfInstall;

namespace Wintainium.Core.Session;

/// <summary>An app from an exported list that can be added.</summary>
/// <param name="Entry">The checked entry, as it will be saved.</param>
/// <param name="Page">Where its updates come from, to show.</param>
/// <param name="Here">Its program is on this PC.</param>
/// <param name="SamePageAs">The app in the list with the same page or program under another name; "" when there is none.</param>
/// <param name="LeftOut">What the file said about this app that isn't used, in words; "" when nothing was dropped.</param>
public sealed record ImportItem(AppEntry Entry, string Page, bool Here, string SamePageAs, string LeftOut)
{
    /// <summary>Selected to start with. The same page under another name is mostly the same app.</summary>
    public bool Selected => SamePageAs.Length == 0;
}

/// <summary>
/// Reads an exported list, or a copy of wintainium-apps.json, to add apps from it (X-54). Nothing in the list changes
/// until <see cref="Add"/>, which only adds. The file may come from anyone: every field is checked, only known ones are
/// taken, and what could start or download something else than the page shown is only taken for apps Wintainium knows.
/// </summary>
public sealed partial class ListImport
{
    /// <summary>The release of a mod or data pack that wasn't installed by this copy.</summary>
    public const string UnknownRelease = "unknown";

    public const string NotAList = "This file isn't a Wintainium list. Choose one that was saved with More > Export app list.";

    private const int MaxBytes = 5 * 1024 * 1024;
    private const int MaxApps = 2000;
    private const int MaxTags = 20;

    private static readonly string[] Methods = ["emudeck", "inapp", "installer", "zip", "replace", "download", "page"];

    private ListImport(string problem) => Problem = problem;

    /// <summary>Why the file can't be used; "" when it was read.</summary>
    public string Problem { get; }

    /// <summary>What can be added, by name.</summary>
    public IReadOnlyList<ImportItem> Items { get; private init; } = [];

    /// <summary>The colors the file has for tags of its apps.</summary>
    internal IReadOnlyDictionary<AppTag, string> Colors { get; private init; } = new Dictionary<AppTag, string>();

    /// <summary>Apps with a name that is in the list already. They stay as they are.</summary>
    public IReadOnlyList<string> Listed { get; private init; } = [];

    /// <summary>Apps that can't be used, each with the reason.</summary>
    public IReadOnlyList<string> Unusable { get; private init; } = [];

    /// <summary>What the checks need to know about this PC; tests make up their own.</summary>
    /// <param name="InstallRoot">The folder new apps go to.</param>
    /// <param name="Expand">Fills in %VARIABLES%.</param>
    /// <param name="Exists">There is a file or folder at a path.</param>
    /// <param name="BroadFolders">Folders that hold more than one app (<see cref="EntryEdits.BroadFolders"/>).</param>
    /// <param name="ReservedFolders">Folders that are never an app's own, and neither is anything below them.</param>
    public sealed record ThisPc(string InstallRoot, Func<string, string> Expand, Func<string, bool> Exists, IReadOnlyList<string> BroadFolders, IReadOnlyList<string> ReservedFolders)
    {
        public static ThisPc Real(string installRoot) =>
            new(installRoot, AppEntry.Expand, p => File.Exists(p) || Directory.Exists(p), EntryEdits.BroadFolders(), Reserved());

        /// <summary>Windows itself, what starts at sign-in, and Wintainium.</summary>
        private static string[] Reserved()
        {
            string[] all =
            [
                Environment.GetFolderPath(Environment.SpecialFolder.Windows),
                Environment.GetFolderPath(Environment.SpecialFolder.Startup),
                Environment.GetFolderPath(Environment.SpecialFolder.CommonStartup),
                AppContext.BaseDirectory,
                SelfInstaller.InstallDir(),
            ];
            return [.. all.Where(f => f.Length > 0)];
        }
    }

    /// <summary>Reads the file. A file that can't be used is explained in <see cref="Problem"/>.</summary>
    /// <param name="ownTags">The tags of this PC: the same name in another spelling is the same tag.</param>
    public static ListImport Read(string path, AppList list, ThisPc pc, IReadOnlyList<string>? ownTags = null)
    {
        try
        {
            if (new FileInfo(path).Length > MaxBytes)
            {
                return new ListImport(NotAList);
            }

            return Parse(JsonFiles.ReadText(path), list, pc, ownTags);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return new ListImport($"The file could not be read: {ex.Message}");
        }
    }

    internal static ListImport Parse(string text, AppList list, ThisPc pc, IReadOnlyList<string>? ownTags = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(pc);
        JsonArray? apps;
        JsonObject? file = null;
        try
        {
            JsonNode? root = JsonFiles.Parse(text);
            if (root is JsonObject o)
            {
                if (o.GetPositiveInt(ListExport.FormatField) is not int format)
                {
                    return new ListImport(NotAList);
                }

                if (format > ListExport.Format)
                {
                    return new ListImport("This list was exported by a newer version of Wintainium. Update Wintainium, then import it again.");
                }

                file = o;
                root = o.GetField("apps");
            }

            apps = root as JsonArray;
        }
        catch (Exception ex) when (IsBadJson(ex))
        {
            apps = null;
        }

        if (apps is null || apps.Count > MaxApps || (apps.Count > 0 && !apps.Any(a => a is JsonObject)))
        {
            return new ListImport(NotAList);
        }

        IReadOnlyList<AppEntry> known = [.. Catalog.LoadBuiltIn().Select(j => new AppEntry(j))];
        var items = new List<ImportItem>();
        var listed = new List<string>();
        var unusable = new List<string>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (JsonNode? node in apps)
        {
            string name = "";
            try
            {
                var from = new AppEntry(node as JsonObject ?? throw new InvalidDataException("not an app"));
                name = Plain(from.Name, 100);
                if (from.IsSelf)
                {
                    continue; // this copy has its own entry
                }

                if (name.Length == 0)
                {
                    throw new InvalidDataException("it has no name");
                }

                if (!names.Add(name))
                {
                    continue; // twice in the file: the first one counts
                }

                if (list.Contains(name))
                {
                    listed.Add(name);
                    continue;
                }

                ImportItem item = Check(from, name, list, known, pc);
                item.Entry.Tags = [.. item.Entry.Tags.Select(t => ownTags?.FirstOrDefault(o => o.Equals(t, StringComparison.OrdinalIgnoreCase)) ?? t)];
                items.Add(item);
            }
            catch (Exception ex) when (ex is InvalidDataException || IsBadJson(ex))
            {
                unusable.Add($"{(name.Length > 0 ? name : "An app without a name")} ({(ex is InvalidDataException ? ex.Message : "it can't be read")})");
            }
        }

        return new ListImport("")
        {
            Items = [.. items.OrderBy(i => i.Entry.Name, StringComparer.OrdinalIgnoreCase)],
            Colors = ReadColors(file, items),
            Listed = listed,
            Unusable = unusable,
        };
    }

    /// <summary>Only for tags of the apps in the file, and only colors there are to pick from.</summary>
    private static Dictionary<AppTag, string> ReadColors(JsonObject? file, IEnumerable<ImportItem> items)
    {
        var colors = new Dictionary<AppTag, string>();
        try
        {
            foreach (AppTag tag in items.SelectMany(i => TagsOf(i.Entry)).Distinct())
            {
                string named = file?.GetField(tag.IsSource ? ListExport.SourceColors : ListExport.OwnColors) is JsonObject o ? o.GetString(tag.Text) : "";
                if (AppTags.Colors.FirstOrDefault(c => c.Equals(named, StringComparison.OrdinalIgnoreCase)) is string color)
                {
                    colors[tag] = color;
                }
            }
        }
        catch (Exception ex) when (IsBadJson(ex))
        {
            // the apps matter more: these tags get the usual color
        }

        return colors;
    }

    private static IEnumerable<AppTag> TagsOf(AppEntry app) => ListExport.OwnTags(app).Append(AppTags.SourceOf(app));

    /// <summary>
    /// Gives the tags of the added apps their color from the file. A tag with a color picked on this PC keeps it.
    /// </summary>
    public void TakeColors(IEnumerable<ImportItem> added, Settings settings, ILog log)
    {
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(log);
        if (settings.Unreadable)
        {
            return; // colors aren't worth losing the settings
        }

        try
        {
            foreach (AppTag tag in added.SelectMany(i => TagsOf(i.Entry)).Distinct())
            {
                if (Colors.TryGetValue(tag, out string? color) && settings.TagColor(tag) == AppTags.DefaultColor(tag))
                {
                    settings.SetTagColor(tag, color);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"  The tag colors were not imported: {ex.Message}", LogColor.Yellow);
        }
    }

    /// <summary>System.Text.Json reads values late: a key that is there twice, or text that isn't valid Unicode, only shows then.</summary>
    private static bool IsBadJson(Exception ex) => ex is JsonException or ArgumentException or InvalidOperationException or FormatException or OverflowException;

    /// <summary>
    /// Adds the picked apps and saves the list once. When saving fails they are taken out again and the error
    /// is thrown. Returns how many were added.
    /// </summary>
    public static int Add(IEnumerable<ImportItem> picked, AppList list, ILog log)
    {
        ArgumentNullException.ThrowIfNull(picked);
        ArgumentNullException.ThrowIfNull(list);
        ArgumentNullException.ThrowIfNull(log);
        ImportItem[] items = [.. picked];
        if (items.Length == 0)
        {
            return 0;
        }

        foreach (ImportItem i in items)
        {
            list.Add(i.Entry);
        }

        try
        {
            list.Save();
        }
        catch
        {
            foreach (ImportItem i in items)
            {
                list.RemoveEntry(i.Entry);
            }

            throw;
        }

        int missing = items.Count(i => !i.Here);
        string rest = missing == 0 ? "" : $" {missing} {(missing == 1 ? "isn't" : "aren't")} on this PC yet: double-click one in the list to get it.";
        log.Write($"Imported {ListExport.Count(items.Length)}.{rest}", LogColor.Green);
        return items.Length;
    }

    private static ImportItem Check(AppEntry from, string name, AppList list, IReadOnlyList<AppEntry> known, ThisPc pc)
    {
        var leftOut = new List<string>();
        var to = new AppEntry { Name = name };
        string exe = LocalPath(from.Exe, pc) ?? throw new InvalidDataException("the path of its program can't be used");
        to.Exe = exe;
        string page = TakeSource(from, to, known, leftOut);
        AppEntry[] same = [.. known.Where(k => SameSource(k, to))];

        if (Plain(from.Asset, 300) is { Length: > 0 } asset)
        {
            to.Asset = asset;
        }

        // these start or download something the page doesn't show
        TakeKnown("downloadUrl", "its own download link");
        TakeKnown("emudeckFn", "its EmuDeck function");
        TakeKnown("hint", "its hint");

        string folder = FolderOf(exe);
        if (from.Launch.Length > 0)
        {
            string? launch = LocalPath(from.Launch, pc);
            bool ofThisApp = launch is not null && (ListExport.Below(pc.Expand(launch), pc.Expand(folder)) is not null
                || same.Any(k => pc.Expand(k.Launch).Equals(pc.Expand(launch), StringComparison.OrdinalIgnoreCase)));
            if (ofThisApp)
            {
                to.Launch = launch!;
            }
            else
            {
                leftOut.Add("the other file it starts with");
            }
        }

        if (from.InstallDir.Length > 0)
        {
            if (LocalPath(from.InstallDir, pc) is string dir && ListExport.Below(pc.Expand(exe), pc.Expand(dir)) is not null)
            {
                to.InstallDir = folder = dir.TrimEnd('\\', '/');
            }
            else
            {
                leftOut.Add("its folder");
            }
        }

        List<string> update = [.. from.Update.Select(m => m.ToLowerInvariant()).Where(m => Methods.Contains(m)).Distinct()];
        if (update.Contains("zip") && IsShared(pc.Expand(folder), pc))
        {
            // unpacking there would write over much more than this app
            update[update.IndexOf("zip")] = "download";
            update = [.. update.Distinct()];
            leftOut.Add("unpacking updates, because its folder holds more than this app");
        }

        to.Update = update.Count > 0 ? update : ["page"];
        if (from.HasInstalledTag)
        {
            to.InstalledTag = UnknownRelease;
        }

        if (from.GraceDays is int days and <= 3650)
        {
            to.Json.SetField("graceDays", days);
        }

        to.RenameFile = from.RenameFile;
        to.Tags = [.. from.Tags.Select(t => AppTags.Limit(Plain(t, 100).Replace(',', ' ')).Trim()).Take(MaxTags)];
        to.Paused = from.Paused;
        if (Plain(from.Note, 500) is { Length: > 0 } note)
        {
            to.Note = note;
        }

        bool here = pc.Exists(pc.Expand(to.Exe));
        if (!here && same.Length == 1 && UsualPlace(same[0], pc) is string usual)
        {
            // it is on this PC, in the place Scan would find it
            to.Exe = usual;
            here = true;
        }

        if (!here && to.Update[0] == "zip")
        {
            MoveFromMissingDrive(to, folder, pc);
        }

        string twin = list.Entries.FirstOrDefault(e => SameSource(e, to) || SamePath(pc.Expand(e.Exe), pc.Expand(to.Exe)))?.Name ?? "";
        return new ImportItem(to, page, here, twin, string.Join(", ", leftOut));

        void TakeKnown(string field, string words)
        {
            string value = from.Json.GetString(field);
            if (value.Length == 0)
            {
                return;
            }

            if (same.Any(k => k.Json.GetString(field) == value))
            {
                to.Json.SetField(field, value);
            }
            else
            {
                leftOut.Add(words);
            }
        }
    }

    private static string? UsualPlace(AppEntry known, ThisPc pc) =>
        known.Json.GetStringList("exe").FirstOrDefault(e => !e.Contains('{', StringComparison.Ordinal) && pc.Exists(pc.Expand(e)));

    /// <summary>Copies where the releases come from, when it is a place Wintainium can look at. Returns the page to show.</summary>
    private static string TakeSource(AppEntry from, AppEntry to, IReadOnlyList<AppEntry> known, List<string> leftOut)
    {
        string source = from.Source.Trim().ToLowerInvariant();
        string api = Links.StripUserInfo(from.Api.Trim());
        string url = Links.StripUserInfo(from.Url.Trim());
        bool goodUrl = url.Length <= 1000 && Links.IsHttps(url);
        to.Source = source;
        switch (source)
        {
            case "github":
                if (!GitHubRepo().IsMatch(from.Repo) || from.Repo.Split('/').Any(p => p is "." or ".."))
                {
                    throw new InvalidDataException("its GitHub page can't be used");
                }

                to.Repo = from.Repo;
                if (Plain(from.Tag, 200) is { Length: > 0 } tag)
                {
                    to.Tag = tag;
                }

                if (from.Prerelease)
                {
                    to.Prerelease = true;
                }

                break;
            case "gitlab" or "gitea" or "dolphin":
                if (api.Length > 1000 || !Links.IsHttps(api)
                    || (source == "dolphin" && !new Uri(api).Host.Equals("dolphin-emu.org", StringComparison.OrdinalIgnoreCase)))
                {
                    throw new InvalidDataException("the page of its releases can't be used");
                }

                to.Api = api;
                break;
            case "itch":
                if (!goodUrl || !new Uri(url).Host.EndsWith(".itch.io", StringComparison.OrdinalIgnoreCase))
                {
                    throw new InvalidDataException("its itch.io page can't be used");
                }

                break;
            case "manual":
                break;
            default:
                throw new InvalidDataException("Wintainium doesn't know its source");
        }

        string page = source switch
        {
            "github" => "github.com/" + to.Repo,
            "gitlab" or "gitea" => PageOfApi(api),
            "dolphin" => "dolphin-emu.org",
            _ => goodUrl ? Shown(new Uri(url)) : "No page, can't be checked for updates",
        };

        // it is opened when a lookup fails, so it has to be on the page that is shown
        if (goodUrl && (OnPage(new Uri(url), page) || known.Any(k => SameSource(k, to) && k.Url == url)))
        {
            to.Url = url;
        }
        else if (goodUrl)
        {
            leftOut.Add("its other web page");
        }

        return page;
    }

    private static bool OnPage(Uri url, string page)
    {
        string shown = Shown(url);
        return shown.Equals(page, StringComparison.OrdinalIgnoreCase) || shown.StartsWith(page + "/", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The project's page for the usual addresses of GitLab and Forgejo, else the address itself.</summary>
    internal static string PageOfApi(string api)
    {
        var u = new Uri(api);
        Match m = ApiPath().Match(u.AbsolutePath);
        return m.Success ? HostOf(u) + "/" + Plain(Uri.UnescapeDataString(m.Groups[1].Value), 200) : Shown(u);
    }

    private static string Shown(Uri u) => (HostOf(u) + u.AbsolutePath).TrimEnd('/');

    /// <summary>Letters that only look like English ones show as "xn--...".</summary>
    private static string HostOf(Uri u) => u.IsDefaultPort ? u.IdnHost : $"{u.IdnHost}:{u.Port}";

    internal static bool SameSource(AppEntry a, AppEntry b)
    {
        return Same(a.Repo, b.Repo) || Same(a.Api, b.Api) || Same(a.Url, b.Url);

        static bool Same(string x, string y) => x.Length > 0 && x.TrimEnd('/').Equals(y.TrimEnd('/'), StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The path as it will be saved, or null when it isn't a plain path on a drive of this PC. Network paths are refused:
    /// just looking for a file there sends the Windows sign-in to that computer. So are other spellings of a folder that
    /// Windows takes for the same one (D:\\A, D:\A., DESKTO~1), because folders are compared as text.
    /// </summary>
    private static string? LocalPath(string path, ThisPc pc)
    {
        string p = path.Trim().Replace('/', '\\');
        if (p.Split('\\').Any(part => ShortName().IsMatch(part)))
        {
            return null;
        }

        if (p.StartsWith(ListExport.AppsFolder, StringComparison.OrdinalIgnoreCase))
        {
            p = pc.InstallRoot.TrimEnd('\\', '/') + p[ListExport.AppsFolder.Length..];
        }

        string full = pc.Expand(p);
        return full.Length <= 500 && DrivePath().IsMatch(full) && !full.TrimEnd('\\').Split('\\', '/').Any(part => part.Length == 0 || part[^1] is '.' or ' ') ? p : null;
    }

    private static bool SamePath(string a, string b) => a.Replace('/', '\\').Equals(b.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// An app that Wintainium unpacks itself, from a drive this PC doesn't have, goes to the folder for new apps,
    /// or it could never be installed.
    /// </summary>
    private static void MoveFromMissingDrive(AppEntry app, string folder, ThisPc pc)
    {
        string full = pc.Expand(folder);
        if (full.Length < 3 || pc.Exists(full[..2] + "\\"))
        {
            return;
        }

        string name = full.TrimEnd('\\', '/').Split('\\', '/')[^1];
        string to = pc.InstallRoot.TrimEnd('\\', '/') + "\\" + (name.EndsWith(':') ? "app" : name);
        string exe = pc.Expand(app.Exe);
        string launch = pc.Expand(app.Launch);
        app.Exe = to + ListExport.Below(exe, full);
        if (app.Launch.Length > 0 && ListExport.Below(launch, full) is string l)
        {
            app.Launch = to + l;
        }

        if (app.InstallDir.Length > 0)
        {
            app.InstallDir = to;
        }
    }

    private static string FolderOf(string path) => path[..Math.Max(path.LastIndexOfAny(['\\', '/']), 0)];

    /// <summary>A drive itself, a folder for several apps, a folder that holds one of those, or one in a reserved folder.</summary>
    private static bool IsShared(string folder, ThisPc pc)
    {
        string f = Clean(folder);
        string root = Clean(pc.InstallRoot);

        // a portable copy can have its apps next to it
        bool ownApp = ListExport.Below(f, root) is not null;
        return f.Length <= 2
            || pc.BroadFolders.Concat(pc.ReservedFolders).Append(root).Select(Clean).Any(b => SamePath(b, f) || ListExport.Below(b, f) is not null)
            || (!ownApp && pc.ReservedFolders.Any(r => ListExport.Below(f, Clean(r)) is not null));

        static string Clean(string path) => path.Replace('/', '\\').TrimEnd('\\');
    }

    /// <summary>One line without control and invisible characters, which could make a text look like another one.</summary>
    private static string Plain(string text, int max)
    {
        var sb = new StringBuilder();
        foreach (Rune r in text.EnumerateRunes())
        {
            bool space = Rune.GetUnicodeCategory(r) is UnicodeCategory.Control or UnicodeCategory.LineSeparator or UnicodeCategory.ParagraphSeparator;
            bool hidden = Rune.GetUnicodeCategory(r) is UnicodeCategory.Format or UnicodeCategory.OtherNotAssigned or UnicodeCategory.PrivateUse;
            string part = space ? " " : hidden ? "" : r.ToString();
            if (sb.Length + part.Length > max)
            {
                break;
            }

            sb.Append(part);
        }

        return sb.ToString().Trim();
    }

    [GeneratedRegex(@"^[A-Za-z0-9_.-]+/[A-Za-z0-9_.-]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex GitHubRepo();

    [GeneratedRegex(@"^/api/v(?:1/repos|4/projects)/(.+?)/releases(?:/.*)?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ApiPath();

    [GeneratedRegex(@"~[0-9]+(?:\.[^.]{0,3})?\z", RegexOptions.CultureInvariant)]
    private static partial Regex ShortName();

    [GeneratedRegex(@"^[A-Za-z]:[\\/][^:*?""<>|\x00-\x1F]+\z", RegexOptions.CultureInvariant)]
    private static partial Regex DrivePath();
}
