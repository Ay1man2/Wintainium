using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>Where a pasted link points: the fields a new entry starts with (A-01).</summary>
public sealed record AddSource(string Source, string Repo, string Url, string Api, string ShortName)
{
    /// <summary>The project's page, to show and to open.</summary>
    public string Page => Source switch
    {
        "github" => $"https://github.com/{Repo}",
        "gitlab" => "https://gitlab.com/" + Uri.UnescapeDataString(Api.Replace("https://gitlab.com/api/v4/projects/", "", StringComparison.Ordinal).Split('/')[0]),
        "gitea" => Api.Replace("/api/v1/repos/", "/", StringComparison.Ordinal).Replace("/releases/latest", "", StringComparison.Ordinal),
        _ => Url,
    };

    /// <summary>The tag the new entry will have for where its releases come from (X-40).</summary>
    public AppTag SourceTag => AppTags.SourceOf(Source, Api, Url);

    /// <summary>A rolling release to follow; "" for the newest. Only known apps (Get apps) set this and the rest.</summary>
    public string Tag { get; init; } = "";

    public int? GraceDays { get; init; }

    /// <summary>Where the file is when the release doesn't hold it, with {version}.</summary>
    public string DownloadUrl { get; init; } = "";

    /// <summary>From the built-in list, so there is no Edit to point to when its lookup fails.</summary>
    public bool Known { get; init; }
}

/// <summary>
/// Add app: track an app from a release link, installing it first when asked (Add-App of v0.3.0).
/// First <see cref="PlanAsync"/> works out the defaults, then <see cref="CarryOutAsync"/> does what the plan says.
/// </summary>
public sealed partial class AddApp
{
    /// <summary>Only files that could be a Windows build are offered when installing (A-06).</summary>
    public const string WindowsFiles = @"(?i)^(?!.*(linux|appimage|macos|darwin|android|\.sha256|\.zsync)).*\.(zip|7z|exe|msi)$";

    private readonly InstallContext ctx;
    private readonly Updater updater;
    private readonly AppList list;
    private readonly string installRoot;
    private readonly Func<AppEntry, CancellationToken, Task<ReleaseInfo?>> latestRelease;

    /// <summary>What "install it now" put on disk, so a cancelled or failed add can take it away again.</summary>
    private Installed? installed;

    private sealed record Installed(string Dir, string? TopCreated, IReadOnlyList<string> Files, string Download, IReadOnlySet<string> FoldersBefore);

    public AddApp(InstallContext ctx, Updater updater, AppList list, string installRoot, Func<AppEntry, CancellationToken, Task<ReleaseInfo?>> latestRelease)
    {
        this.ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        this.updater = updater ?? throw new ArgumentNullException(nameof(updater));
        this.list = list ?? throw new ArgumentNullException(nameof(list));
        this.installRoot = installRoot ?? throw new ArgumentNullException(nameof(installRoot));
        this.latestRelease = latestRelease ?? throw new ArgumentNullException(nameof(latestRelease));
    }

    /// <summary>
    /// GitHub (a link or owner/repo), an itch.io game page, a gitlab.com project, or any other host as
    /// Gitea/Forgejo. Null when the text isn't a link to a repository. User names and passwords in the
    /// link are dropped (X-05), and so is anything from a ? or # on.
    /// </summary>
    public static AddSource? ParseSource(string? text)
    {
        string src = Links.StripUserInfo((text ?? "").Trim());
        // a link from the address bar can end in ?tab=... or #readme
        int extra = src.IndexOfAny(['?', '#']);
        if (extra >= 0)
        {
            src = src[..extra];
        }

        Match m = GitHubLink().Match(src);
        if (!m.Success)
        {
            m = OwnerRepo().Match(src);
        }

        if (m.Success)
        {
            return new AddSource("github", $"{m.Groups[1].Value}/{m.Groups[2].Value}", "", "", m.Groups[2].Value);
        }

        m = ItchLink().Match(src);
        if (m.Success)
        {
            return new AddSource("itch", "", $"https://{m.Groups[1].Value}.itch.io/{m.Groups[2].Value}", "", m.Groups[2].Value);
        }

        m = GitLabLink().Match(src);
        if (m.Success)
        {
            string path = m.Groups[1].Value;
            return new AddSource("gitlab", "", "", $"https://gitlab.com/api/v4/projects/{Uri.EscapeDataString(path)}/releases/permalink/latest", path.Split('/')[^1]);
        }

        m = GiteaLink().Match(src);
        if (m.Success)
        {
            return new AddSource("gitea", "", "", $"https://{m.Groups[1].Value}/api/v1/repos/{m.Groups[2].Value}/{m.Groups[3].Value}/releases/latest", m.Groups[3].Value);
        }

        return null;
    }

