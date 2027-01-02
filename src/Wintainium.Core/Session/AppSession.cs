using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Scan;
using Wintainium.Core.Status;
using Wintainium.Core.Token;
using Wintainium.Core.VirusTotal;

namespace Wintainium.Core.Session;

/// <summary>
/// Everything the window (or --list) works with: the data folder's files, the token, and the rows
/// of the last refresh (the script-level state of v0.3.0).
/// </summary>
public sealed class AppSession : IDisposable
{
    private readonly bool ownsHttp;
    private readonly IExeProbe probe;
    private readonly StatusEngine.SelfInfo? self;
    private readonly IInstalledPrograms? installed;
    private readonly IShortcuts? shortcuts;

    private AppSession(DataFolder data, ILog log, HttpClient http, bool ownsHttp, ISecretProtector protector, IExeProbe probe, StatusEngine.SelfInfo? self, IInstalledPrograms? installed, IShortcuts? shortcuts)
    {
        Data = data;
        Log = log;
        Http = http;
        this.ownsHttp = ownsHttp;
        this.probe = probe;
        this.self = self;
        this.installed = installed;
        this.shortcuts = shortcuts;
        Settings = Settings.Load(data.SettingsFile);
        Cache = ReleaseCache.Load(data.CacheFile);
        Token = new TokenStore(data.TokenFile, protector);
        List = AppList.Load(data.AppsFile, log);
        VirusTotal = new VirusTotalReports(ownsHttp ? VirusTotalClient.NewHttpClient() : http, new VirusTotalKeyStore(data.VirusTotalKeyFile, protector), TimeProvider.System, log);
    }

    public DataFolder Data { get; }

    public ILog Log { get; }

    public HttpClient Http { get; }

    public AppList List { get; private set; }

    public Settings Settings { get; private set; }

    public ReleaseCache Cache { get; }

    public TokenStore Token { get; }

    public VirusTotalReports VirusTotal { get; }

    /// <summary>The rows of the last refresh, in grid order. While one runs with a display, the rows it shows.</summary>
    public IReadOnlyList<AppRow> Rows { get; private set; } = [];

    /// <summary>
    /// Opens the data folder: copies emu-* files once (D-09), creates an empty app list when there is
    /// none (D-01). Throws <see cref="AppListLoadException"/> when the list can't be read (X-11).
    /// </summary>
    public static AppSession Open(
        string dataFolder,
        ILog log,
        ISecretProtector protector,
        HttpClient? http = null,
        IExeProbe? probe = null,
        StatusEngine.SelfInfo? self = null,
        IInstalledPrograms? installed = null,
        IShortcuts? shortcuts = null)
    {
        ArgumentNullException.ThrowIfNull(log);
        ArgumentNullException.ThrowIfNull(protector);
        var data = new DataFolder(dataFolder);
        Directory.CreateDirectory(data.Path);
        data.MigrateLegacyFiles(log);
        data.DeleteLeftovers(DateTime.UtcNow);
        bool owns = http is null;
        http ??= NewHttpClient();
        try
        {
            return new AppSession(data, log, http, owns, protector, probe ?? new FileExeProbe(), self, installed, shortcuts);
        }
        catch
        {
            if (owns)
            {
                http.Dispose();
            }

            throw;
        }
    }

    /// <summary>The client every request goes through; each request sets its own shorter timeout.</summary>
    public static HttpClient NewHttpClient() => new(new SocketsHttpHandler { AllowAutoRedirect = true, MaxAutomaticRedirections = 10 })
    {
        Timeout = Timeout.InfiniteTimeSpan,
    };

