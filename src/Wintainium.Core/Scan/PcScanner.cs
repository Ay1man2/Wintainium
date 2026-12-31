using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Session;
using Wintainium.Core.Status;

namespace Wintainium.Core.Scan;

/// <summary>
/// Read-only scan for what on this PC came from GitHub (or GitLab, Codeberg, Forgejo, itch.io
/// and similar), so nothing is missing from the list (Find-Sources -PassThru). Nothing is
/// changed, moved or deleted. Git clones are not searched: the Scan window never used them.
/// </summary>
public sealed partial class PcScanner
{
    public const string SelfRepo = "Ay1man2/Wintainium";

    public const string InstalledSelfHint = "Run the new Wintainium.exe when asked, close Wintainium when it says so, and it reopens updated. Your list, settings and token are kept.";
    public const string PortableSelfHint = "Close Wintainium, then unpack the new portable zip over this folder. Your list, settings and token are kept.";

    private readonly ScanOptions o;
    private readonly List<ScanRow> rows = [];
    private readonly HashSet<string> trackedRepos = new(StringComparer.Ordinal);
    private readonly HashSet<string> trackedUrls = new(StringComparer.Ordinal);
    private readonly HashSet<string> trackedExes = new(StringComparer.Ordinal);
    private readonly List<string> trackedDirs = [];
    private IReadOnlyList<InstalledApp> installed = [];
    private readonly Dictionary<string, RepoInfo> archiveOrigin = new(StringComparer.Ordinal);

    public PcScanner(ScanOptions options)
    {
        o = options ?? throw new ArgumentNullException(nameof(options));
        foreach (AppEntry t in o.Tracked)
        {
            if (t.Repo.Length > 0)
            {
                trackedRepos.Add(t.Repo.ToLowerInvariant());
            }

            string? fromApi = RepoFromApi(t.Api);
            if (fromApi is not null)
            {
                trackedRepos.Add(fromApi.ToLowerInvariant());
            }

            if (t.Url.Length > 0)
            {
                trackedUrls.Add(t.Url.TrimEnd('/').ToLowerInvariant());
            }

            if (t.Exe.Length > 0)
            {
                string exe = o.Expand(t.Exe);
                trackedExes.Add(Key(exe));
                trackedDirs.Add(Key(Parent(exe)));
            }
        }
    }

