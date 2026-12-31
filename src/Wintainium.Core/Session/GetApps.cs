using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>An app of known-apps.json as Get apps offers it.</summary>
/// <param name="How">"zip" and "7z" are unpacked by Wintainium, "setup" is run (X-36); "installer" and "page" open <paramref name="Page"/>.</param>
/// <param name="Asset">The pattern exactly one file of a release matches. "get" has its own when an installed copy updates with another file.</param>
/// <param name="Exe">Where the app usually is; its file name is the main program's.</param>
public sealed record KnownApp(string Name, string About, string How, string Asset, string Page, bool Prerelease, AddSource Source, IReadOnlyList<string> Exe)
{
    /// <summary>The program to open, when that isn't the file the version is read from.</summary>
    public string Launch { get; init; } = "";

    /// <summary>Roughly how many MB it downloads; 0 when that isn't known.</summary>
    public int Megabytes { get; init; }

    public bool IsSetup => How == "setup";

    /// <summary>The file isn't known yet, and it could be a setup.</summary>
    public bool MayBeSetup { get; init; }

    /// <summary>The entry in the list that has no program on this PC and gets it from this install (X-54); null for a new app.</summary>
    public AppEntry? Replaces { get; init; }

    /// <summary>
    /// How to install an app that is in the list but not on this PC. What Wintainium knows about it comes first; for
    /// any other app the entry says which file to get, or its page is opened.
    /// </summary>
    public static KnownApp ForMissing(AppEntry entry, IEnumerable<KnownApp> catalog)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(catalog);
        KnownApp[] same = [.. catalog.Where(k => k.Source.Source.Equals(entry.Source, StringComparison.OrdinalIgnoreCase) && ListImport.SameSource(NewEntry(k), entry))];
        KnownApp? known = same.Length == 1 ? same[0] : same.FirstOrDefault(k => k.Name.Equals(entry.Name, StringComparison.OrdinalIgnoreCase));
        if (known is not null)
        {
            return known with
            {
                Name = entry.Name,
                Prerelease = entry.Prerelease,
                Source = known.Source with { Tag = entry.Tag },
                Replaces = entry,
            };
        }

        var source = new AddSource(entry.Source, entry.Repo, entry.Url, entry.Api, entry.Name) { Tag = entry.Tag, Known = true, DownloadUrl = entry.DownloadUrl };
        bool gets = EntryEdits.HasDownloads(entry) && (entry.Asset.Length > 0 || entry.Update.Any(m => m.ToLowerInvariant() is "zip" or "installer" or "download"));
        string how = !gets ? "page"
            : entry.Update[0].Equals("installer", StringComparison.OrdinalIgnoreCase) ? "setup"
            : entry.Asset.Contains(".7z", StringComparison.OrdinalIgnoreCase) ? "7z"
            : IsSetupFile(entry.Asset) == true ? "setup" : "zip";
        string page = same.Length > 0 ? same[0].Page
            : source.Source.ToLowerInvariant() switch
            {
                "github" => $"https://github.com/{entry.Repo}/releases",
                "gitea" or "gitlab" when Links.IsHttps(entry.Api) => "https://" + ListImport.PageOfApi(entry.Api), // what is looked up, as in the import
                "dolphin" => "https://dolphin-emu.org",
                _ => Links.ParseHttps(entry.Url) is Uri u ? new UriBuilder(u) { Host = u.IdnHost }.Uri.AbsoluteUri : entry.Url,
            };
        return new KnownApp(entry.Name, "", how, entry.Asset, page, entry.Prerelease, source, [entry.Exe]) { Replaces = entry, MayBeSetup = how == "zip" && IsSetupFile(entry.Asset) is null };
    }

    /// <summary>What an "asset" pattern says about its file (<see cref="SetupFiles.ByName"/>); null when that shows only after the lookup.</summary>
    private static bool? IsSetupFile(string pattern)
    {
        string file = pattern.TrimEnd('$').Replace("\\", "", StringComparison.Ordinal);
        return Path.GetExtension(file).ToLowerInvariant() is ".zip" or ".exe" or ".msi" ? SetupFiles.ByName(file) : null;
    }

    private static AppEntry NewEntry(KnownApp k) => AddApp.NewEntry(k.Source, k.Name, k.Prerelease);

    /// <summary>Null for an entry without a "get" block, which only Scan uses.</summary>
    public static KnownApp? From(JsonObject json)
    {
        ArgumentNullException.ThrowIfNull(json);
        if (json.GetField("get") is not JsonObject get)
        {
            return null;
        }

        var e = new AppEntry(json);
        string site = get.GetString("site");
        string asset = get.GetString("asset");
        return new KnownApp(
            e.Name,
            get.GetString("about"),
            get.GetString("how"),
            asset.Length > 0 ? asset : e.Asset,
            site.Length > 0 ? site : $"https://github.com/{e.Repo}/releases",
            e.Prerelease,
            new AddSource(e.Source, e.Repo, e.Url, e.Api, e.Name) { Tag = e.Tag, Known = true, GraceDays = e.GraceDays, DownloadUrl = e.DownloadUrl },
            json.GetStringList("exe"))
        {
            Launch = e.Launch,
            Megabytes = get.GetField("mb") is JsonValue mb && mb.TryGetValue(out int n) ? n : 0,
        };
    }
}

