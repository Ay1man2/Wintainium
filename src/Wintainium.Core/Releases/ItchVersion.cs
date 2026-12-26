using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Json;

namespace Wintainium.Core.Releases;

/// <summary>
/// itch.io's public version check (https://itch.io/docs/butler/pushing): it names the newest build of
/// one upload channel. The game pages themselves are behind a bot check, so they are never read.
/// </summary>
public static partial class ItchVersion
{
    /// <summary>
    /// The channel names developers usually give a Windows build. The check needs the exact name and
    /// can't list them.
    /// </summary>
    public static readonly IReadOnlyList<string> WindowsChannels = ["windows", "win", "win64", "windows-64", "windows-x64", "win32"];

    /// <summary>The addresses to ask for a game page, most usual channel first.</summary>
    public static IReadOnlyList<string> Addresses(string page)
    {
        Match m = PageRegex().Match(page ?? "");
        if (!m.Success)
        {
            throw new LookupException("its address isn't an itch.io game page");
        }

        string target = $"{m.Groups[1].Value}/{m.Groups[2].Value}".ToLowerInvariant();
        return [.. WindowsChannels.Select(c => $"https://api.itch.io/wharf/latest?target={target}&channel_name={c}")];
    }

    /// <summary>
    /// True when another channel name is worth a try: the check refused this one, for anything but the
    /// game itself. The wording for an unknown channel isn't documented, only "invalid game" is.
    /// </summary>
    public static bool IsUnknownChannel(LookupException error)
    {
        ArgumentNullException.ThrowIfNull(error);
        bool refused = error.Status is HttpStatusCode.NotFound or HttpStatusCode.BadRequest
            || (error.Status is HttpStatusCode.OK && error.Body.Length > 0);
        return refused && !error.Body.Contains("invalid game", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>The release in an answer. It holds a version only: no date and no files.</summary>
    public static ReleaseInfo Read(JsonNode? node, string page)
    {
        var answer = node as JsonObject;
        string tag = answer?.GetString("latest") ?? "";
        if (tag.Length == 0)
        {
            // errors can come with a 200; the developer may also not have given the build a version
            throw new LookupException(
                "no version is given for the Windows download",
                HttpStatusCode.OK,
                answer?.GetField("errors")?.ToJsonString() ?? "",
                unreachable: false);
        }

        return new ReleaseInfo { Tag = tag, Page = page, Assets = [], Notes = "" };
    }

    [GeneratedRegex(@"^https://([\w-]+)\.itch\.io/([\w-]+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PageRegex();
}
