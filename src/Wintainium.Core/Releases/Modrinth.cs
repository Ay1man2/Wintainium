using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;

namespace Wintainium.Core.Releases;

/// <summary>One version of a Modrinth project: a single file for some Minecraft versions and mod loaders.</summary>
/// <param name="Kind">release, beta or alpha.</param>
/// <param name="Needs">Ids of the projects it doesn't work without.</param>
/// <param name="Hashes">SHA-512 of each of its files.</param>
public sealed record ModrinthVersion(
    ReleaseInfo Release,
    string Id,
    string Kind,
    IReadOnlyList<string> GameVersions,
    IReadOnlyList<string> Loaders,
    IReadOnlyList<string> Needs,
    IReadOnlyList<string> Hashes);

/// <summary>A mod, resource pack or shader on Modrinth with all its versions.</summary>
/// <param name="Type">Modrinth's own word: mod, modpack, resourcepack or shader. Plugins and data packs count as mod.</param>
/// <param name="GameVersions">Minecraft versions, newest first, snapshots last.</param>
/// <param name="Names">Titles of the projects its versions need, by id.</param>
public sealed record ModrinthProject(
    string Id,
    string Slug,
    string Title,
    string Type,
    IReadOnlyList<string> GameVersions,
    IReadOnlyList<ModrinthVersion> Versions,
    IReadOnlyDictionary<string, string> Names)
{
    public string Page => Modrinth.PageOf(Type, Slug);

    public string Api => Modrinth.ApiOf(Id);

    /// <summary>The loaders with a version for that Minecraft version.</summary>
    public IReadOnlyList<string> LoadersFor(string gameVersion) =>
        [.. Versions.Where(v => v.GameVersions.Contains(gameVersion)).SelectMany(v => v.Loaders).Distinct().Order(StringComparer.Ordinal)];

    /// <summary>
    /// What an entry must be made for when its file is that version: what it was, unless the file is for something
    /// else. The Prism instance it is in decides first.
    /// </summary>
    public (string GameVersion, string Loader) FitTo(ModrinthVersion version, string gameVersion, string loader, PrismInstance? instance)
    {
        ArgumentNullException.ThrowIfNull(version);
        if (instance is not null && version.GameVersions.Contains(instance.GameVersion))
        {
            gameVersion = instance.GameVersion;
        }
        else if (!version.GameVersions.Contains(gameVersion))
        {
            gameVersion = GameVersions.FirstOrDefault(version.GameVersions.Contains) ?? gameVersion;
        }

        if (Type == "mod" && !version.Loaders.Contains(loader) && version.Loaders.Count > 0)
        {
            loader = instance is not null && version.Loaders.Contains(instance.Loader) ? instance.Loader : version.Loaders[0];
        }

        return (gameVersion, loader);
    }

    /// <summary>The version a file is, by its SHA-512, or null when it is none of this project's.</summary>
    public async Task<ModrinthVersion?> VersionOfAsync(string file, CancellationToken cancel) =>
        await ModFile.HashAsync(file, cancel).ConfigureAwait(false) is string hash ? Versions.FirstOrDefault(v => v.Hashes.Contains(hash)) : null;

    public ModrinthVersion? Latest(string gameVersion, string loader, bool prerelease) =>
        Modrinth.Latest(Versions.Where(v => v.GameVersions.Contains(gameVersion) && (loader.Length == 0 || v.Loaders.Contains(loader))), prerelease);
}

/// <summary>
/// Modrinth's public API. It needs no key, asks for a User-Agent that names the app, and allows
/// 300 requests a minute. Entries keep the project's id, which stays the same when it is renamed.
/// </summary>
public static partial class Modrinth
{
    private const string Projects = "https://api.modrinth.com/v2/project/";

    private static readonly string[] LoaderNames = ["Fabric", "NeoForge", "Forge", "Quilt", "LiteLoader", "Rift", "OptiFine", "Iris", "BungeeCord"];

    public static string UserAgent => $"Wintainium/{AppInfo.Version} (+https://github.com/{AppInfo.Repo})";

    public static string ApiOf(string idOrSlug) => Projects + Uri.EscapeDataString(idOrSlug);

    public static string PageOf(string type, string slug) => $"https://modrinth.com/{type}/{Uri.EscapeDataString(slug)}";

    /// <summary>The project a link points at, and the version when the link names one ("" when not).</summary>
    public static (string Type, string Slug, string Version)? ParseLink(string link)
    {
        Match m = ProjectLink().Match(link ?? "");
        return m.Success
            ? (m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, Uri.UnescapeDataString(m.Groups[3].Value))
            : null;
    }

