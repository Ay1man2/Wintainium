namespace Wintainium.Core.Releases;

/// <summary>A file attached to a release (browser_download_url in GitHub's API).</summary>
/// <param name="Digest">What the site itself lists for the file: GitHub "sha256:&lt;hex&gt;" (X-29), Modrinth "sha512:&lt;hex&gt;" (X-37); "" when not given.</param>
public sealed record ReleaseAsset(string Name, string Url, string Digest = "");

/// <summary>The latest release of an app as a source reported it.</summary>
public sealed record ReleaseInfo
{
    public string Tag { get; init; } = "";

    /// <summary>Release date in UTC, when known.</summary>
    public DateTime? Date { get; init; }

    public string Page { get; init; } = "";

    public IReadOnlyList<ReleaseAsset> Assets { get; init; } = [];

    public string Notes { get; init; } = "";
}