    /// <summary>
    /// The file name pattern saved as "asset", so the next release's file is found: the downloaded
    /// name with its version number wildcarded (A-09).
    /// </summary>
    public static string AssetPattern(string fileName, string tag) => FileRules.Plain(fileName, tag);

    /// <summary>
    /// The link worth offering from the clipboard or a drop: the first line, when it is a web address
    /// Add app can track. Null for anything else. Nothing is looked up.
    /// </summary>
    public static string? LinkIn(string? text)
    {
        string line = (text ?? "").Trim().Split('\n', 2)[0].Trim();
        if (line.Length > 500 || !line.StartsWith("http", StringComparison.OrdinalIgnoreCase)
            || !Uri.TryCreate(line, UriKind.Absolute, out Uri? u) || (u.Scheme != Uri.UriSchemeHttps && u.Scheme != Uri.UriSchemeHttp))
        {
            return null;
        }

        return ParseSource(line) is null ? null : Links.StripUserInfo(line);
    }

    /// <summary>
    /// Works out the defaults for a link: looks its release up and fills every answer in. Nothing is
    /// downloaded or saved. An itch.io page isn't looked up: it always needs the program you installed.
    /// </summary>
    public async Task<AddPlan> PlanAsync(AddSource source, bool prerelease = false, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        return new AddPlan(source, installRoot, await LookUpAsync(source, prerelease, cancel).ConfigureAwait(false)) { Windows = new(() => ctx.Installed?.Apps() ?? []) };
    }

    /// <summary>A plan for a known app, with what is known about its file and program.</summary>
    internal AddPlan Plan(AddSource source, AddRelease release, string asset, IReadOnlyList<string> programs, IReadOnlyList<UsualPlace> places, AppEntry? replaces = null) =>
        new(source, installRoot, release) { Asset = asset, Programs = programs, Places = places, Replaces = replaces };

    /// <summary>Looks the release up. A failure is logged and explained in the result; only a cancel throws.</summary>
    public async Task<AddRelease> LookUpAsync(AddSource source, bool prerelease, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (source.Source == "itch")
        {
            return new AddRelease(false, null, "");
        }

        string why;
        try
        {
            ReleaseInfo? r = await latestRelease(NewEntry(source, source.ShortName, prerelease), cancel).ConfigureAwait(false);
            if (r is not null)
            {
                if (source.DownloadUrl.Length > 0 && r.Tag.Length > 0)
                {
                    r = r with { Assets = [.. r.Assets, AssetPicker.FromTemplate(source.DownloadUrl, r.Tag)] };
                }

                return new AddRelease(prerelease, r, "");
            }

            why = "no release was found.";
        }
        catch (Exception ex) when (ex is LookupException or HttpRequestException or IOException or System.Text.Json.JsonException or InvalidOperationException
                                   || (ex is OperationCanceledException && !cancel.IsCancellationRequested))
        {
            why = Explain(ex, NewEntry(source, source.ShortName, prerelease), source.Known);
        }

        cancel.ThrowIfCancellationRequested();
        ctx.Log.Write($"  Could not read the releases: {why}", LogColor.Red);
        return new AddRelease(prerelease, null, $"Could not read the releases: {why}");
    }

