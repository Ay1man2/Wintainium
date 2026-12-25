using System.Text.RegularExpressions;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Install;

/// <summary>
/// Windows Security removed a file: explain, and offer the safe ways to check it
/// (Show-QuarantineHelp). This never restores files, allows threats or adds exclusions: that
/// stays the user's decision.
/// </summary>
public static partial class QuarantineHelp
{
    public const string VirusTotalBase = "https://www.virustotal.com/gui/file/";
    public const string FalsePositiveForm = "https://www.microsoft.com/en-us/wdsi/filesubmission";

    /// <param name="digest">The digest known for the file; "" when there is none.</param>
    /// <param name="currentDigest">
    /// Asks GitHub for the digest as it is now. The known one can be from a saved lookup, and its hash
    /// would then be that of an older file: a clean VirusTotal result must not be about another file.
    /// Not called when a checksum file is published or no digest is known.
    /// </param>
    public static async Task ShowAsync(
        IReadOnlyList<ReleaseAsset> assets,
        string name,
        InstallContext ctx,
        Downloader downloader,
        string digest = "",
        Func<CancellationToken, Task<string>>? currentDigest = null,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(ctx);
        ILog log = ctx.Log;
        log.Write($"  Windows Security removed {name}.", LogColor.Red);
        try
        {
            ThreatDetection? det = ctx.Threats?.FindRecent(name);
            if (det is not null)
            {
                log.Write($"  Detection: {det.ThreatName} (threat ID {det.ThreatId})", LogColor.Red);
                if (GenericDetection().IsMatch(det.ThreatName))
                {
                    log.Write("  That is a generic machine-learning detection, which small unsigned tools often trigger.", LogColor.Yellow);
                    log.Write("  It is not proof either way.", LogColor.Yellow);
                }
            }
        }
        catch (UnauthorizedAccessException)
        {
            log.Write("  (Run as administrator to see the detection name here.)", LogColor.DarkGray);
        }
        catch (Exception ex) when (ex is System.Text.Json.JsonException or System.ComponentModel.Win32Exception or InvalidOperationException or IOException or AggregateException)
        {
            // the detection name is extra; the help below matters more
            log.Write("  (Could not read the detection name from Windows Security.)", LogColor.DarkGray);
        }

        log.Write("  Do not use \"Allow on device\": it allows the threat ID, which for a generic detection", LogColor.Yellow);
        log.Write("  also covers unrelated files. Avoid folder exclusions for the same reason.", LogColor.Yellow);
        PublishedHash? p = await Checksums.FindAsync(assets, name, downloader, digest, cancel).ConfigureAwait(false);
        if (p is { FromSite: true } && currentDigest is not null)
        {
            p = p with { Hash = Checksums.ParseDigest(await currentDigest(cancel).ConfigureAwait(false)) };
        }

        if (p?.Hash is not null)
        {
            // VirusTotal doesn't look files up by SHA-512
            bool sha512 = p.Hash.Length == 128;
            log.Write($"  Published {(sha512 ? "SHA-512" : "SHA-256")} ({p.From}): {p.Hash}");
            if (!sha512 && ctx.Prompts.Confirm("Look this hash up on VirusTotal (no upload needed)?"))
            {
                WebPage.Open(VirusTotalBase + p.Hash, ctx.Shell, log);
            }
        }

        if (ctx.Prompts.Confirm("Open Microsoft's form to report a false positive?"))
        {
            WebPage.Open(FalsePositiveForm, ctx.Shell, log);
        }
    }

    [GeneratedRegex("!ml$|Wacatac", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex GenericDetection();
}