    /// <summary>Runs the scan. Slow on big folders: call it off the UI thread.</summary>
    public ScanResult Run(CancellationToken cancel = default)
    {
        (installed, int leftOut) = InstalledApps.Read(o.Installed, o.Catalog.SelectMany(k => k.GetStringList("installed")));
        ScanKnown();
        ScanSelf();
        ScanDownloads(cancel);
        ScanApps(cancel);
        ScanInstalled();
        int mods = ScanMods(cancel);
        (List<ScanCandidate> candidates, int hidden) = Candidates();
        string[] roots = [.. o.AppRoots.Concat(o.DownloadRoots).Where(r => r.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
        return new ScanResult(candidates, hidden, mods, rows, roots) { LeftOut = leftOut };
    }

    /// <summary>A ready-to-add entry for something found (New-AppDef).</summary>
    public static JsonObject NewAppDef(string name, RepoInfo info, string exe)
    {
        ArgumentNullException.ThrowIfNull(info);
        var d = new JsonObject { ["name"] = name, ["exe"] = exe };
        switch (info.Site)
        {
            case "itch.io":
                d["source"] = "itch";
                d["url"] = info.Url;
                d["update"] = new JsonArray("page");
                break;
            case "github.com":
                d["source"] = "github";
                d["repo"] = info.Repo;
                d["update"] = new JsonArray("download", "page");
                break;
            case "gitlab.com":
                d["source"] = "gitlab";
                d["api"] = $"https://gitlab.com/api/v4/projects/{Uri.EscapeDataString(info.Repo)}/releases/permalink/latest";
                d["update"] = new JsonArray("download", "page");
                break;
            default:
                // Codeberg, Forgejo and Gitea share one release API
                d["source"] = "gitea";
                d["api"] = $"https://{info.Site}/api/v1/repos/{info.Repo}/releases/latest";
                d["update"] = new JsonArray("download", "page");
                break;
        }

        return d;
    }

    private static string Key(string path) => path.Replace('/', '\\').TrimEnd('\\').ToLowerInvariant();

    private static string Parent(string path) => Path.GetDirectoryName(path.Replace('\\', Path.DirectorySeparatorChar)) ?? "";

    /// <summary>Catalog paths use backslashes; on another OS (tests) they become that OS's separator.</summary>
    private static string Native(string path) => Path.DirectorySeparatorChar == '\\' ? path : path.Replace('\\', Path.DirectorySeparatorChar);

    private static string? RepoFromApi(string api)
    {
        Match m = ReposApi().Match(api ?? "");
        if (m.Success)
        {
            return m.Groups[1].Value;
        }

        m = ProjectsApi().Match(api ?? "");
        return m.Success ? Uri.UnescapeDataString(m.Groups[1].Value) : null;
    }

    private bool IsTrackedRepo(string repo) => repo.Length > 0 && trackedRepos.Contains(repo.ToLowerInvariant());

    private static bool IsRepoOf(AppEntry t, string repo) =>
        repo.Length > 0 && (repo.Equals(t.Repo, StringComparison.OrdinalIgnoreCase) || repo.Equals(RepoFromApi(t.Api), StringComparison.OrdinalIgnoreCase));

    /// <summary>
    /// The catalog lists two programs of one project (Audacity 3 and 4), and the tracked entry's program is
    /// the other one. Told apart by the program file: older entries can have the other one's name.
    /// </summary>
    private bool IsOtherVersion(AppEntry t, JsonObject known, string repo)
    {
        string file = FileName(t.Exe);
        return file.Length > 0 && IsRepoOf(t, repo) && !HasFile(known)
            && o.Catalog.Any(k => k != known && repo.Equals(k.GetString("repo"), StringComparison.OrdinalIgnoreCase) && HasFile(k));

        bool HasFile(JsonObject k) => k.GetStringList("exe").Any(e => FileName(e).Equals(file, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// The page is tracked, and this isn't clearly another app of the same project. It is another one only when
    /// the tracked program is still there, and both the names and the program files differ.
    /// </summary>
    private bool IsTrackedApp(string repo, string url, string name, string exe)
    {
        if (!IsTrackedRepo(repo) && !IsTrackedUrl(url))
        {
            return false;
        }

        return exe.Length == 0 || repo.Equals(SelfRepo, StringComparison.OrdinalIgnoreCase)
            || o.Tracked.Any(t => (IsRepoOf(t, repo) || (url.Length > 0 && Key(t.Url) == Key(url)))
                && (t.Exe.Length == 0 || !File.Exists(Native(o.Expand(t.Exe))) || PlainApp(t.Name) == PlainApp(name) || PlainApp(Stem(t.Exe)) == PlainApp(Stem(exe))));

        static string PlainApp(string s)
        {
            string n = InstalledApps.PlainName(Platform().Replace(CopyNumber().Replace(s, ""), ""));
            string bare = FileVersion().Replace(n, "");
            return MainProgram.Plain(bare.Length > 0 ? bare : n);
        }

        static string Stem(string path) => Path.GetFileNameWithoutExtension(FileName(path));
    }

    private bool HasSibling(JsonObject known, string repo) =>
        repo.Length > 0 && o.Catalog.Any(k => k != known && repo.Equals(k.GetString("repo"), StringComparison.OrdinalIgnoreCase));

    private static string FileName(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    private bool IsTrackedUrl(string url) => url.Length > 0 && trackedUrls.Contains(url.TrimEnd('/').ToLowerInvariant());

    private bool IsTrackedDir(string dir)
    {
        string d = Key(dir);
        return trackedDirs.Exists(t => d == t || d.StartsWith(t + "\\", StringComparison.Ordinal) || t.StartsWith(d + "\\", StringComparison.Ordinal));
    }

    private (string Host, string Referrer)? Origin(string path)
    {
        string? z = o.Marks.Read(path);
        if (z is null)
        {
            return null;
        }

        string host = "";
        string referrer = "";
        foreach (string line in z.Split('\n'))
        {
            string l = line.TrimEnd('\r');
            if (l.StartsWith("HostUrl=", StringComparison.OrdinalIgnoreCase))
            {
                host = l["HostUrl=".Length..].Trim();
            }
            else if (l.StartsWith("ReferrerUrl=", StringComparison.OrdinalIgnoreCase))
            {
                referrer = l["ReferrerUrl=".Length..].Trim();
            }
        }

        return (host, referrer);
    }

    /// <summary>Where a file came from: its own download mark, or the archive it was unpacked from (Resolve-Origin).</summary>
    private RepoInfo? ResolveOrigin(string path)
    {
        if (Origin(path) is not (string host, string referrer))
        {
            return null;
        }

        RepoInfo? info = SourceUrls.Parse(referrer, o.RepoIds);
        if (info is null || (info.Repo.Length == 0 && info.Url.Length == 0))
        {
            RepoInfo? h = SourceUrls.Parse(host, o.RepoIds);
            if (h is not null && (h.Repo.Length > 0 || h.Url.Length > 0 || info is null))
            {
                info = h;
            }
        }

        if (info is null && referrer.Length > 0 && archiveOrigin.TryGetValue(referrer.ToLowerInvariant(), out RepoInfo? a))
        {
            info = a;
        }

        return info;
    }

    // 0. Apps Wintainium recognizes at their usual paths
    private void ScanKnown()
    {
        foreach (JsonObject k in o.Catalog)
        {
            (string Raw, string Full)? hit = null;
            foreach (string cand in k.GetStringList("exe"))
            {
                string raw = cand.Replace("{EmulationPath}", o.EmulationPath, StringComparison.Ordinal);
                string full = o.Expand(raw);
                if (File.Exists(Native(full)))
                {
                    hit = (raw, full);
                    break;
                }
            }

            // installed somewhere else: Windows knows where
            if (hit is null && InstalledAs(k) is string elsewhere)
            {
                hit = (elsewhere, elsewhere);
            }

            if (hit is not (string rawPath, string fullPath))
            {
                continue;
            }

            string repo = k.GetString("repo");
            string repoKey = repo.Length > 0 ? repo : RepoFromApi(k.GetString("api")) ?? "";
            string name = k.GetString("name");
            bool isTracked = trackedExes.Contains(Key(fullPath))
                || o.Tracked.Any(t => (IsRepoOf(t, repoKey) || string.Equals(t.Name, name, StringComparison.OrdinalIgnoreCase)) && !IsOtherVersion(t, k, repoKey));
            // the same key in every scan, whichever of the two is found or in the list
            string ownKey = HasSibling(k, repoKey) ? $"{repoKey}|{MainProgram.Plain(name)}".ToLowerInvariant() : "";
            var def = k.DeepClone().AsObject();
            if (!isTracked && IsNameTaken(name) && k.GetStringList("installed").LastOrDefault(n => !IsNameTaken(n)) is string free)
            {
                name = free;
                def.SetField("name", name);
            }

            def.RemoveField("get"); // only for Get apps
            def.RemoveField("installed"); // only for finding it
            def.SetField("exe", rawPath);
            var methods = k.GetStringList("update").Where(m => !m.Equals("emudeck", StringComparison.OrdinalIgnoreCase) || o.EmuDeckBackend).ToList();
            if (methods.Count == 0)
            {
                methods.Add("page");
            }

            def.SetField("update", new JsonArray([.. methods.Select(m => (JsonNode)m)]));
            if (!methods.Contains("emudeck", StringComparer.OrdinalIgnoreCase))
            {
                def.RemoveField("emudeckFn");
            }

            string source = repo.Length > 0 ? $"{repo} (GitHub)"
                : k.GetString("source") == "gitlab" ? $"{repoKey} (GitLab)"
                : k.GetString("source");
            rows.Add(new ScanRow(ScanKind.Known, name, source, repoKey, isTracked, fullPath, "recognized", "", def) { OwnKey = ownKey, InstalledNames = [.. k.GetStringList("installed")] });
        }

        bool IsNameTaken(string n) => o.Tracked.Any(t => string.Equals(t.Name, n, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The program of a known app in Windows' list: its exact name there ("installed"), and the program file that is expected.</summary>
    private string? InstalledAs(JsonObject known)
    {
        IReadOnlyList<string> names = known.GetStringList("installed");
        string[] files = [.. known.GetStringList("exe").Select(e => e[(e.LastIndexOf('\\') + 1)..])];
        return installed.FirstOrDefault(a => names.Contains(a.Name, StringComparer.OrdinalIgnoreCase)
            && files.Contains(Path.GetFileName(a.Exe), StringComparer.OrdinalIgnoreCase))?.Exe;
    }

    // Wintainium itself, so users hear about new Wintainium releases too
    private void ScanSelf()
    {
        if (IsTrackedRepo(SelfRepo) || o.SelfFolder.Length == 0)
        {
            return;
        }

        string exe = Path.Combine(o.SelfFolder, "Wintainium.exe");
        if (!File.Exists(exe))
        {
            return;
        }

        JsonObject def = File.Exists(Path.Combine(o.SelfFolder, DataFolder.InstalledVersionFileName))
            // installed: update by downloading the new Wintainium.exe (checked against its
            // published SHA-256) and running it; it asks you to close Wintainium first
            ? new JsonObject { ["name"] = "Wintainium", ["exe"] = exe, ["source"] = "github", ["repo"] = SelfRepo, ["update"] = new JsonArray("installer", "page"), ["asset"] = "^Wintainium\\.exe$", ["hint"] = InstalledSelfHint }
            : new JsonObject { ["name"] = "Wintainium", ["exe"] = exe, ["source"] = "github", ["repo"] = SelfRepo, ["update"] = new JsonArray("page"), ["hint"] = PortableSelfHint };
        rows.Add(new ScanRow(ScanKind.Known, "Wintainium", $"{SelfRepo} (GitHub)", SelfRepo, false, exe, "this app", "", def));
    }

    // 1. Downloaded files and where they came from
    private void ScanDownloads(CancellationToken cancel)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in o.DownloadRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (string f in Walk.Files(root, 6, cancel).Where(f => DownloadTypes().IsMatch(Path.GetFileName(f))))
            {
                if (!seen.Add(f) || Origin(f) is not (string host, string referrer))
                {
                    continue;
                }

                RepoInfo? info = SourceUrls.Parse(referrer, o.RepoIds);
                if (info is null || info.Repo.Length == 0)
                {
                    RepoInfo? h = SourceUrls.Parse(host, o.RepoIds);
                    if (h is not null && (h.Repo.Length > 0 || info is null))
                    {
                        info = h;
                    }
                }

                if (info is null)
                {
                    // from a website, not a code host: only v0.3.0's console report listed these
                    continue;
                }

                archiveOrigin[f.ToLowerInvariant()] = info;
                string detail = info.Repo.Length > 0 || info.Url.Length > 0 ? "" : "repo not recorded; see the URL in the Zone.Identifier";
                bool tracked = IsTrackedRepo(info.Repo) || IsTrackedUrl(info.Url);
                rows.Add(new ScanRow(ScanKind.Download, Path.GetFileName(f), info.Site, info.Repo, tracked, f, detail, info.Url));
            }
        }
    }

    // 3. Programs in app folders that aren't tracked
    private void ScanApps(CancellationToken cancel)
    {
        foreach (string root in o.AppRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (root.Length == 0 || !Directory.Exists(root))
            {
                continue;
            }

            // one row per app folder: the folders directly under the root, or the root itself for loose programs
            var folders = Walk.Dirs(root).Where(d => !Path.GetFileName(d).Contains(".backup-", StringComparison.OrdinalIgnoreCase)).ToList();
            bool rootIsDownloads = string.Equals(Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar), Path.GetFullPath(o.DownloadsFolder.Length > 0 ? o.DownloadsFolder : "\0none").TrimEnd(Path.DirectorySeparatorChar), StringComparison.OrdinalIgnoreCase);
            foreach (string dir in folders)
            {
                cancel.ThrowIfCancellationRequested();
                if (IsTrackedDir(dir))
                {
                    continue;
                }

                string? main = Programs(dir, 2, cancel).OrderByDescending(f => new FileInfo(f).Length).FirstOrDefault();
                if (main is not null)
                {
                    AddApp(Path.GetFileName(dir), main);
                }
            }

            // loose files in Downloads are downloads (installers, archives), not installed apps
            if (!rootIsDownloads)
            {
                foreach (string e in Programs(root, 0, cancel))
                {
                    // loose programs share a folder (like tools), so only an exact match counts as tracked
                    if (!trackedExes.Contains(Key(e)))
                    {
                        AddApp(Path.GetFileNameWithoutExtension(e), e);
                    }
                }
            }
        }
    }

    private static IEnumerable<string> Programs(string dir, int depth, CancellationToken cancel) =>
        Walk.Files(dir, depth, cancel).Where(f => f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !Noise().IsMatch(Path.GetFileNameWithoutExtension(f)));

    private void AddApp(string name, string exe)
    {
        RepoInfo? info = ResolveOrigin(exe);
        string ver = o.Probe.Probe(exe).ProductVersion;
        rows.Add(new ScanRow(ScanKind.App, name, info?.Site ?? "", info?.Repo ?? "", false, exe, ver.Length > 0 ? $"version {ver}" : "", info?.Url ?? ""));
    }

    // What Windows lists as installed, wherever it is
    private void ScanInstalled()
    {
        foreach (InstalledApp a in installed)
        {
            bool isTracked = o.Tracked.Any(t => string.Equals(t.Name, a.Name, StringComparison.OrdinalIgnoreCase))
                || (a.Source is not null && IsTrackedApp(a.Source.Repo, a.Source.Url, a.Name, a.Exe))
                || (a.Exe.Length > 0 && (trackedExes.Contains(Key(a.Exe)) || IsTrackedDir(Parent(a.Exe))))
                || (a.Exe.Length > 0 && rows.Exists(r => r.Kind == ScanKind.Known && r.Tracked && Key(r.Path) == Key(a.Exe)))
                || a.Name.Equals("Wintainium", StringComparison.OrdinalIgnoreCase);
            rows.Add(new ScanRow(ScanKind.Installed, a.Name, a.Source?.Site ?? "", a.Source?.Repo ?? "", isTracked, a.Exe, a.Version, a.Source?.Url ?? "") { App = a });
        }
    }

    // 4. Mods, texture packs, cheats and patches inside emulators. Returns how many came from a code host and aren't tracked.
    private int ScanMods(CancellationToken cancel)
    {
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int count = 0;
        foreach (string root in o.ModRoots.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            foreach (string box in Walk.AllDirs(root, 7, cancel).Where(IsModBox))
            {
                var expanded = new List<string>();
                foreach (string it in Walk.Dirs(box))
                {
                    string n = Path.GetFileName(it);
                    if (Containers().IsMatch(n))
                    {
                        // Dolphin-style Load\Textures\<game>: the game folders are the mods
                        expanded.AddRange(Walk.Dirs(it));
                    }
                    else if (TitleId().IsMatch(n))
                    {
                        expanded.AddRange(Walk.Dirs(it));
                    }
                    else if (n.Equals("contents", StringComparison.OrdinalIgnoreCase))
                    {
                        expanded.AddRange(Walk.Dirs(it).SelectMany(Walk.Dirs));
                    }
                    else
                    {
                        expanded.Add(it);
                    }
                }

                expanded.AddRange(Walk.Files(box, 0, cancel).Where(f => ModFileTypes().IsMatch(f)));
                foreach (string m in expanded)
                {
                    string name = Path.GetFileName(m);
                    if (seen.Contains(m))
                    {
                        continue;
                    }

                    // the emulated SD card itself
                    if (Path.GetFileName(box).Equals("sdmc", StringComparison.OrdinalIgnoreCase) && SdCardFolders().IsMatch(name))
                    {
                        continue;
                    }

                    seen.Add(m);
                    if (name.Equals("downloadedGraphicPacks", StringComparison.OrdinalIgnoreCase))
                    {
                        rows.Add(new ScanRow(ScanKind.Mod, "Cemu community graphic packs", "Cemu updater", "", true, m, "updated by Cemu itself"));
                        continue;
                    }

                    List<string> files = Directory.Exists(m) ? [.. Walk.Files(m, int.MaxValue, cancel)] : [m];
                    if (files.Count == 0)
                    {
                        continue;
                    }

                    double size = Math.Round(files.Sum(f => new FileInfo(f).Length) / 1048576.0, 1);
                    string src = "";
                    string repo = "";
                    string from = "";
                    foreach (string f in files.Take(25))
                    {
                        if (Origin(f) is not (string host, string referrer))
                        {
                            continue;
                        }

                        RepoInfo? info = SourceUrls.Parse(referrer, o.RepoIds) ?? SourceUrls.Parse(host, o.RepoIds);
                        if (info is null && referrer.Length > 0)
                        {
                            archiveOrigin.TryGetValue(referrer.ToLowerInvariant(), out info);
                        }

                        if (info is not null)
                        {
                            src = info.Site;
                            repo = info.Repo;
                            break;
                        }

                        if (LocalPath().IsMatch(referrer))
                        {
                            from = $"unpacked from {referrer.Split('\\', '/')[^1]}";
                        }
                        else if (Uri.TryCreate(host, UriKind.Absolute, out Uri? hu) && (hu.Scheme == "http" || hu.Scheme == "https"))
                        {
                            src = hu.Host;
                            break;
                        }
                    }

                    string game = Path.GetFileName(Parent(m));
                    string label = TitleId().IsMatch(game) ? $"{name}  [{game}]" : name;
                    bool tracked = IsTrackedRepo(repo);
                    rows.Add(new ScanRow(ScanKind.Mod, label, src, repo, tracked, m, $"{Path.GetFileName(box)}, {size.ToString(System.Globalization.CultureInfo.InvariantCulture)} MB {from}".Trim()));
                    if (!tracked && repo.Length > 0)
                    {
                        count++;
                    }
                }
            }
        }

        return count;
    }

    private static bool IsModBox(string dir)
    {
        string full = dir.Replace('\\', '/');
        return Containers().IsMatch(Path.GetFileName(dir))
            && !ModSkip().IsMatch(full)
            && !Containers().IsMatch(Path.GetFileName(Parent(dir)));
    }

    // The Scan window's checklist (Get-ScanCandidates)
    private (List<ScanCandidate> List, int Hidden) Candidates()
    {
        var list = new List<ScanCandidate>();
        var keys = new Dictionary<string, (CandidateKind Kind, string Name, string Exe)>(StringComparer.Ordinal);
        var ignore = new HashSet<string>(o.ScanIgnore.Select(s => s.ToLowerInvariant()), StringComparer.Ordinal);
        var exeDirs = new List<string>();
        int hidden = 0;
        bool Listed(string exe)
        {
            string dir = Key(Parent(exe));
            return exe.Length > 0 && exeDirs.Exists(d => dir == d || dir.StartsWith(d + "\\", StringComparison.Ordinal) || d.StartsWith(dir + "\\", StringComparison.Ordinal));
        }

        void Add(CandidateKind kind, string name, string from, string exe, JsonObject def, bool selected, string note, string key, InstalledApp? app = null, string link = "")
        {
            if (key.Length > 0 && !keys.TryAdd(key, (kind, name, exe)))
            {
                // a second app with the same page, or a second copy in another folder, gets a row of its own
                if (kind is not (CandidateKind.Linked or CandidateKind.Website or CandidateKind.Unknown) || IsSame(keys[key], name, exe))
                {
                    return;
                }

                key = SecondKey(key, name, exe);
                if (!keys.TryAdd(key, (kind, name, exe)))
                {
                    return;
                }
            }

            if (key.Length > 0 && ignore.Contains(key))
            {
                hidden++;
                return;
            }

            if (exe.Length > 0)
            {
                exeDirs.Add(Key(Parent(exe)));
            }

            list.Add(new ScanCandidate(kind, name, from, exe, def, selected, note, key)
            {
                Version = app?.Version ?? "",
                Publisher = app?.Publisher ?? "",
                Link = link,
                HasSetup = app is not null && kind != CandidateKind.Known,
            });
        }

        static bool IsSame((CandidateKind Kind, string Name, string Exe) first, string name, string exe)
        {
            // without a program there is no telling it apart from an app that was recognized or found
            if (exe.Length == 0 && first.Kind is CandidateKind.Known or CandidateKind.Found)
            {
                return true;
            }

            return MainProgram.Plain(first.Name) == MainProgram.Plain(name)
                && (exe.Length == 0 || first.Exe.Length == 0 || Key(Parent(first.Exe)) == Key(Parent(exe)));
        }

        // 1. recognized apps: complete entries, ticked
        foreach (ScanRow r in rows.Where(r => r.Kind == ScanKind.Known && !r.Tracked))
        {
            string page = (r.Repo.Length > 0 ? r.Repo : r.Name).ToLowerInvariant();
            if (r.OwnKey.Length > 0)
            {
                // downloads and links of the same page still belong to it, and hiding the page hides both
                keys.TryAdd(page, (CandidateKind.Known, r.Name, r.Path));
                if (ignore.Contains(page))
                {
                    hidden++;
                    continue;
                }
            }

            Add(CandidateKind.Known, r.Name, r.Source, r.Path, r.Def!, true, "Recognized app", r.OwnKey.Length > 0 ? r.OwnKey : page);
        }

        // 2. programs whose files came from a code host or itch.io page, ticked
        foreach (ScanRow r in rows.Where(r => r.Kind == ScanKind.App && (r.Repo.Length > 0 || r.Url.Length > 0)))
        {
            if (Listed(r.Path))
            {
                continue;
            }

            if (IsTrackedApp(r.Repo, r.Url, r.Name, r.Path) || rows.Exists(k => k.Kind == ScanKind.Known && k.Tracked && Key(k.Path) == Key(r.Path)))
            {
                continue;
            }

            // another app of a project in the list: the person decides
            bool second = IsTrackedRepo(r.Repo) || IsTrackedUrl(r.Url);
            if (second && ignore.Contains(Id(r)))
            {
                // hidden when it was the only one of its page
                hidden++;
                continue;
            }

            var info = new RepoInfo(r.Source, r.Repo, r.Url);
            string from = r.Repo.Length > 0 ? $"{r.Repo} ({r.Source})" : $"{r.Url} (itch.io)";
            Add(CandidateKind.Found, r.Name, from, r.Path, NewAppDef(r.Name, info, r.Path), !second, second ? "Another app from this page is in your list" : "Its files came from this page", second ? SecondKey(Id(r), r.Name, r.Path) : Id(r));
        }

        // 3. installed apps that recorded a project page themselves, or that were downloaded from one.
        //    Never ticked: the person looks at the page first.
        ScanRow[] apps = [.. rows.Where(r => r.Kind == ScanKind.Installed && !r.Tracked && !Listed(r.Path) && !IsRecognized(r)).OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)];
        var shown = new HashSet<ScanRow>();
        foreach (ScanRow r in apps.Where(r => r.Repo.Length > 0 || r.Url.Length > 0))
        {
            shown.Add(r);
            bool second = IsTrackedRepo(r.Repo) || IsTrackedUrl(r.Url);
            if (second && ignore.Contains(Id(r)))
            {
                hidden++;
                continue;
            }

            Add(CandidateKind.Linked, r.Name, "Link found in the app", r.Path, [], false, "", second ? SecondKey(Id(r), r.Name, r.Path) : Id(r), r.App, PageOf(r));
        }

        foreach (ScanRow d in rows.Where(r => r.Kind == ScanKind.Download && !r.Tracked && r.Repo.Length > 0 && !NotWindows().IsMatch(r.Name)))
        {
            string name = MainProgram.Plain(d.Repo.Split('/')[^1]);
            if (apps.FirstOrDefault(a => !shown.Contains(a) && MainProgram.Plain(a.Name) == name) is ScanRow r)
            {
                shown.Add(r);
                Add(CandidateKind.Linked, r.Name, $"You downloaded {d.Name} from this page", r.Path, [], false, "", Id(d), r.App, PageOf(d));
            }
        }

        // 4. downloads from a code host with no installed program found: needs Locate.
        //    Files for phones, Linux or macOS (an .apk synced from a handheld, say) are left out.
        foreach (ScanRow r in rows.Where(r => r.Kind == ScanKind.Download && !r.Tracked && (r.Repo.Length > 0 || r.Url.Length > 0) && !NotWindows().IsMatch(r.Name)))
        {
            string key = (r.Repo.Length > 0 ? r.Repo : r.Url).ToLowerInvariant();
            string shortName = r.Repo.Length > 0 ? r.Repo.Split('/')[^1] : r.Url.TrimEnd('/').Split('/')[^1];
            var info = new RepoInfo(r.Source, r.Repo, r.Url);
            string from = r.Repo.Length > 0 ? $"{r.Repo} ({r.Source})" : $"{r.Url} (itch.io)";
            Add(CandidateKind.Download, shortName, from, "", NewAppDef(shortName, info, ""), false, $"Downloaded {r.Name}; click Locate to pick the installed .exe", key);
        }

        // 5. everything else, so nothing is left out without a word
        foreach (ScanRow r in apps.Where(r => !shown.Contains(r) && !Listed(r.Path)))
        {
            string page = r.App!.Page;
            CandidateKind kind = page.Length > 0 ? CandidateKind.Website : CandidateKind.Unknown;
            Add(kind, r.Name, page.Length > 0 ? "Link found in the app" : "", r.Path, [], false, "", "app:" + MainProgram.Plain(r.Name), r.App, page);
        }

        foreach (ScanRow r in rows.Where(r => r.Kind == ScanKind.App && r.Repo.Length == 0 && r.Url.Length == 0 && !Listed(r.Path)))
        {
            Add(CandidateKind.Unknown, r.Name, "", r.Path, [], false, r.Detail, "app:" + MainProgram.Plain(r.Name));
        }

        return (list, hidden);
    }

    /// <summary>Windows' entry of an app that was recognized already, when it doesn't say where its program is.</summary>
    private bool IsRecognized(ScanRow r) =>
        r.Path.Length == 0 && rows.Exists(k => k.Kind == ScanKind.Known && k.InstalledNames.Contains(r.Name, StringComparer.OrdinalIgnoreCase));

    /// <summary>For another app of a page, so hiding it never hides the first one.</summary>
    private static string SecondKey(string key, string name, string exe) => $"{key}|{MainProgram.Plain(name)}|{Key(Parent(exe))}";

    private static string Id(ScanRow r) => (r.Repo.Length > 0 ? r.Repo : r.Url).ToLowerInvariant();

    private static string PageOf(ScanRow r) => r.Repo.Length > 0 ? $"https://{r.Source}/{r.Repo}" : r.Url;

    /// <summary>For tests of the checklist rules: builds candidates from given rows.</summary>
    internal (List<ScanCandidate> List, int Hidden) CandidatesFrom(IEnumerable<ScanRow> given)
    {
        rows.Clear();
        rows.AddRange(given);
        return Candidates();
    }

    /// <summary>"kite (1)": a file downloaded twice.</summary>
    [GeneratedRegex(@"\s*\(\d+\)$")]
    private static partial Regex CopyNumber();

    /// <summary>"kite-x64", "kite_win64", "kite-windows-amd64".</summary>
    [GeneratedRegex(@"([\s_.-]+(x64|x86|x86[_-]64|amd64|arm64|win|win32|win64|windows|32-?bit|64-?bit|portable))+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Platform();

    /// <summary>The version in a file name, with what follows it: "kite_1.3", "kite-v13", "kite-1.3-win64".</summary>
    [GeneratedRegex(@"[\s_.-]+v?\d+([._-]\d+)*([\s_.-].*)?$|(?<=[a-z])v?\d+(\.\d+)+.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileVersion();

    [GeneratedRegex(@"/repos/([^/]+/[^/]+)/releases", RegexOptions.IgnoreCase)]
    private static partial Regex ReposApi();

    [GeneratedRegex(@"/projects/([^/]+)/releases", RegexOptions.IgnoreCase)]
    private static partial Regex ProjectsApi();

    [GeneratedRegex(@"\.(zip|7z|rar|exe|msi|apk|appimage|tar|gz|xz|jar|nsp|bat)$", RegexOptions.IgnoreCase)]
    private static partial Regex DownloadTypes();

    /// <summary>Downloads that can't be a Windows program.</summary>
    [GeneratedRegex(@"\.(apk|aab|ipa|appimage|dmg|pkg|deb|rpm|flatpak|snap|nsp|xci|nro)$|[-_.](android|linux|macos|mac|osx|darwin|ios)([-_.]|$)", RegexOptions.IgnoreCase)]
    private static partial Regex NotWindows();

    [GeneratedRegex(@"unins|uninstall|crash|report|updater?$|update$|vc_?redist|dxsetup|QtWebEngine|setup|installer|helper|elevate|createdump|\.backup-", RegexOptions.IgnoreCase)]
    private static partial Regex Noise();

    [GeneratedRegex("^(load|mods|graphicPacks|GraphicMods|textures|cheats|patches|ResourcePacks|sdmc)$", RegexOptions.IgnoreCase)]
    private static partial Regex Containers();

    /// <summary>Not your mods: shader packs, backups, EmuDeck's configs, game libraries, and what emulators ship (Dolphin's Sys, resources, shaders).</summary>
    [GeneratedRegex("/(reshade-shaders|\\.backup-[^/]+|backend/configs|Mods & Texture Packs)/|/(roms|saves)/|/(Sys|resources|shaders(_[a-z]+)?)/", RegexOptions.IgnoreCase)]
    private static partial Regex ModSkip();

    [GeneratedRegex("^[0-9a-f]{16}$", RegexOptions.IgnoreCase)]
    private static partial Regex TitleId();

    [GeneratedRegex(@"\.(pnach|cht|ips|bps|ups|patch|yml|yaml|zip)$", RegexOptions.IgnoreCase)]
    private static partial Regex ModFileTypes();

    [GeneratedRegex("^(Nintendo 3DS|Nintendo|atmosphere|switch)$", RegexOptions.IgnoreCase)]
    private static partial Regex SdCardFolders();

    [GeneratedRegex(@"^[A-Za-z]:\\")]
    private static partial Regex LocalPath();
}
