namespace Wintainium.Core.VirusTotal;

/// <summary>Tries a pasted key, and saves it only when VirusTotal accepts it.</summary>
public static class VirusTotalKeyCheck
{
    /// <summary>The person's own key, once signed in.</summary>
    public const string KeyPageUrl = "https://www.virustotal.com/gui/my-apikey";

    /// <summary>
    /// Letters and digits only, and not a GitHub token, which must never be sent to VirusTotal: those have a "_",
    /// or are 40 hexadecimal digits when made before 2021.
    /// </summary>
    public static bool LooksRight(string key) =>
        key is { Length: > 0 and <= 200 } && key.All(char.IsAsciiLetterOrDigit) && !(key.Length == 40 && key.All(char.IsAsciiHexDigit));

    /// <summary>Returns the text to show and whether the key was saved.</summary>
    public static async Task<(string Text, bool Saved)> CheckAndSaveAsync(
        HttpClient http, VirusTotalKeyStore store, VirusTotalLimit limit, string? typed, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(store);
        ArgumentNullException.ThrowIfNull(limit);
        string key = (typed ?? "").Trim();
        if (key.Length == 0)
        {
            return ("No key entered. Nothing was saved.", false);
        }

        if (!LooksRight(key))
        {
            return ("This doesn't look like a VirusTotal key. Copy it again from VirusTotal. Nothing was sent or saved.", false);
        }

        // not held back by the count, which is about the key used until now
        VirusTotalCheck c = await VirusTotalClient.GetReportAsync(http, key, VirusTotalClient.TestFileSha256, cancel).ConfigureAwait(false);
        switch (c.Answer)
        {
            case VirusTotalAnswer.Report:
                store.Save(key);
                limit.NewKey();
                return ("Saved. VirusTotal accepted the key.", true);
            case VirusTotalAnswer.KeyRejected:
                return ("VirusTotal did not accept this key. It may be mistyped or incomplete. Nothing was saved.", false);
            case VirusTotalAnswer.Limited:
                return ("This key's limit is reached, so it can't be checked now. Try again in a minute. Nothing was saved.", false);
            default:
                return ($"{c.Message} Nothing was saved.", false);
        }
    }

    /// <summary>The line under the key box before anything is checked.</summary>
    public static string Status(bool saved) => saved ? "A key is saved. Paste a new one only to replace it." : "";
}