    internal static string Explain(Exception ex, AppEntry app, bool known)
    {
        if (ex is LookupException { Status: System.Net.HttpStatusCode.NotFound })
        {
            return app.Source == "github" && !app.Prerelease && !known
                ? "there is no release at that link (404). If the project only has pre-releases, choose Edit and select Include pre-releases."
                : "there is no release at that link (404).";
        }

        if (ex is LookupException { Unreachable: true })
        {
            return $"{ReleaseSources.SiteName(app)} can't be reached. Check your internet connection, then try again.";
        }

        return LookupStatus.For(ex, app) switch
        {
            Statuses.TokenRejected => $"GitHub rejected the saved token (expired or deleted). {LookupNotes.TokenHint}",
            Statuses.RateLimited => $"GitHub's hourly lookup limit was reached. It resets within the hour. {LookupNotes.LimitHint}",
            _ => ex.Message,
        };
    }

    /// <summary>What the list already has for this plan (same name or same project), or null.</summary>
    public string? AlreadyListed(AddPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return AlreadyListed(plan.Source, plan.AppName);
    }

    internal string? AlreadyListed(AddSource s, string name)
    {
        return (list.Find(name) ?? list.Entries.FirstOrDefault(e =>
            (s.Repo.Length > 0 && s.Repo.Equals(e.Repo, StringComparison.OrdinalIgnoreCase))
            || (s.Url.Length > 0 && s.Url.Equals(e.Url, StringComparison.OrdinalIgnoreCase))
            || (s.Api.Length > 0 && s.Api.Equals(e.Api, StringComparison.OrdinalIgnoreCase))))?.Name;
    }

    /// <summary>The name of the program picked as already installed, or "" (X-61). Reads the file, so not for the window's thread.</summary>
    public string ProgramNameOf(AddPlan plan)
    {
        ArgumentNullException.ThrowIfNull(plan);
        return plan.AlreadyInstalled && plan.InstalledAt.Length > 0 && !plan.IsFolder ? NameIn(plan.InstalledAt, plan) : "";
    }

    private string NameIn(string exe, AddPlan plan)
    {
        string path = AppEntry.Expand(exe);
        return ProgramName.From(path, ctx.Probe.Probe(path), plan.Source.ShortName);
    }

    /// <summary>
    /// Does what the plan says, then saves the new entry. Returns the entry, or null when nothing was
    /// added; whatever it had installed is then taken away again (X-16).
    /// </summary>
    public async Task<AppEntry?> CarryOutAsync(AddPlan plan, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        ILog log = ctx.Log;
        log.Write("");
        if (plan.Missing() is string missing)
        {
            log.Write($"  {missing}", LogColor.Yellow);
            return null;
        }

        installed = null;
        plan.ProgramName = ProgramNameOf(plan);
        AppEntry def = NewEntry(plan.Source, plan.AppName, plan.Prerelease);
        def.Tags = plan.Tags;
        bool itch = plan.Source.Source == "itch";
        try
        {
            bool ok = true;
            if (itch)
            {
                def.Exe = plan.InstalledAt;
                def.Update = ["page"];
            }
            else if (!plan.AlreadyInstalled)
            {
                ok = await InstallNowAsync(def, plan, cancel).ConfigureAwait(false);
            }
            else if (plan.IsFolder)
            {
                ok = TrackFolder(def, plan);
            }
            else
            {
                def.Exe = plan.InstalledAt;
                // without a clear new .exe it only downloads
                def.Update = [plan.NewProgram() is null ? "download" : ExeInstaller.Method, "page"];
                SaveName(def, plan);
            }

            if (!ok)
            {
                RemoveInstalled();
                return null;
            }

            cancel.ThrowIfCancellationRequested();
            if (!plan.AlreadyInstalled && plan.Name.Trim().Length == 0 && def.InstalledTag.Length == 0
                && NameIn(def.Launch.Length > 0 ? def.Launch : def.Exe, plan) is { Length: > 0 } own && !list.Contains(own))
            {
                // only known now that the program is here; a name another app in the list has isn't taken
                def.Name = own;
            }

            if (plan.Replaces is AppEntry entry)
            {
                SaveInstalled(entry, def);
            }
            else
            {
                Save(def);
            }
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            log.Write("  Cancelled.");
            RemoveInstalled();
            return null;
        }
        catch
        {
            RemoveInstalled();
            throw;
        }

        installed = null;
        if (plan.Replaces is not null)
        {
            log.Write($"  Installed {plan.Replaces.Name}.", LogColor.Green);
            return plan.Replaces;
        }

        log.Write(
            itch ? $"  Added {def.Name}. Updates open its itch.io page." : $"  Added {def.Name}. To change how it updates, right-click it and choose Edit.",
            LogColor.Green);
        return def;
    }