public enum GetState
{
    /// <summary>Can be ticked and installed.</summary>
    Ready,

    /// <summary>Its download page is opened instead.</summary>
    Page,

    /// <summary>At its usual place on this PC, but not in the list: Scan adds it.</summary>
    OnThisPc,

    /// <summary>In the list already.</summary>
    Listed,
}

public sealed record GetRow(KnownApp App, GetState State, string Note)
{
    /// <summary>It can only be unpacked once 7-Zip is installed, which Get apps can do first (X-49).</summary>
    public bool NeedsSevenZip { get; init; }
}

/// <summary>How an install ended: the new entry, or why there is none ("" when cancelled).</summary>
public sealed record GetResult(AppEntry? Added, string Problem);

/// <summary>Get apps: a list of known apps to install with a click. Installs go through <see cref="AddApp"/>.</summary>
public sealed class GetApps
{
    /// <summary>The name 7-Zip has in known-apps.json.</summary>
    public const string SevenZipName = "7-Zip";

    private readonly AddApp add;
    private readonly ReasonLog log;
    private readonly Func<bool> sevenZip;
    private readonly Func<string, bool> exists;

    /// <param name="add">Makes the Add app that installs, writing to the log it is given.</param>
    /// <param name="sevenZip">.7z files can be unpacked on this PC.</param>
    /// <param name="exists">Looks for a program by its full path.</param>
    public GetApps(IEnumerable<JsonObject> catalog, Func<ILog, AddApp> add, ILog log, Func<bool> sevenZip, Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(add);
        this.log = new ReasonLog(log ?? throw new ArgumentNullException(nameof(log)));
        this.add = add(this.log);
        this.sevenZip = sevenZip ?? throw new ArgumentNullException(nameof(sevenZip));
        this.exists = exists ?? File.Exists;
        Apps = [.. catalog.Select(KnownApp.From).OfType<KnownApp>()];
    }

    /// <summary>
    /// Get apps for apps of the list that aren't on this PC (X-54). 7-Zip is offered too when one of them needs it.
    /// </summary>
    public static GetApps ForMissing(IEnumerable<AppEntry> missing, IEnumerable<JsonObject> catalog, Func<ILog, AddApp> add, ILog log, Func<bool> sevenZip, Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(missing);
        var get = new GetApps(catalog, add, log, sevenZip, exists);
        KnownApp[] apps = [.. missing.Select(e => KnownApp.ForMissing(e, get.Apps))];
        bool unpacker = apps.Any(a => a.How == "7z") && !sevenZip() && !apps.Any(a => a.Name.Equals(SevenZipName, StringComparison.OrdinalIgnoreCase));
        return new GetApps(get, unpacker ? [.. apps, .. get.Apps.Where(a => a.Name == SevenZipName && get.add.AlreadyListed(a.Source, a.Name) is null)] : apps);
    }

