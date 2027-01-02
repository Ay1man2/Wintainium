using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>The file for an update, or null when there is none or the person cancelled the question.</summary>
/// <param name="Cancelled">The person cancelled the question, as opposed to no file matching.</param>
/// <param name="NewRule">The rule that finds the file the person picked, to save once the update worked (X-56); "" when there is nothing to save.</param>
public sealed record PickedFile(ReleaseAsset? File, bool Cancelled = false, string NewRule = "");

/// <summary>Which file of a release to download (Select-Asset).</summary>
public static class AssetPicker
{
    /// <summary>Added after the first file when it is clearly the best Windows download for this PC.</summary>
    public const string SuggestedMark = "  (suggested)";

    public static ReleaseAsset? Select(AppRow row, IUserPrompts prompts) => Pick(row, prompts).File;

    /// <summary>
    /// The file for an update. Asks when the release doesn't make it clear, also when the file the entry's
    /// rule was made for has another name now (X-55). A file for another system is never taken by itself (X-57).
    /// </summary>
    public static PickedFile Pick(AppRow row, IUserPrompts prompts, ILog? log = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(prompts);

        // Some projects host their downloads off GitHub; "downloadUrl" builds the link from the
        // release version, e.g. https://example.org/{version}/app-{version}.zip
        string downloadUrl = row.Entry.DownloadUrl;
        if (downloadUrl.Length > 0 && row.LatestTag.Length > 0)
        {
            return new PickedFile(FromTemplate(downloadUrl, row.LatestTag));
        }

        Architecture os = RuntimeInformation.OSArchitecture;
        FileMatch match = FileMatch.Find(row.Entry, row.Assets, os);
        if (match.Files.Count == 0)
        {
            return new PickedFile(null);
        }

        if (match.Files.Count == 1 && match.By != FoundBy.Guess)
        {
            if (match.By == FoundBy.SameName)
            {
                log?.Write($"  The file is called {match.Files[0].Name} now.");
            }

            return new PickedFile(match.Files[0]);
        }

        // Best match for this PC first, so it can start selected when it clearly beats the rest; every file stays on the list.
        IReadOnlyList<ReleaseAsset> ordered = match.By == FoundBy.Guess ? match.Files : AssetRanking.Order(match.Files, os);
        if (match.Suggested is ReleaseAsset first)
        {
            ordered = [first, .. ordered.Where(a => a != first)];
        }

        string[] items = [.. ordered.Select(a => a.Name)];
        bool suggested = match.Suggested is not null;
        if (suggested)
        {
            items[0] += SuggestedMark;
        }

        string title = "Which file?";
        if (match.By == FoundBy.Guess)
        {
            title = $"The file for {row.App} has a new name. Which one is it?";
            if (FileRules.NameOf(row.Entry.Asset, "...") is string was)
            {
                log?.Write($"  Until now: {was}");
            }
        }

        log?.Write("  Wintainium remembers your answer. You can change it in Edit.");
        if (prompts.Choose(title, items, enterPicks: suggested ? 0 : null) is not int i || i < 0 || i >= ordered.Count)
        {
            return new PickedFile(null, Cancelled: true);
        }

        string rule = FileRules.For(ordered[i], row.LatestTag, row.Assets);
        return new PickedFile(ordered[i], NewRule: rule == row.Entry.Asset ? "" : rule);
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
