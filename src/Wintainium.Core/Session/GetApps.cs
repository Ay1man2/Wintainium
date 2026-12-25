using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>An app of known-apps.json as Get apps offers it.</summary>
/// <param name="How">"zip" and "7z" are unpacked by Wintainium; "installer" and "page" open <paramref name="Page"/>.</param>
/// <param name="Asset">The pattern exactly one file of a release matches.</param>
/// <param name="Exe">Where the app usually is; its file name is the main program's.</param>
public sealed record KnownApp(string Name, string About, string How, string Asset, string Page, bool Prerelease, AddSource Source, IReadOnlyList<string> Exe)
{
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
        return new KnownApp(
            e.Name,
            get.GetString("about"),
            get.GetString("how"),
            e.Asset,
            site.Length > 0 ? site : $"https://github.com/{e.Repo}/releases",
            e.Prerelease,
            new AddSource(e.Source, e.Repo, e.Url, e.Api, e.Name) { Tag = e.Tag, Known = true, GraceDays = e.GraceDays, DownloadUrl = e.DownloadUrl },
            json.GetStringList("exe"));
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

public sealed record GetRow(KnownApp App, GetState State, string Note);

/// <summary>How an install ended: the new entry, or why there is none ("" when cancelled).</summary>
public sealed record GetResult(AppEntry? Added, string Problem);

/// <summary>Get apps: a list of known apps to install with a click. Installs go through <see cref="AddApp"/>.</summary>
public sealed class GetApps
{
    private readonly AddApp add;
    private readonly ReasonLog log;
    private readonly bool sevenZip;
    private readonly Func<string, bool> exists;

    /// <param name="add">Makes the Add app that installs, writing to the log it is given.</param>
    /// <param name="sevenZip">.7z files can be unpacked on this PC.</param>
    /// <param name="exists">Looks for a program by its full path.</param>
    public GetApps(IEnumerable<JsonObject> catalog, Func<ILog, AddApp> add, ILog log, bool sevenZip, Func<string, bool>? exists = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(add);
        this.log = new ReasonLog(log ?? throw new ArgumentNullException(nameof(log)));
        this.add = add(this.log);
        this.sevenZip = sevenZip;
        this.exists = exists ?? File.Exists;
        Apps = [.. catalog.Select(KnownApp.From).OfType<KnownApp>()];
    }

    public IReadOnlyList<KnownApp> Apps { get; }

    /// <summary>What can be installed first, then what opens a page, then what is here already; by name.</summary>
    public IReadOnlyList<GetRow> Rows() =>
        [.. Apps.Select(Row).OrderBy(r => r.State).ThenBy(r => r.App.Name, StringComparer.OrdinalIgnoreCase)];

    private GetRow Row(KnownApp a)
    {
        if (add.AlreadyListed(a.Source, a.Name) is not null)
        {
            return new GetRow(a, GetState.Listed, "In your list");
        }

        if (a.Exe.Any(e => !e.Contains('{', StringComparison.Ordinal) && exists(AppEntry.Expand(e))))
        {
            return new GetRow(a, GetState.OnThisPc, "On this PC, Scan adds it");
        }

        return a.How switch
        {
            "zip" => new GetRow(a, GetState.Ready, ""),
            "7z" when sevenZip => new GetRow(a, GetState.Ready, ""),
            "7z" => new GetRow(a, GetState.Page, "Needs EmuDeck's 7-Zip to unpack"),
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
    public async Task<GetResult> InstallAsync(KnownApp app, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(app);
        log.Forget();
        log.Write("");
        log.Write($"Getting {app.Name}...", LogColor.Cyan);
        try
        {
            AddRelease release = await add.LookUpAsync(app.Source, app.Prerelease, cancel).ConfigureAwait(false);
            if (release.Latest is null)
            {
                return new GetResult(null, release.Problem);
            }

            ReleaseAsset[] files = [.. release.Latest.Assets.Where(f => f.Url.Length > 0 && AssetPicker.Matches(f.Name, app.Asset))];
            if (app.Asset.Length == 0 || files.Length != 1)
            {
                string why = $"The latest release ({release.Latest.Tag}) doesn't have the file Wintainium expects. Add app lets you pick another one.";
                log.Write($"  {why}", LogColor.Yellow);
                return new GetResult(null, why);
            }

            AddPlan plan = add.Plan(app.Source, release, app.Asset, [.. app.Exe.Select(FileName)]);
            plan.Name = app.Name;
            plan.File = files[0];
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

    // catalog paths use backslashes, also where the tests run
    private static string FileName(string path) => path[(path.LastIndexOf('\\') + 1)..];
}
