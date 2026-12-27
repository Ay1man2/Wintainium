using System.Text.RegularExpressions;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;

namespace Wintainium.Core.Scan;

/// <summary>An app Windows lists as installed, as the scan uses it.</summary>
/// <param name="Name">Its name without version and "(64-bit)".</param>
/// <param name="Exe">Its program, or "" when Windows doesn't say clearly enough.</param>
/// <param name="Source">The project page the app recorded itself, on a site Wintainium can check; else null.</param>
/// <param name="Page">The https address of the website it recorded, when there is no <paramref name="Source"/>; else "".</param>
internal sealed record InstalledApp(string Name, string Version, string Publisher, string Exe, RepoInfo? Source, string Page);

/// <summary>Turns Windows' list of installed apps into the ones worth showing. Links are only ever the ones an app recorded itself.</summary>
internal static partial class InstalledApps
{
    /// <summary>The apps, and how many entries were left out (Microsoft's, Steam games, drivers, runtimes). Parts of other apps aren't counted.</summary>
    /// <param name="known">Names of apps Wintainium recognizes, which stay in even when they are Microsoft's.</param>
    public static (IReadOnlyList<InstalledApp> Apps, int LeftOut) Read(IReadOnlyList<InstalledProgram> list, IEnumerable<string>? known = null)
    {
        ArgumentNullException.ThrowIfNull(list);
        IReadOnlyList<string> broad = EntryEdits.BroadFolders();
        InstalledProgram[] shortcuts = [.. list.Where(p => !p.IsApp)];
        var apps = new List<InstalledApp>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var keep = new HashSet<string>(known ?? [], StringComparer.OrdinalIgnoreCase);
        int leftOut = 0;
        foreach (InstalledProgram p in list.Where(p => p.IsApp && !p.IsPart))
        {
            string name = PlainName(p.Name);
            (RepoInfo? source, string page) = LinkOf(p.Links);
            if (SteamKey().IsMatch(p.Key) || NotAnApp().IsMatch(p.Name)
                || (source is null && !keep.Contains(name) && p.Publisher.StartsWith("Microsoft", StringComparison.OrdinalIgnoreCase)))
            {
                leftOut++;
                continue;
            }

            string exe = Program(p, name, shortcuts, broad);
            // the same app can be listed for this user and for everyone
            if (seen.Add(name + "|" + exe))
            {
                // some setups leave a placeholder such as "%version%"
                string version = p.Version.Any(char.IsAsciiDigit) ? p.Version.Trim() : "";
                apps.Add(new InstalledApp(name, version, p.Publisher.Trim(), exe, source, page));
            }
        }

        return (apps, leftOut);
    }

    /// <summary>"7-Zip 26.06 (x64)" is 7-Zip.</summary>
    internal static string PlainName(string name)
    {
        string n = TrailingVersion().Replace(Edition().Replace((name ?? "").Trim(), "").Trim(), "").Trim();
        return n.Length > 0 ? n : (name ?? "").Trim();
    }

    /// <summary>The first project page among the links an app recorded, or else its first website.</summary>
    internal static (RepoInfo? Source, string Page) LinkOf(string links)
    {
        string page = "";
        foreach (string text in (links ?? "").Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (Https(text) is not Uri u)
            {
                continue;
            }

            if (Project(u) is RepoInfo project)
            {
                return (project, "");
            }

            if (page.Length == 0)
            {
                page = u.AbsoluteUri;
            }
        }

        return (null, page);
    }

    /// <summary>A web address as https, without a user name in it. Many apps still record http; only https is ever opened.</summary>
    private static Uri? Https(string text)
    {
        if (!Uri.TryCreate(text, UriKind.Absolute, out Uri? u) || !u.IsDefaultPort || u.Host.Length == 0
            || (u.Scheme != Uri.UriSchemeHttp && u.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        string plain = Links.StripUserInfo(u.AbsoluteUri);
        return Links.ParseHttps(u.Scheme == Uri.UriSchemeHttp ? "https" + plain["http".Length..] : plain);
    }

    private static RepoInfo? Project(Uri u)
    {
        if (SourceUrls.Parse(u.AbsoluteUri) is not RepoInfo r)
        {
            return null;
        }

        string site = r.Site.StartsWith("www.", StringComparison.Ordinal) ? r.Site[4..] : r.Site;
        if (site == "itch.io")
        {
            return r;
        }

        string repo = r.Repo.EndsWith(".git", StringComparison.OrdinalIgnoreCase) ? r.Repo[..^4] : r.Repo;
        return site is "github.com" or "gitlab.com" or "codeberg.org" && ProjectPath().IsMatch(repo) && !SitePages().IsMatch(repo)
            ? new RepoInfo(site, repo)
            : null;
    }

    /// <summary>The app's program: from its entry, else from the shortcut with its name.</summary>
    private static string Program(InstalledProgram p, string name, InstalledProgram[] shortcuts, IReadOnlyList<string> broad)
    {
        string plain = MainProgram.Plain(name);
        InstalledProgram[] named = [.. shortcuts.Where(s => MainProgram.Plain(s.Name) == plain)];
        foreach (InstalledProgram[] from in new InstalledProgram[][] { [p], named })
        {
            FoundPrograms f = InstalledFinder.Find([], from, [name], broad);
            if (f.Likely is int i)
            {
                return f.Programs[i];
            }
        }

        return "";
    }

    [GeneratedRegex(@"\\Steam App \d+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SteamKey();

    [GeneratedRegex(@"\b(drivers?|redistributables?|runtime|sdk|hotfix|language pack|service pack|security update)\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex NotAnApp();

    [GeneratedRegex(@"\s*\([^()]*\b(x64|x86|amd64|arm64|64[- ]?bit|32[- ]?bit|user|machine-wide)\b[^()]*\)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Edition();

    [GeneratedRegex(@"[\s-]+(version\s+|v)?\d+(\.\d+)+\S*(\s+(x64|x86|64[- ]?bit|32[- ]?bit))?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TrailingVersion();

    [GeneratedRegex(@"^[\w-][\w.-]*(/[\w-][\w.-]*)+$", RegexOptions.CultureInvariant)]
    private static partial Regex ProjectPath();

    /// <summary>Addresses of the sites themselves that look like owner/project.</summary>
    [GeneratedRegex(@"^(about|apps|collections|contact|customer-stories|enterprise|explore|features|help|login|marketplace|orgs|settings|site|sponsors|topics|users)/", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex SitePages();
}