    private GetApps(GetApps from, IReadOnlyList<KnownApp> apps)
    {
        (add, log, sevenZip, exists) = (from.add, from.log, from.sevenZip, from.exists);
        Apps = apps;
    }

    public IReadOnlyList<KnownApp> Apps { get; }

    /// <summary>What can be installed first, then what opens a page, then what is here already; by name.</summary>
    public IReadOnlyList<GetRow> Rows()
    {
        bool unpacks = sevenZip();
        bool canGetIt = !unpacks && Apps.FirstOrDefault(a => a.Name == SevenZipName) is KnownApp z && Row(z, false, false).State == GetState.Ready;
        return [.. Apps.Select(a => Row(a, unpacks, canGetIt)).OrderBy(r => r.State).ThenBy(r => r.App.Name, StringComparer.OrdinalIgnoreCase)];
    }

    private GetRow Row(KnownApp a, bool unpacks, bool canGetIt)
    {
        if (a.Replaces is null && add.AlreadyListed(a.Source, a.Name) is not null)
        {
            return new GetRow(a, GetState.Listed, "In your list");
        }

        if (a.Replaces is null && a.Exe.Any(e => !e.Contains('{', StringComparison.Ordinal) && exists(AppEntry.Expand(e))))
        {
            return new GetRow(a, GetState.OnThisPc, "On this PC, Scan adds it");
        }

        return a.How switch
        {
            "zip" => new GetRow(a, GetState.Ready, a.MayBeSetup ? "May open its own setup" : ""),
            "setup" => new GetRow(a, GetState.Ready, "Opens its own setup"),
            "7z" when unpacks => new GetRow(a, GetState.Ready, ""),
            "7z" when canGetIt => new GetRow(a, GetState.Ready, "Installs 7-Zip too") { NeedsSevenZip = true },
            "7z" => new GetRow(a, GetState.Page, "Needs 7-Zip to unpack"),
            "installer" => new GetRow(a, GetState.Page, "Has its own installer"),
            _ => new GetRow(a, GetState.Page, ""),
        };
    }

