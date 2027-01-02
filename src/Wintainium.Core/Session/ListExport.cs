using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>
/// The app list as a file for another PC (X-54). It holds the apps and the colors of their tags. Keys are in other files,
/// and Wintainium's own entry is left out, because every copy makes its own.
/// </summary>
public static class ListExport
{
    /// <summary>The first field of the file, so another JSON file isn't taken for a list.</summary>
    public const string FormatField = "wintainiumList";

    public const int Format = 1;

    /// <summary>Stands for the folder new apps go to, which may be another one on the other PC.</summary>
    internal const string AppsFolder = "%WINTAINIUM_APPS%";

    /// <summary>What an entry can bring along. Not: the version installed here, a skipped version and unknown fields.</summary>
    private static readonly string[] Fields =
        ["name", "exe", "source", "repo", "tag", "prerelease", "api", "url", "asset", "downloadUrl", "update", "emudeckFn", "hint", "launch", "graceDays", "installDir", "renameFile", "tags", "paused", "note"];

    /// <summary>Folders with the user's name in them, the deepest first.</summary>
    private static readonly string[] UserFolders = ["%LOCALAPPDATA%", "%APPDATA%", "%USERPROFILE%"];

    public static string FileName(DateTime now) => $"wintainium-list-{now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}.json";

    /// <summary>The apps that go in the file.</summary>
    public static IReadOnlyList<AppEntry> Apps(AppList list)
    {
        ArgumentNullException.ThrowIfNull(list);
        return [.. list.Entries.Where(e => !e.IsSelf)];
    }

    public static JsonObject Build(IEnumerable<AppEntry> apps, string installRoot, DateTime now, Func<string, string>? expand = null, Settings? settings = null)
    {
        ArgumentNullException.ThrowIfNull(apps);
        expand ??= AppEntry.Expand;
        AppEntry[] all = [.. apps];
        return new JsonObject
        {
            [FormatField] = Format,
            ["exported"] = now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            ["apps"] = new JsonArray([.. all.Select(a => (JsonNode)Entry(a, installRoot, expand))]),
            [OwnColors] = Colors(all.SelectMany(OwnTags)),
            [SourceColors] = Colors(all.Select(AppTags.SourceOf)),
        };

        // only colors that were picked; the others are the same everywhere
        JsonObject Colors(IEnumerable<AppTag> tags) => new(tags.Distinct()
            .Select(t => (t.Text, Color: settings?.TagColor(t) ?? "", Default: AppTags.DefaultColor(t)))
            .Where(t => t.Color.Length > 0 && t.Color != t.Default)
            .DistinctBy(t => t.Text, StringComparer.OrdinalIgnoreCase)
            .Select(t => KeyValuePair.Create(t.Text, (JsonNode?)t.Color)));
    }

    internal const string OwnColors = "tagColors";
    internal const string SourceColors = "sourceColors";

    internal static IEnumerable<AppTag> OwnTags(AppEntry app) => app.Tags.Select(AppTag.Own);

    /// <summary>Writes the file and says so in the log. Returns how many apps are in it.</summary>
    /// <exception cref="IOException">Nothing was saved.</exception>
    /// <exception cref="UnauthorizedAccessException">Nothing was saved.</exception>
    public static int Save(AppSession session, string path)
    {
        ArgumentNullException.ThrowIfNull(session);
        IReadOnlyList<AppEntry> apps = Apps(session.List);
        JsonFiles.WriteFileAtomic(path, Build(apps, session.InstallRoot, DateTime.Now, settings: session.Settings), keepBackup: false);
        session.Log.Write($"Exported {Count(apps.Count)} to {path}. Your keys are not in it.", LogColor.Green);
        return apps.Count;
    }

    internal static string Count(int apps) => $"{apps} app{(apps != 1 ? "s" : "")}";

    private static JsonObject Entry(AppEntry app, string installRoot, Func<string, string> expand)
    {
        var json = new JsonObject();
        foreach (string field in Fields)
        {
            if (app.Json.GetField(field) is JsonNode value)
            {
                json[field] = value.DeepClone();
            }
        }

        var entry = new AppEntry(json);
        if (entry.Exe.Length > 0)
        {
            entry.Exe = Portable(entry.Exe, installRoot, expand);
        }

        if (entry.Launch.Length > 0)
        {
            entry.Launch = Portable(entry.Launch, installRoot, expand);
        }

        if (entry.InstallDir.Length > 0)
        {
            entry.InstallDir = Portable(entry.InstallDir, installRoot, expand);
        }

        if (entry.Api.Length > 0)
        {
            entry.Api = Links.StripUserInfo(entry.Api);
        }

        if (entry.Url.Length > 0)
        {
            entry.Url = Links.StripUserInfo(entry.Url);
        }

        if (entry.DownloadUrl.Length > 0 && entry.DownloadUrl.Contains('@', StringComparison.Ordinal))
        {
            entry.DownloadUrl = Links.StripUserInfo(entry.DownloadUrl);
        }

        if (app.HasInstalledTag)
        {
            entry.InstalledTag = ListImport.UnknownRelease;
        }

        return json;
    }

    /// <summary>The path without this PC's folder for apps or the user's name in it, when it is below one of those.</summary>
    private static string Portable(string path, string installRoot, Func<string, string> expand)
    {
        string full = expand(path);
        if (Below(full, expand(installRoot)) is string inApps)
        {
            return AppsFolder + inApps;
        }

        if (path.StartsWith('%'))
        {
            return path;
        }

        foreach (string variable in UserFolders)
        {
            string folder = expand(variable);
            if (folder != variable && Below(full, folder) is string rest)
            {
                return variable + rest;
            }
        }

        return path;
    }

    /// <summary>What follows the folder in the path, starting with its \; null when it isn't below it.</summary>
    internal static string? Below(string path, string folder)
    {
        string f = folder.TrimEnd('\\', '/');
        return f.Length > 0 && path.Length > f.Length && path[f.Length] is '\\' or '/' && path.StartsWith(f, StringComparison.OrdinalIgnoreCase) ? path[f.Length..] : null;
    }
}
