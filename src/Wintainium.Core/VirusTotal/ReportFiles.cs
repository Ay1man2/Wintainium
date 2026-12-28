using System.Runtime.InteropServices;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.VirusTotal;

/// <summary>A file of an app's latest release that can be looked up.</summary>
public sealed record ReportFile(string Name, string Sha256);

/// <summary>Which file of a release a check is about: the one an update would get, as in <see cref="AssetPicker"/>.</summary>
public static class ReportFiles
{
    /// <summary>
    /// One file, or several when only the person knows which one they use. None when there is no file for this
    /// PC with a SHA-256, which only GitHub lists.
    /// </summary>
    public static IReadOnlyList<ReportFile> Of(AppRow row, Architecture? os = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Entry.DownloadUrl.Length > 0 || !row.Assets.Any(a => a.Digest.Length > 0))
        {
            return []; // a "downloadUrl" file isn't one of the release's own
        }

        Architecture pc = os ?? RuntimeInformation.OSArchitecture;
        string pattern = row.Entry.Asset;
        List<ReleaseAsset> assets = [.. row.Assets.Where(a => a.Url.Length > 0 && (pattern.Length == 0 || AssetPicker.Matches(a.Name, pattern)))];
        if (assets.Count > 1)
        {
            assets = AssetRanking.Suggested(assets, pc) is ReleaseAsset best
                ? [best]
                : [.. AssetRanking.Order(assets, pc).Where(a => AssetRanking.RunsHere(a.Name, pc))];
        }

        return [.. assets.Select(a => (a.Name, Hash: Checksums.ParseDigest(a.Digest))).Where(a => a.Hash is not null).Select(a => new ReportFile(a.Name, a.Hash!))];
    }
}