    /// <summary>Every own tag by name: those apps have, and those kept until they are deleted (X-40).</summary>
    public IReadOnlyList<string> OwnTags =>
        [.. AppTags.Clean([.. AppTags.InUse(List.Entries), .. Settings.Tags]).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Writes down the tags apps have, so one stays to pick from after the last app lets go of it.</summary>
    public void KeepTags()
    {
        IReadOnlyList<string> all = OwnTags;
        if (Settings.Unreadable || all.Count == Settings.Tags.Count)
        {
            return; // unreadable settings may be back at the next check: never write over them unasked
        }

        try
        {
            Settings.Save("tags", AppTags.ToJson(all));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // apps still have their tags; the next check tries again
        }
    }

    /// <summary>
    /// Makes the own tags in typed text (commas between several) to pick from, without giving them to an app.
    /// Returns all of them, a known one in its known spelling.
    /// </summary>
    /// <exception cref="IOException">Nothing was saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Nothing was saved.</exception>
    public IReadOnlyList<string> CreateTags(string typed)
    {
        IReadOnlyList<string> known = OwnTags;
        IReadOnlyList<string> names = AppTags.Typed(typed, known);
        string[] added = [.. names.Except(known)];
        if (added.Length > 0)
        {
            if (Settings.Unreadable)
            {
                throw new IOException("the settings file can't be read. Click Refresh and try again."); // a new tag isn't worth losing the settings
            }

            Settings.Save("tags", AppTags.ToJson([.. AppTags.Clean([.. known, .. added]).Order(StringComparer.OrdinalIgnoreCase)]));
            Log.Write($"  Created the {(added.Length == 1 ? "tag" : "tags")} {string.Join(", ", added)}.", LogColor.Green);
        }

        return names;
    }

    /// <summary>Folder for apps installed with Add app (D-07).</summary>
    public string InstallRoot => Settings.InstallRoot ?? Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Wintainium\Apps");

    /// <summary>Folder for downloads (D-07).</summary>
    public string DownloadDir => Settings.DownloadDir ?? Environment.ExpandEnvironmentVariables(@"%USERPROFILE%\Downloads\Wintainium");

    /// <summary>EmuDeck.exe: the setting when set (a folder or the exe itself), else the default place (L-07).</summary>
    public string EmuDeckExe
    {
        get
        {
            string? s = Settings.EmuDeckExe;
            if (string.IsNullOrWhiteSpace(s))
            {
                return Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\EmuDeck\EmuDeck.exe");
            }

            s = Environment.ExpandEnvironmentVariables(s);
            return s.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? s : Path.Combine(s, "EmuDeck.exe");
        }
    }

    /// <summary>
    /// Looks every app up again (Get-AppRows). Settings and the app list are read again first, so
    /// changes made by Setup, Scan or by hand show up. The lookup notes come after the table or
    /// grid is shown: call <see cref="WriteLookupNotes"/>. With <paramref name="display"/>, rows made
    /// from the saved lookups are shown before anything is asked, and change as answers come in. They end up sorted, or in the
    /// order of <paramref name="keepOrder"/> when that is given.
    /// </summary>
    public async Task<IReadOnlyList<AppRow>> RefreshAsync(
        bool force, IProgress<string>? progress = null, IRowsDisplay? display = null, IReadOnlyList<AppRow>? keepOrder = null, CancellationToken cancel = default)
    {
        Settings = Settings.Load(Data.SettingsFile);
        List = AppList.Load(Data.AppsFile, Log);
        var lookup = new ReleaseLookup(
            async c => new ReleaseSources(Http, await Token.GetLookupTokenAsync(Http, Log, c).ConfigureAwait(false)), Cache, Settings.CacheMinutes);
        Rows = await new AppRows(lookup, probe, self, installed).BuildAsync(List.Entries, Settings, force, progress, display is null ? null : new ShownRows(this, display), keepOrder ?? Rows, sort: keepOrder is null, cancel).ConfigureAwait(false);
        return Rows;
    }

    /// <summary>Keeps <see cref="Rows"/> the same as what is on screen, also when a check stops part-way.</summary>
    private sealed class ShownRows(AppSession session, IRowsDisplay display) : IRowsDisplay
    {
        public void Show(IReadOnlyList<AppRow> rows)
        {
            session.Rows = rows;
            display.Show(rows);
        }

        public void Update(AppRow shown, AppRow fresh) => display.Update(shown, fresh);
    }

    /// <summary>Explains failed or fallback lookups of the last refresh (Show-LookupNotes).</summary>
    public void WriteLookupNotes() => LookupNotes.Write(Rows, Log, Token.Expires, DateTime.Now);

    /// <summary>What updates need: the HTTP client, log, dialogs and Windows, with this session's folders.</summary>
    public InstallContext InstallContext(IUserPrompts prompts, IShell shell, IThreatInfo? threats = null, IUpdateProgress? progress = null, ILog? log = null, IInstalledPrograms? installed = null) => new()
    {
        Http = Http,
        Log = log ?? Log,
        Prompts = prompts,
        Shell = shell,
        Threats = threats,
        Progress = progress,
        Installed = installed,
        Shortcuts = shortcuts,
        Probe = probe,
        DownloadDir = DownloadDir,
        EmuDeckExe = EmuDeckExe,
        InstalledSevenZip = () => SevenZipFinder.Find(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), this.installed),
    };