    /// <summary>The address an entry's versions are asked at, for its Minecraft version and loader only.</summary>
    public static string VersionsUrl(AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(app);
        var filters = new List<string>();
        Filter("loaders", app.Loader);
        Filter("game_versions", app.GameVersion);
        return app.Api.TrimEnd('/') + "/version" + (filters.Count > 0 ? "?" + string.Join('&', filters) : "");

        void Filter(string name, string value)
        {
            if (value.Length > 0)
            {
                filters.Add($"{name}={Uri.EscapeDataString(new JsonArray(value).ToJsonString())}");
            }
        }
    }

    /// <summary>Minecraft versions by number (Modrinth lists them as text, 1.21.10 before 1.21.9), then snapshots and pre-releases.</summary>
    internal static IReadOnlyList<string> NewestFirst(IEnumerable<string> gameVersions) =>
        [.. gameVersions.Distinct()
            .Select(g => (Name: g, Number: Version.TryParse(g, out Version? v) ? v : null))
            .OrderBy(g => g.Number is null).ThenByDescending(g => g.Number).ThenByDescending(g => g.Name, StringComparer.Ordinal)
            .Select(g => g.Name)];

    /// <summary>"fabric" as people write it.</summary>
    public static string LoaderName(string loader) =>
        LoaderNames.FirstOrDefault(n => n.Equals(loader, StringComparison.OrdinalIgnoreCase))
        ?? (string.IsNullOrEmpty(loader) ? "" : char.ToUpperInvariant(loader[0]) + loader[1..]);

    /// <summary>"Minecraft 26.4, Fabric"</summary>
    public static string MadeFor(string gameVersion, string loader) =>
        string.Join(", ", new[] { gameVersion.Length > 0 ? $"Minecraft {gameVersion}" : "", LoaderName(loader) }.Where(t => t.Length > 0));

    /// <summary>The newest finished version, or the newest of any kind when betas count or there is nothing else.</summary>
    public static ModrinthVersion? Latest(IEnumerable<ModrinthVersion> versions, bool prerelease)
    {
        List<ModrinthVersion> all = [.. versions.OrderByDescending(v => v.Release.Date ?? DateTime.MinValue)];
        return (prerelease ? null : all.FirstOrDefault(v => v.Kind == "release")) ?? all.FirstOrDefault();
    }

    public static IReadOnlyList<ModrinthVersion> ReadVersions(JsonNode? node, string page) =>
        node is JsonArray list
            ? [.. list.OfType<JsonObject>().Select(v => ReadVersion(v, page))]
            : throw new LookupException("the answer from Modrinth is not a list of versions");

    private static ModrinthVersion ReadVersion(JsonObject v, string page)
    {
        List<JsonObject> files = [.. (v.GetField("files") as JsonArray ?? []).OfType<JsonObject>()];

        // the others are sources, signatures and extras; a few versions don't mark their main file
        JsonObject? main = files.FirstOrDefault(f => f.IsTruthy("primary")) ?? files.FirstOrDefault();
        string id = v.GetString("id");
        var release = new ReleaseInfo
        {
            Tag = v.GetString("version_number"),
            Date = JsonFiles.ReadUtcDate(v.GetField("date_published")),
            Page = page.Length > 0 ? $"{page}/version/{Uri.EscapeDataString(id)}" : "",
            Assets = main is null ? [] : [new ReleaseAsset(main.GetString("filename"), main.GetString("url"), Sha512(main) is { Length: > 0 } h ? "sha512:" + h : "")],
            Notes = v.GetString("changelog"),
        };
        return new ModrinthVersion(
            release,
            id,
            v.GetString("version_type"),
            v.GetStringList("game_versions"),
            v.GetStringList("loaders"),
            [.. (v.GetField("dependencies") as JsonArray ?? []).OfType<JsonObject>()
                .Where(d => d.GetString("dependency_type") == "required").Select(d => d.GetString("project_id")).Where(p => p.Length > 0).Distinct()],
            [.. files.Select(Sha512).Where(h => h.Length > 0)]);
    }

    private static string Sha512(JsonObject file) => (file.GetField("hashes") as JsonObject)?.GetString("sha512").ToLowerInvariant() ?? "";

    [GeneratedRegex(@"^https?://(?:www\.)?modrinth\.com/(mod|plugin|datapack|resourcepack|shader|modpack|project)/([\w!@$()`.+,""\-']{1,64})(?:/version/([^/]+))?(?:/.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ProjectLink();
}
