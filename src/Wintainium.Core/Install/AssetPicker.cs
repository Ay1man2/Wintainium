using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>Which file of a release to download (Select-Asset).</summary>
public static class AssetPicker
{
    /// <summary>Added after the first file when it is clearly the best Windows download for this PC.</summary>
    public const string SuggestedMark = "  (suggested)";

    public static ReleaseAsset? Select(AppRow row, IUserPrompts prompts) => Select(row, prompts, out _);

    /// <summary>
    /// Like <see cref="Select(AppRow, IUserPrompts)"/>; <paramref name="cancelled"/> is true when the
    /// person cancelled the "Which file?" question, as opposed to no file matching.
    /// </summary>
    public static ReleaseAsset? Select(AppRow row, IUserPrompts prompts, out bool cancelled)
    {
        cancelled = false;
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(prompts);

        // Some projects host their downloads off GitHub; "downloadUrl" builds the link from the
        // release version, e.g. https://example.org/{version}/app-{version}.zip
        string downloadUrl = row.Entry.DownloadUrl;
        if (downloadUrl.Length > 0 && row.LatestTag.Length > 0)
        {
            return FromTemplate(downloadUrl, row.LatestTag);
        }

        var assets = row.Assets.Where(a => a.Url.Length > 0).ToList();
        string pattern = row.Entry.Asset;
        if (pattern.Length > 0)
        {
            assets = [.. assets.Where(a => Matches(a.Name, pattern))];
        }

        if (assets.Count == 0)
        {
            return null;
        }

        if (assets.Count == 1)
        {
            return assets[0];
        }

        // Best match for this PC first, so it can start selected when it clearly beats the rest; every file stays on the list.
        Architecture os = RuntimeInformation.OSArchitecture;
        IReadOnlyList<ReleaseAsset> ordered = AssetRanking.Order(assets, os);
        string[] items = [.. ordered.Select(a => a.Name)];
        bool suggested = AssetRanking.Suggested(assets, os) is not null;
        if (suggested)
        {
            items[0] += SuggestedMark;
        }

        int? pick = prompts.Choose("Which file?", items, enterPicks: suggested ? 0 : null);
        if (pick is int i && i >= 0 && i < ordered.Count)
        {
            return ordered[i];
        }

        cancelled = true;
        return null;
    }

    /// <summary>The file a "downloadUrl" points to for this release.</summary>
    internal static ReleaseAsset FromTemplate(string downloadUrl, string tag)
    {
        string url = downloadUrl.Replace("{version}", VersionCompare.TagNumber(tag), StringComparison.Ordinal);
        string path = Uri.TryCreate(url, UriKind.Absolute, out Uri? u) ? u.AbsolutePath : url;
        return new ReleaseAsset(Uri.UnescapeDataString(ReleaseSources.FileNameOf(path)), url);
    }

    internal static bool Matches(string name, string pattern)
    {
        try
        {
            return Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(1));
        }
        catch (Exception ex) when (ex is ArgumentException or RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