    /// <summary>The search box: every word is somewhere in the name or the description.</summary>
    public static bool Matches(KnownApp app, string? search)
    {
        ArgumentNullException.ThrowIfNull(app);
        return (search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .All(w => app.Name.Contains(w, StringComparison.OrdinalIgnoreCase) || app.About.Contains(w, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>
    /// Installs the latest release into the default folder and adds the app. Never guesses a file: when the
    /// release doesn't hold exactly the one that was checked for this app, nothing is downloaded.
    /// </summary>
    /// <param name="step">For one of several setups: which one it is, from <see cref="SetupStep"/>.</param>
    public async Task<GetResult> InstallAsync(KnownApp app, string step = "", CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        log.Forget();
        log.Write("");
        log.Write($"Getting {app.Name}...", LogColor.Cyan);
        if (app.How == "7z" && !sevenZip())
        {
            const string Why = "It needs 7-Zip to unpack, which isn't installed.";
            log.Write($"  {Why}", LogColor.Yellow);
            return new GetResult(null, Why);
        }

        try
        {
            AddRelease release = await add.LookUpAsync(app.Source, app.Prerelease, cancel).ConfigureAwait(false);
            if (release.Latest is null)
            {
                return new GetResult(null, release.Problem);
            }

            ReleaseAsset[] files = [.. release.Latest.Assets.Where(f => f.Url.Length > 0 && AssetPicker.Matches(f.Name, app.Asset))];
            ReleaseAsset? file = app.Asset.Length > 0 && files.Length == 1 ? files[0]
                : app.Replaces is null ? null
                : app.Asset.Length == 0 ? release.DefaultFile
                : AssetRanking.Suggested(files, System.Runtime.InteropServices.RuntimeInformation.OSArchitecture);
            if (file is null)
            {
                string why = $"The latest release ({release.Latest.Tag}) doesn't have the file Wintainium expects. "
                    + (app.Replaces is null ? "Add app lets you pick another one." : "Right-click the app in your list and choose Open release page to get it there.");
                log.Write($"  {why}", LogColor.Yellow);
                return new GetResult(null, why);
            }

            if (file.Name.EndsWith(".7z", StringComparison.OrdinalIgnoreCase) && !sevenZip())
            {
                const string Why = "It needs 7-Zip to unpack, which isn't installed.";
                log.Write($"  {Why}", LogColor.Yellow);
                return new GetResult(null, Why);
            }

            AddPlan plan = add.Plan(app.Source, release, app.Asset, [.. app.Exe.Select(FileName)], app.IsSetup ? Places(app) : [], app.Replaces);
            plan.Name = app.Name;
            plan.File = file;
            plan.RunSetup = app.IsSetup || app.About.Length > 0 ? app.IsSetup : null; // unknown apps go by the file itself
            plan.Step = step;
            AppEntry? added = await add.CarryOutAsync(plan, cancel).ConfigureAwait(false);
            // no reason was logged when a question was answered with No or Cancel
            return new GetResult(added, added is not null || cancel.IsCancellationRequested ? "" : log.Reason);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            log.Write("  Cancelled.");
            return new GetResult(null, "");
        }
#pragma warning disable CA1031 // one app that fails must not stop the others
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
            return new GetResult(null, ex.Message);
        }
    }

    /// <summary>Passes everything on and remembers why an install failed: the first red line, else the first yellow one.</summary>
    private sealed class ReasonLog(ILog inner) : ILog
    {
        private string red = "";
        private string yellow = "";

        public string Reason => red.Length > 0 ? red : yellow;

        public void Forget() => red = yellow = "";

        public void Write(string text, LogColor color = LogColor.Default)
        {
            string line = (text ?? "").Trim();
            if (color == LogColor.Red && red.Length == 0)
            {
                red = line;
            }
            else if (color == LogColor.Yellow && yellow.Length == 0)
            {
                yellow = line;
            }

            inner.Write(text ?? "", color);
        }

        public void Progress(string text) => inner.Progress(text);
    }

    /// <summary>Which setup this is and what comes next; "" for an app without a setup, or when it's the only one.</summary>
    /// <param name="apps">Everything that is installed in one go, in order.</param>
    public static string SetupStep(IEnumerable<KnownApp> apps, KnownApp app)
    {
        KnownApp[] setups = [.. apps.Where(a => a.IsSetup)];
        int at = Array.IndexOf(setups, app);
        return at < 0 || setups.Length < 2 ? ""
            : $"Setup {at + 1} of {setups.Length}, " + (at + 1 < setups.Length ? $"next is {setups[at + 1].Name}" : "the last one");
    }

    /// <summary>How it went, once everything that was selected had its turn or the person cancelled: a headline and what to do next.</summary>
    public static (string Title, string Text) Outcome(IReadOnlyList<string> added, IReadOnlyList<string> missed, bool cancelled = false)
    {
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(missed);
        int all = added.Count + missed.Count;
        string title = added.Count == 0 ? (cancelled ? "Cancelled, nothing was installed" : "Nothing was installed")
            : missed.Count > 0 ? $"{(cancelled ? "Cancelled" : "Done")}, {added.Count} of {all} apps installed"
            : all == 1 ? $"Done, {added[0]} is installed"
            : $"Done, {all} apps installed";
        string list = added.Count == 0 ? ""
            : missed.Count == 0 && all > 1 ? "They're all in your list now. You can close this window."
            : added.Count == 1 ? $"{added[0]} is in your list now. " + (missed.Count == 0 ? "You can close this window." : "")
            : "The installed apps are in your list now. ";
        string rest = missed.Count == 0 ? ""
            : $"Not installed: {string.Join(", ", missed)}. Press Try again, or close this window and get {(missed.Count == 1 ? "it" : "them")} later.";
        return (title, list + rest);
    }

    private static UsualPlace[] Places(KnownApp app) =>
    [
        .. app.Exe.Where(e => !e.Contains('{', StringComparison.Ordinal)).Select(AppEntry.Expand)
            .Select(e => new UsualPlace(app.Launch.Length > 0 ? AppEntry.Expand(app.Launch) : e, e)),
    ];

    // catalog paths use backslashes, also where the tests run
    private static string FileName(string path) => path[(path.LastIndexOf('\\') + 1)..];
}
