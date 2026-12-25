using System.Security.Cryptography;
using System.Text.RegularExpressions;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Install;

/// <summary>The SHA-256 a release publishes for a file, or why it couldn't be used.</summary>
/// <param name="FromSite">True when no checksum file is published and this is what the site itself lists for the file (X-29, X-37).</param>
public sealed record PublishedHash(string From, string? Hash, string? Error, bool FromSite = false);

public enum ChecksumOutcome
{
    Ok,

    /// <summary>Mismatch, unusable checksum file or unreadable download: the caller deletes it.</summary>
    Bad,

    /// <summary>Windows Security took the file meanwhile.</summary>
    Removed,
}

/// <summary>Published checksums (Get-PublishedHash, Test-Checksum).</summary>
public static partial class Checksums
{
    /// <summary>
    /// Finds file.sha256, else a SHA256SUMS / checksums.txt style list, else uses
    /// <paramref name="digest"/>, GitHub's own SHA-256 of the file. Null when there is none.
    /// </summary>
    public static async Task<PublishedHash?> FindAsync(IReadOnlyList<ReleaseAsset> assets, string name, Downloader downloader, string digest = "", CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(assets);
        ArgumentNullException.ThrowIfNull(downloader);
        var all = assets.Where(a => a.Url.Length > 0).ToList();
        ReleaseAsset? sum = all.FirstOrDefault(a => string.Equals(a.Name, name + ".sha256", StringComparison.OrdinalIgnoreCase));
        bool perFile = sum is not null;
        sum ??= all.FirstOrDefault(a => ListName().IsMatch(a.Name));
        if (sum is null)
        {
            return ParseDigest(digest) is string hash ? new PublishedHash(IsSha512(hash) ? "Modrinth" : "GitHub", hash, null, FromSite: true) : null;
        }

        if (!Links.IsHttps(sum.Url))
        {
            return new PublishedHash(sum.Name, null, $"{sum.Name} is not an https link");
        }

        string? text = await downloader.GetTextAsync(sum.Url, cancel).ConfigureAwait(false);
        if (text is null)
        {
            return new PublishedHash(sum.Name, null, $"Could not read {sum.Name}");
        }

        string? line = perFile ? text : text.Split('\n').FirstOrDefault(l => Lists(l, name));
        Match m = line is null ? Match.Empty : Sha256().Match(line);
        return m.Success
            ? new PublishedHash(sum.Name, m.Groups[1].Value.ToLowerInvariant(), null)
            : new PublishedHash(sum.Name, null, $"{sum.Name} does not list this file");
    }

    /// <summary>
    /// Compares a download with its published SHA-256. A checksum file that exists but can't be
    /// used refuses the download (X-03): v0.3.0 went ahead "not verified".
    /// </summary>
    /// <param name="digest">GitHub's own SHA-256 of the file, used when no checksum file is published (X-29).</param>
    /// <param name="freshDigest">
    /// Asks GitHub for that digest again. The known one can be from a saved lookup, and nightly builds
    /// replace their files under the same name, so a mismatch is only believed after asking again.
    /// </param>
    public static async Task<ChecksumOutcome> VerifyAsync(
        IReadOnlyList<ReleaseAsset> assets,
        string name,
        string file,
        InstallContext ctx,
        Downloader downloader,
        string digest = "",
        Func<CancellationToken, Task<string>>? freshDigest = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ILog log = ctx.Log;
        PublishedHash? p = await FindAsync(assets, name, downloader, digest, cancel).ConfigureAwait(false);
        if (p is null)
        {
            log.Write("  No checksum is published for this file, so there was no integrity check.", LogColor.DarkGray);
            return ChecksumOutcome.Ok;
        }

        if (p.Error is not null)
        {
            log.Write($"  {p.Error}, so the integrity check could not be done. Not using the download.", LogColor.Red);
            return ChecksumOutcome.Bad;
        }

        string? actual = null;
        try
        {
            await using var s = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true);
            actual = Convert.ToHexStringLower(IsSha512(p.Hash)
                ? await SHA512.HashDataAsync(s, cancel).ConfigureAwait(false)
                : await SHA256.HashDataAsync(s, cancel).ConfigureAwait(false));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            actual = null;
        }

        if (actual is null)
        {
            // the file vanished or was locked: Windows Security quarantines files a few seconds after they land
            await ctx.Delay(TimeSpan.FromSeconds(2), cancel).ConfigureAwait(false);
            if (!File.Exists(file))
            {
                return ChecksumOutcome.Removed;
            }

            log.Write($"  Could not read {Path.GetFileName(file)} to check it (another program has it locked). Not using it.", LogColor.Red);
            return ChecksumOutcome.Bad;
        }

        if (p.FromSite && actual != p.Hash && freshDigest is not null
            && ParseDigest(await freshDigest(cancel).ConfigureAwait(false)) is string fresh)
        {
            p = p with { Hash = fresh };
        }

        string kind = IsSha512(p.Hash) ? "SHA-512" : "SHA-256";
        string source = p.FromSite ? $"the one {p.From} lists for this file" : $"the published checksum ({p.From})";
        if (actual == p.Hash)
        {
            log.Write($"  {kind} matches {source}.", LogColor.Green);
            return ChecksumOutcome.Ok;
        }

        log.Write($"  {kind} does NOT match {source}. The download was deleted.", LogColor.Red);
        log.Write($"    expected {p.Hash}", LogColor.Red);
        log.Write($"    got      {actual}", LogColor.Red);
        return ChecksumOutcome.Bad;
    }

    private static bool IsSha512(string? hash) => hash?.Length == 128;

    /// <summary>The hash in "sha256:&lt;hex&gt;" or "sha512:&lt;hex&gt;", or null for anything else (no digest, another algorithm).</summary>
    internal static string? ParseDigest(string digest)
    {
        Match m = Sha256Digest().Match(digest);
        return m.Success ? m.Groups[1].Value.ToLowerInvariant() : null;
    }

    /// <summary>
    /// True when a checksum-list line names exactly this file, as a whole field: "hash  name",
    /// "hash *name", "SHA256 (name) = hash" or "name: hash", with or without a folder in front.
    /// A substring is not enough: app.zip must not match the line for myapp.zip (the download is
    /// deleted on a mismatch).
    /// </summary>
    internal static bool Lists(string line, string name)
    {
        // the name as the end of the line, so names with spaces work too
        string t = line.TrimEnd('\r', ' ', '\t');
        if (t.EndsWith(name, StringComparison.OrdinalIgnoreCase))
        {
            int before = t.Length - name.Length - 1;
            if (before < 0 || t[before] is ' ' or '\t' or '*' or '/' or '\\')
            {
                return true;
            }
        }

        foreach (string field in line.Split([' ', '\t', '\r'], StringSplitOptions.RemoveEmptyEntries))
        {
            string f = field.TrimStart('*', '(').TrimEnd(')', ':', ',');
            int slash = f.LastIndexOfAny(['/', '\\']);
            if (slash >= 0)
            {
                f = f[(slash + 1)..];
            }

            if (string.Equals(f, name, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    [GeneratedRegex(@"^(sha256sums|checksums?|sha256|hashes)(\.txt|\.sha256)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ListName();

    [GeneratedRegex(@"\A(?:sha256:(?=.{64}\z)|sha512:(?=.{128}\z))([0-9a-f]+)\z", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256Digest();

    [GeneratedRegex(@"\b([0-9a-f]{64})\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Sha256();
}