    public Updater Updater(IUserPrompts prompts, IShell shell, IThreatInfo? threats = null, IUpdateProgress? progress = null) =>
        new(InstallContext(prompts, shell, threats, progress, installed: installed), List, LatestReleaseAsync);

    /// <summary>Add app with this session's folders, looking releases up with the saved token.</summary>
    /// <param name="log">Where its messages go; this session's log when null.</param>
    /// <param name="installed">What is installed on this PC, to find what a setup installed.</param>
    public AddApp AddApp(IUserPrompts prompts, IShell shell, IThreatInfo? threats = null, ILog? log = null, IInstalledPrograms? installed = null)
    {
        InstallContext ctx = InstallContext(prompts, shell, threats, log: log, installed: installed);
        return new AddApp(ctx, new Updater(ctx, List, LatestReleaseAsync), List, InstallRoot, LatestReleaseAsync);
    }

    /// <summary>Get apps: the known apps, installed the same way as with <see cref="AddApp"/>.</summary>
    public GetApps GetApps(IUserPrompts prompts, IShell shell, IThreatInfo? threats = null, ILog? log = null)
    {
        InstallContext ctx = InstallContext(prompts, shell);
        return new(Catalog.LoadBuiltIn(), l => AddApp(prompts, shell, threats, l, installed), log ?? Log, () => File.Exists(ctx.SevenZip));
    }

    /// <summary>Installs the programs of apps that are in the list but not on this PC (X-54).</summary>
    public GetApps GetMissing(IEnumerable<AppEntry> missing, IUserPrompts prompts, IShell shell, IThreatInfo? threats = null, ILog? log = null)
    {
        InstallContext ctx = InstallContext(prompts, shell);
        return Session.GetApps.ForMissing(missing, Catalog.LoadBuiltIn(), l => AddApp(prompts, shell, threats, l, installed), log ?? Log, () => File.Exists(ctx.SevenZip));
    }

    /// <summary>Looks one app up with the saved token, without the cache.</summary>
    internal async Task<ReleaseInfo?> LatestReleaseAsync(AppEntry entry, CancellationToken cancel)
    {
        string? token = await Token.GetLookupTokenAsync(Http, Log, cancel).ConfigureAwait(false);
        return await new ReleaseSources(Http, token).GetLatestAsync(entry, cancel).ConfigureAwait(false);
    }

    /// <summary>Looks at a link chosen in the Scan window, with the saved token.</summary>
    public Task<LinkCheck> CheckLinkAsync(string link, CancellationToken cancel) => ScanLinks.CheckAsync(link, LatestReleaseAsync, cancel);

    /// <summary>The tags of a GitHub app's releases, newest first, with the saved token.</summary>
    internal async Task<IReadOnlyList<string>> ReleaseTagsAsync(AppEntry entry, CancellationToken cancel)
    {
        string? token = await Token.GetLookupTokenAsync(Http, Log, cancel).ConfigureAwait(false);
        return await new ReleaseSources(Http, token).GetTagsAsync(entry, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The PC scan (Find-Sources -PassThru -SkipRepos), run off the calling thread. Extra folders
    /// are searched too; <paramref name="selfFolder"/> is where this Wintainium runs from and
    /// <paramref name="installed"/> reads what Windows lists as installed.
    /// </summary>
    public async Task<ScanResult> ScanAsync(IEnumerable<string> extraRoots, string selfFolder, IInstalledPrograms? installed = null, CancellationToken cancel = default)
    {
        string? token = await Token.GetLookupTokenAsync(Http, Log, cancel).ConfigureAwait(false);
        AppEntry[] tracked = [.. List.Entries];
        string[] extra = [.. extraRoots];
        return await Task.Run(() => new PcScanner(ScanOptions.ForThisPc(Settings, tracked, selfFolder, extra, new GitHubRepoIds(Http, token), installed?.List())).Run(cancel), cancel).ConfigureAwait(false);
    }

    public void Dispose()
    {
        if (ownsHttp)
        {
            Http.Dispose();
            VirusTotal.Http.Dispose();
        }
    }
}
