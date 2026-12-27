using System.Text.Json.Nodes;
using Wintainium.Core.Json;

namespace Wintainium.Core.Releases;

/// <summary>
/// ES-DE moved away from GitLab: its project there is a mirror whose release list is closed (403), but
/// the mirror still carries the release file ES-DE itself checks. Entries keep their GitLab address.
/// </summary>
public static class EsDeRelease
{
    public const string OldApi = "https://gitlab.com/api/v4/projects/es-de%2Femulationstation-de/releases/permalink/latest";
    public const string FileUrl = "https://gitlab.com/api/v4/projects/es-de%2Femulationstation-de/repository/files/latest_release.json/raw?ref=master";
    public const string Page = "https://es-de.org/";

    public static bool IsOldApi(string? api) => string.Equals(api, OldApi, StringComparison.OrdinalIgnoreCase);

    /// <summary>The newest stable release. The tag gets the "v" GitLab's tags have, so saved tags still match.</summary>
    public static ReleaseInfo Read(JsonNode? node)
    {
        var stable = (node as JsonObject)?.GetField("stable") as JsonObject;
        string version = stable?.GetString("version") ?? "";
        if (stable is null || version.Length == 0)
        {
            throw new LookupException("no release found");
        }

        var assets = new List<ReleaseAsset>();
        foreach (JsonObject p in (stable.GetField("packages") as JsonArray ?? []).OfType<JsonObject>())
        {
            string name = p.GetString("filename");
            string url = p.GetString("url");
            if (name.Length > 0 && url.Length > 0)
            {
                assets.Add(new ReleaseAsset(name, url));
            }
        }

        return new ReleaseInfo
        {
            Tag = "v" + version,
            Date = JsonFiles.ReadUtcDate(stable.GetField("date")),
            Page = Page,
            Assets = assets,
            Notes = "",
        };
    }
}