    internal static AppEntry NewEntry(AddSource src, string name, bool prerelease)
    {
        var def = new AppEntry { Name = name };
        def.Source = src.Source;
        if (src.Repo.Length > 0)
        {
            def.Repo = src.Repo;
        }

        if (src.Url.Length > 0)
        {
            def.Url = src.Url;
        }

        if (src.Api.Length > 0)
        {
            def.Api = src.Api;
        }

        if (src.Tag.Length > 0)
        {
            def.Tag = src.Tag;
        }

        if (prerelease)
        {
            def.Prerelease = true;
        }

        if (src.GraceDays is int days)
        {
            def.Json.SetField("graceDays", days);
        }

        if (src.DownloadUrl.Length > 0)
        {
            def.DownloadUrl = src.DownloadUrl;
        }

        return def;
    }

    /// <summary>Keeps the answer about the file's name when it was asked; otherwise the first update asks (X-63).</summary>
    private static void SaveName(AppEntry def, AddPlan plan)
    {
        if (plan.RenameFile is bool rename && plan.NameQuestion() is not null)
        {
            def.RenameFile = rename;
        }
    }

    /// <summary>A-05: an installed mod or data pack, tracked by release.</summary>
    private bool TrackFolder(AppEntry def, AddPlan plan)
    {
        string folder = AppEntry.Expand(plan.InstalledAt);
        List<string> all = AllFiles(folder);
        if (all.Count == 0)
        {
            ctx.Log.Write("  That folder is empty, so I am not adding it.", LogColor.Red);
            return false;
        }

        def.Exe = FirstIps(all) ?? all[0];
        def.InstallDir = plan.InstalledAt;
        def.InstalledTag = plan.FolderIsLatest ? plan.Release.Latest!.Tag : "unknown";
        def.Update = ["zip", "page"];
        return true;
    }

