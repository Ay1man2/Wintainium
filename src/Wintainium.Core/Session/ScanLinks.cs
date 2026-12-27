using System.Net;
using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>What a link chosen in the Scan window turned out to be.</summary>
/// <param name="Source">The project to follow, or null.</param>
/// <param name="Release">Its latest release, found with the same lookup that a refresh does later.</param>
/// <param name="Website">The https page to open when its version can't be checked; "" otherwise.</param>
/// <param name="Problem">Why the link can't be used; "" when it can.</param>
public sealed record LinkCheck(AddSource? Source, ReleaseInfo? Release, bool Prerelease, string Website, string Problem)
{
    /// <summary>The https page that was accepted, however the link was typed; "" when it can't be used.</summary>
    public string Page => Source?.Page ?? Website;
}

/// <summary>Checks the link of an installed app before it is used: a page is only accepted as a source when its latest release was really found.</summary>
public static class ScanLinks
{
    public const string NotALink = "That isn't a web link. Copy the address of the app's page, starting with https://.";

    /// <summary>Only a cancel throws; anything else that goes wrong is explained in the result.</summary>
    public static async Task<LinkCheck> CheckAsync(string? link, Func<AppEntry, CancellationToken, Task<ReleaseInfo?>> latestRelease, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(latestRelease);
        string text = Links.StripUserInfo((link ?? "").Trim());
        AddSource? source = AddApp.ParseSource(text);
        bool https = Links.IsHttps(text);
        if (source is null || (source.Source == "gitea" && !https))
        {
            return https ? new LinkCheck(null, null, false, text, "") : new LinkCheck(null, null, false, "", NotALink);
        }

        // only sites that are sure to be a code host can say "no releases"; any other address with two parts may be a website
        bool maybeWebsite = source.Source == "gitea" && !new Uri(text).Host.Equals("codeberg.org", StringComparison.OrdinalIgnoreCase);
        string why = "no release was found.";
        bool none = true;
        foreach (bool pre in source.Source == "github" ? new[] { false, true } : [false])
        {
            AppEntry entry = AddApp.NewEntry(source, source.ShortName, pre);
            try
            {
                if (await latestRelease(entry, cancel).ConfigureAwait(false) is ReleaseInfo found)
                {
                    return new LinkCheck(source, found, pre, "", "");
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
            {
                why = AddApp.Explain(ex, entry, known: true);
                if (source.Source == "itch" && GivesNoVersion(ex))
                {
                    return new LinkCheck(null, null, false, source.Url, "");
                }

                none = LookupStatus.IsGone(ex);
                maybeWebsite &= ex is LookupException { Unreachable: false };
                if (!none)
                {
                    break;
                }
            }
        }

        cancel.ThrowIfCancellationRequested();
        return maybeWebsite
            ? new LinkCheck(null, null, false, text, "")
            : new LinkCheck(null, null, false, "", none ? "That page has no releases to follow." : $"Could not read the releases: {why}");
    }

    /// <summary>itch.io answered, but knows no version for a Windows build. Being unreachable or busy isn't that, and neither is a page that is gone.</summary>
    private static bool GivesNoVersion(Exception ex) =>
        ex is LookupException { Unreachable: false, InnerException: null, Status: null or HttpStatusCode.OK or HttpStatusCode.BadRequest }
        && !LookupStatus.IsGone(ex);

    /// <summary>
    /// The entry for an installed app that follows <paramref name="check"/>. When its release has exactly one
    /// setup for this PC, updates run that; otherwise the person picks the file at the first update.
    /// </summary>
    internal static AppEntry Entry(LinkCheck check, string name, string exe, bool hasSetup, Architecture? os = null)
    {
        if (check.Source is not AddSource source)
        {
            return new AppEntry { Name = name, Exe = exe, Source = "manual", Url = check.Website, Update = ["page"] };
        }

        AppEntry def = AddApp.NewEntry(source, name, check.Prerelease);
        def.Exe = exe;
        if (source.Source == "itch")
        {
            def.Update = ["page"];
            return def;
        }

        Architecture pc = os ?? RuntimeInformation.OSArchitecture;
        ReleaseAsset[] setups = [.. (check.Release?.Assets ?? []).Where(a => a.Url.Length > 0 && AssetRanking.RunsHere(a.Name, pc) && SetupFiles.ByName(a.Name) == true && AssetPicker.Matches(a.Name, AddApp.WindowsFiles))];
        if (hasSetup && (setups.Length == 1 ? setups[0] : AssetRanking.Suggested(setups, pc)) is ReleaseAsset setup)
        {
            def.Asset = AddApp.AssetPattern(setup.Name, check.Release!.Tag);
            def.Update = ["installer", "page"];
        }
        else
        {
            def.Update = ["download", "page"];
        }

        return def;
    }
}
