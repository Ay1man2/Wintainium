using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Logging;
using Wintainium.Core.Token;

namespace Wintainium.Core.Session;

/// <summary>What the setup wizard says and saves (Show-SetupWizard, Complete-Wizard), kept out of the window so it is tested.</summary>
public static class SetupSteps
{
    public static string StepLabel(int page, int pages) => $"Step {page} of {pages}";

    /// <summary>N-04: the line under the token box before anything is checked.</summary>
    public static string TokenStatus(bool saved, DateTime? expires)
    {
        if (!saved)
        {
            return "";
        }

        string until = expires is DateTime e ? "expires " + e.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "no expiry date recorded";
        return $"A token is saved ({until}). Paste a new one only to replace it.";
    }

    /// <summary>N-04: checks a pasted token and saves it only when it is safe. Returns the text to show and whether it was saved.</summary>
    public static async Task<(string Text, bool Saved)> CheckAndSaveTokenAsync(HttpClient http, TokenStore store, string? token, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        if (IsVirusTotalKey((token ?? "").Trim()))
        {
            return ("This looks like a VirusTotal key, which goes in the box below. Nothing was sent or saved.", false);
        }

        TokenCheckResult t = await GitHubTokenCheck.CheckAsync(http, token, cancel).ConfigureAwait(false);
        if (!t.Ok || !t.Safe)
        {
            return ($"{t.Message} Nothing was saved.", false);
        }

        store.Save(token!, t.Expires);
        string until = t.Expires is DateTime e ? $"It expires {e.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}." : "It has no expiry date.";
        return ($"Saved. {t.Message} GitHub now allows {t.Limit} lookups an hour. {until}", true);
    }

    /// <summary>64 hexadecimal digits: no GitHub token looks like that, and it must not be sent to GitHub.</summary>
    private static bool IsVirusTotalKey(string text) => text.Length == 64 && text.All(char.IsAsciiHexDigit);

    /// <summary>N-05: the line under Scan this PC once the scan window closed.</summary>
    public static string ScanResult(int added) => added > 0
        ? $"Added {added} app{(added != 1 ? "s" : "")} to your list. Click Next."
        : "Nothing added. You can scan again any time with Scan in the main window.";

    /// <summary>X-54: the line under Import app list once its box closed.</summary>
    public static string ImportResult(int added) => added > 0
        ? $"Added {ListExport.Count(added)} to your list."
        : "Nothing added. You can import a list any time with More > Import app list.";

    /// <summary>
    /// N-07: saves the folders (empty boxes keep the current ones) and setupDone, and logs it.
    /// Returns the folders saved.
    /// </summary>
    public static (string InstallRoot, string DownloadDir) Finish(AppSession session, string? installBox, string? downloadBox)
    {
        ArgumentNullException.ThrowIfNull(session);
        (string inst, string dl) = SaveFolders(session, installBox, downloadBox, done: true);
        session.Log.Write($"Setup saved. New apps go to {inst}, downloads to {dl}.", LogColor.Green);
        return (inst, dl);
    }

    /// <summary>Saves the folders alone, before the import step installs apps into them.</summary>
    public static (string InstallRoot, string DownloadDir) SaveFolders(AppSession session, string? installBox, string? downloadBox, bool done = false)
    {
        ArgumentNullException.ThrowIfNull(session);
        string inst = (installBox ?? "").Trim();
        string dl = (downloadBox ?? "").Trim();
        if (inst.Length == 0)
        {
            inst = session.InstallRoot;
        }

        if (dl.Length == 0)
        {
            dl = session.DownloadDir;
        }

        var values = new Dictionary<string, JsonNode?> { ["installRoot"] = inst, ["downloadDir"] = dl };
        if (done)
        {
            values["setupDone"] = true;
        }

        session.Settings.Save(values);
        return (inst, dl);
    }

    /// <summary>N-08: closing or cancelling still counts as seen, so the wizard doesn't open on every start.</summary>
    public static void MarkSeen(AppSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (!session.Settings.SetupDone)
        {
            session.Settings.Save("setupDone", true);
        }
    }
}