    /// <summary>A-06 to A-09: downloads the latest release into a folder and works out what to track.</summary>
    private async Task<bool> InstallNowAsync(AppEntry def, AddPlan plan, CancellationToken cancel)
    {
        ILog log = ctx.Log;
        IUserPrompts ask = ctx.Prompts;
        ReleaseInfo latest = plan.Release.Latest!;
        ReleaseAsset chosen = plan.File!;
        log.Write($"  Latest release: {latest.Tag}", LogColor.Cyan);
        string dir = Path.TrimEndingDirectorySeparator(Path.GetFullPath(AppEntry.Expand(plan.Folder)));
        if (!plan.IsSetup && Directory.Exists(dir) && Directory.EnumerateFileSystemEntries(dir).Any()
            && !ask.Confirm($"{dir} already has files in it. Install into it anyway?"))
        {
            log.Write("  Cancelled.");
            return false;
        }

        var pickEntry = new AppEntry { Name = def.Name, Asset = "^" + Regex.Escape(chosen.Name) + "$" };
        if (def.Source == "github")
        {
            // so the release can be looked up again when a file was replaced meanwhile (X-29)
            pickEntry.Source = def.Source;
            pickEntry.Repo = def.Repo;
            pickEntry.Prerelease = def.Prerelease;
            if (def.Tag.Length > 0)
            {
                pickEntry.Tag = def.Tag;
            }
        }

        var pick = new AppRow
        {
            Entry = pickEntry,
            Status = "",
            Installed = "",
            Latest = latest.Tag,
            LatestTag = latest.Tag,
            Released = "",
            Methods = ["zip"],
            Page = latest.Page,
            Exe = "",
            // the chosen file, and the others for its checksum
            Assets = [chosen, .. latest.Assets.Where(a => !a.Name.Equals(chosen.Name, StringComparison.OrdinalIgnoreCase))],
        };
        string? file;
        try
        {
            file = await updater.GetAssetFileAsync(pick, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            // cancelled between saving and checking the file
            if (DownloadPaths.GetSafe(ctx.DownloadDir, chosen.Name) is string partial)
            {
                Downloader.TryDelete(partial);
            }

            throw;
        }

        if (file is null)
        {
            return false;
        }

        if (cancel.IsCancellationRequested)
        {
            Downloader.TryDelete(file);
            cancel.ThrowIfCancellationRequested();
        }

        bool setup = plan.IsSetup;
        if (!setup && plan.CanBeEither && plan.RunSetup is null && SetupFiles.ByName(chosen.Name) is null && SetupFiles.HasMarker(file))
        {
            int? what = ask.Choose(
                $"{chosen.Name} looks like a setup program. What is it?",
                ["A setup: run it, then pick the app it installed", "The app itself: keep it in the install folder"],
                enterPicks: 0);
            if (what is null)
            {
                Downloader.TryDelete(file);
                log.Write("  Cancelled.");
                return false;
            }

            setup = what == 0;
        }

        if (setup)
        {
            return RunSetup(def, plan, file);
        }

        // only files this add creates are taken away again; files already in the folder stay
        bool createdDir = !Directory.Exists(dir);
        var before = new HashSet<string>(createdDir ? [] : Directory.GetFiles(dir, "*", SearchOption.AllDirectories), StringComparer.OrdinalIgnoreCase);
        var foldersBefore = new HashSet<string>(createdDir ? [] : Directory.GetDirectories(dir, "*", SearchOption.AllDirectories), StringComparer.OrdinalIgnoreCase);
        // the highest folder this add creates, so parents it made are tidied up too
        string? topCreated = null;
        for (string? d = Path.GetFullPath(dir); d is not null && !Directory.Exists(d); d = Path.GetDirectoryName(d))
        {
            topCreated = d;
        }

        // noted before each file is written, so an install that fails part-way is taken away too
        var added = new List<string>();
        installed = new Installed(dir, topCreated, added, file, foldersBefore);
        void Writing(string f)
        {
            if (!before.Contains(f))
            {
                added.Add(f);
            }
        }

        string method;
        if (Archives.CanUnpack(file, ctx.SevenZip))
        {
            await Archives.ExpandAsync(file, dir, ctx, writing: Writing, cancel: cancel).ConfigureAwait(false);
            method = "zip";
        }
        else
        {
            Directory.CreateDirectory(dir);
            string copy = Path.Combine(dir, Path.GetFileName(file));
            Writing(copy);
            File.Copy(file, copy, overwrite: true);
            // an entry of the list goes on updating the way it did (X-62)
            bool replaces = copy.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                && plan.Replaces?.Update.Contains(ExeInstaller.Method, StringComparer.OrdinalIgnoreCase) != false;
            method = replaces ? ExeInstaller.Method : "download";
            SaveName(def, plan);
        }

        log.Write($"  Installed into {dir}", LogColor.Green);

        // choose the file whose date/version tells us what is installed
        List<string> cands = Programs(dir);
        bool isData = false;
        if (cands.Count == 0)
        {
            List<string> all = AllFiles(dir);
            if (all.Count == 0)
            {
                log.Write("  Nothing was unpacked, so I am not adding it.", LogColor.Red);
                return false;
            }

            if (plan.PackWithoutProgram)
            {
                // nothing to read a version from: remember the release instead, and one of its
                // files so a missing install still shows up
                isData = true;
                cands = [FirstIps(all) ?? all[0]];
            }
            else
            {
                cands = [.. Directory.GetFiles(dir).Order(StringComparer.OrdinalIgnoreCase)];
                if (cands.Count == 0)
                {
                    log.Write("  No program file at the top of that folder, so I am not adding it.", LogColor.Red);
                    return false;
                }
            }
        }

        string main = cands[0];
        if (cands.Count > 1)
        {
            string? guess = plan.AskMainProgram ? null : MainProgram.Named(cands, plan.Programs) ?? MainProgram.Guess(cands, plan.AppName, plan.Source.ShortName);
            if (guess is null)
            {
                int? n = ask.Choose("Which file is the main program?", [.. cands.Select(c => Path.GetRelativePath(dir, c))], enterPicks: 0);
                if (n is null)
                {
                    log.Write("  Cancelled.");
                    return false;
                }

                guess = cands[n.Value];
            }

            main = guess;
            log.Write($"  Main program: {Path.GetRelativePath(dir, main)}");
        }

        def.Exe = main;
        await ctx.Delay(TimeSpan.FromSeconds(2), cancel).ConfigureAwait(false);
        if (!File.Exists(main))
        {
            // GitHub's SHA-256 is of the downloaded file, so it only fits when that file is the program itself
            string name = Path.GetFileName(main);
            ReleaseAsset? asset = name == Path.GetFileName(file) ? latest.Assets.FirstOrDefault(a => a.Name == name) : null;
            await QuarantineHelp.ShowAsync(
                latest.Assets,
                name,
                ctx,
                updater.Downloader,
                asset?.Digest ?? "",
                asset is null ? null : c => updater.CurrentDigestAsync(pickEntry, asset, c),
                cancel).ConfigureAwait(false);
            log.Write($"  Not adding {def.Name}.", LogColor.Red);
            return false;
        }

        def.Asset = plan.Asset.Length > 0 ? plan.Asset : AssetPattern(Path.GetFileName(file), latest.Tag);
        def.Update = [method, "page"];
        if (isData)
        {
            def.InstallDir = dir;
            def.InstalledTag = latest.Tag;
            log.Write($"  Tracking it by release: {latest.Tag} is installed. Wintainium flags the next one.", LogColor.Cyan);
        }

        InstalledRelease.Write(def, latest.Tag, latest.Date, ctx.Probe.Probe(def.ExpandedExe));

        return true;
    }

    /// <summary>
    /// X-36: runs a setup file, waits for it, and asks which program it installed. The setup file is
    /// never tracked itself. Once it was started nothing is taken away again: the setup did the installing.
    /// </summary>
    private bool RunSetup(AppEntry def, AddPlan plan, string file)
    {
        ILog log = ctx.Log;
        IReadOnlyList<InstalledProgram> before = ctx.Installed?.List() ?? [];
        Dictionary<string, ExeInfo> programsBefore = plan.Places.SelectMany(p => new[] { p.Program, p.Exe })
            .Concat(before.Select(p => InstalledFinder.ProgramIn(p.Program)))
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToDictionary(p => p, ctx.Probe.Probe, StringComparer.OrdinalIgnoreCase);
        log.Write($"  Starting {Path.GetFileName(file)}. Finish its setup.", LogColor.Cyan);
        Task? ended = ctx.Shell.TryStartSetup(file, Path.GetDirectoryName(file) ?? "", log);
        if (ended is null)
        {
            Downloader.TryDelete(file);
            return false;
        }

        string? Check(string path) =>
            EntryEdits.CheckExe(path)
            ?? (Path.GetFileName(path.Trim().Trim('"')).Equals(Path.GetFileName(file), StringComparison.OrdinalIgnoreCase)
                ? "That is the setup file. Pick the app it installed." : null);

        FoundPrograms Find()
        {
            return plan.Places.Select(p => p.Program).FirstOrDefault(File.Exists) is string usual
                ? new FoundPrograms([usual], 0) { Sure = true }
                : InstalledFinder.Find(before, ctx.Installed?.List() ?? [], [plan.AppName, plan.Source.ShortName], EntryEdits.BroadFolders());
        }

        string? exe = ctx.Prompts.PickInstalled(new InstalledQuestion(plan.AppName, ended, Find, Check)
        {
            Step = plan.Step,
            Arrival = plan.Places.Count > 0 ? new ArrivalWatch([.. plan.Places.Select(p => p.Program)]) : null,
        });
        if (exe is null || Check(exe) is not null)
        {
            log.Write(
                plan.Places.Count > 0 ? $"  Skipped {def.Name}. If its setup finished, Scan can add it."
                    : $"  Not adding {def.Name}. If its setup finished, add it again: choose Edit, then I already have it.",
                LogColor.Yellow);
            return false;
        }

        def.Exe = Path.GetFullPath(exe.Trim().Trim('"'));
        if (plan.Places.FirstOrDefault(p => p.Program != p.Exe && p.Program.Equals(def.Exe, StringComparison.OrdinalIgnoreCase)) is UsualPlace place && File.Exists(place.Exe))
        {
            def.Launch = def.Exe;
            def.Exe = place.Exe;
        }

        def.Asset = plan.Asset.Length > 0 ? plan.Asset : AssetPattern(Path.GetFileName(file), plan.Release.Latest!.Tag);
        def.Update = ["installer", "page"];
        ExeInfo now = ctx.Probe.Probe(def.Exe);
        if (programsBefore.TryGetValue(def.Exe, out ExeInfo? old) ? now != old : SetupWroteEntry(def.Exe, before))
        {
            InstalledRelease.Write(def, plan.Release.Latest!.Tag, plan.Release.Latest.Date, now);
        }

        log.Write($"  Main program: {def.Exe}");
        return true;
    }

    /// <summary>
    /// Whether Windows lists this program since the setup ran, or lists it anew. A setup that was cancelled leaves an
    /// older program in place, and that one isn't the release just downloaded (X-71).
    /// </summary>
    private bool SetupWroteEntry(string exe, IReadOnlyList<InstalledProgram> before) =>
        (ctx.Installed?.List() ?? []).Except(before).Any(p =>
            EntryEdits.SamePath(InstalledFinder.ProgramIn(p.Program), exe)
            || (p.Folder.Length > 0 && EntryEdits.SamePath(AppEntry.Expand(p.Folder.Trim().Trim('"')), Path.GetDirectoryName(exe) ?? "")));

    /// <summary>What an install decides. Everything else about an entry stays: its name, page, tags and so on.</summary>
    private static readonly string[] InstallFields = ["exe", "asset", "update", "installDir", "installedTag", InstalledRelease.Field, "launch"];

    /// <summary>Points an entry of the list at the program just installed for it; when saving fails it is as before.</summary>
    private void SaveInstalled(AppEntry entry, AppEntry def)
    {
        var before = new AppEntry((System.Text.Json.Nodes.JsonObject)entry.Json.DeepClone());
        Copy(def);
        try
        {
            list.Save();
        }
        catch
        {
            Copy(before);
            throw;
        }

        void Copy(AppEntry from)
        {
            foreach (string field in InstallFields)
            {
                if (from.Json.GetField(field) is System.Text.Json.Nodes.JsonNode value)
                {
                    entry.Json.SetField(field, value.DeepClone());
                }
                else
                {
                    entry.Json.RemoveField(field);
                }
            }
        }
    }

    /// <summary>Adds and saves; when saving fails the entry is taken out again, so a retry doesn't add it twice.</summary>
    private void Save(AppEntry def)
    {
        list.Add(def);
        try
        {
            list.Save();
        }
        catch
        {
            list.RemoveEntry(def);
            throw;
        }
    }

    /// <summary>
    /// A cancelled or failed add takes away what it installed: the files it unpacked or copied (never
    /// files that were already there), folders it made that are left empty, and the download.
    /// </summary>
    private void RemoveInstalled()
    {
        if (installed is not { } done)
        {
            return;
        }

        installed = null;
        int removed = 0;
        foreach (string f in done.Files.Append(done.Download))
        {
            try
            {
                if (File.Exists(f))
                {
                    File.Delete(f);
                    removed += f == done.Download ? 0 : 1;
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                ctx.Log.Write($"  Could not remove {f}: {ex.Message}", LogColor.Yellow);
            }
        }

        try
        {
            if (Directory.Exists(done.Dir))
            {
                foreach (string sub in Directory.GetDirectories(done.Dir, "*", SearchOption.AllDirectories).OrderByDescending(d => d.Length))
                {
                    if (!done.FoldersBefore.Contains(sub) && !Directory.EnumerateFileSystemEntries(sub).Any())
                    {
                        Directory.Delete(sub);
                    }
                }

                if (done.TopCreated is not null)
                {
                    for (string? d = Path.GetFullPath(done.Dir); d is not null && Directory.Exists(d) && !Directory.EnumerateFileSystemEntries(d).Any(); d = Path.GetDirectoryName(d))
                    {
                        Directory.Delete(d);
                        if (string.Equals(d, done.TopCreated, StringComparison.OrdinalIgnoreCase))
                        {
                            break;
                        }
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ctx.Log.Write($"  Could not tidy up {done.Dir}: {ex.Message}", LogColor.Yellow);
        }

        if (removed > 0)
        {
            ctx.Log.Write($"  Removed the {removed} file(s) it had installed.", LogColor.DarkGray);
        }
    }

    private static string? FirstIps(List<string> files) =>
        files.FirstOrDefault(f => Path.GetExtension(f).Equals(".ips", StringComparison.OrdinalIgnoreCase));

    /// <summary>Every file below the folder, sorted by full path (Get-ChildItem -Recurse | Sort-Object FullName).</summary>
    private static List<string> AllFiles(string dir) =>
        [.. Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>The .exe files below the folder: a folder's own files first, then each subfolder in name order.</summary>
    private static List<string> Programs(string dir)
    {
        var found = new List<string>();
        found.AddRange(Directory.GetFiles(dir, "*.exe").Order(StringComparer.OrdinalIgnoreCase));
        foreach (string sub in Directory.GetDirectories(dir).Order(StringComparer.OrdinalIgnoreCase))
        {
            found.AddRange(Programs(sub));
        }

        return found;
    }

    [GeneratedRegex(@"github\.com/([\w.-]+)/([\w.-]+?)(?:\.git)?(?:/.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GitHubLink();

    [GeneratedRegex(@"^([\w.-]+)/([\w.-]+)$", RegexOptions.IgnoreCase)]
    private static partial Regex OwnerRepo();

    [GeneratedRegex(@"^https?://([\w-]+)\.itch\.io/([\w-]+)", RegexOptions.IgnoreCase)]
    private static partial Regex ItchLink();

    [GeneratedRegex(@"^https?://gitlab\.com/(.+?)(?:\.git)?(?:/-/.*)?/?$", RegexOptions.IgnoreCase)]
    private static partial Regex GitLabLink();

    [GeneratedRegex(@"^https?://([^/]+)/([^/]+)/([^/]+?)(?:\.git)?(?:/.*)?$", RegexOptions.IgnoreCase)]
    private static partial Regex GiteaLink();
}
