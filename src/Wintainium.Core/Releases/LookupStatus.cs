using System.Net;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;

namespace Wintainium.Core.Releases;

/// <summary>Status texts shown in the grid (as v0.3.0 shows them, plus the last two).</summary>
public static class Statuses
{
    public const string Update = "UPDATE";
    public const string UpToDate = "up to date";
    public const string TokenRejected = "token rejected";
    public const string RateLimited = "rate limited";
    public const string SiteBusy = "site busy";
    public const string LookupFailed = "lookup failed";
    public const string ExeNotFound = "exe not found";
    /// <summary>A "manual" app: nothing tells its latest version, so it is never an update and never "up to date" (X-39).</summary>
    public const string CantTrack = "can't track";

    /// <summary>There is a newer release, but all its programs are for other systems (X-57).</summary>
    public const string NoWindowsFile = "no Windows file";

    /// <summary>There is an update, but the user skipped that version (X-28).</summary>
    public const string Skipped = "skipped";

    /// <summary>The user paused this app's updates: no release is offered until they resume them (X-70).</summary>
    public const string Paused = "paused";

    /// <summary>Being looked up now, with no saved answer to show meanwhile.</summary>
    public const string Checking = "checking...";
}

/// <summary>
/// Turns a failed lookup into a status (Get-LookupStatus). Only GitHub lookups use the token, so
/// only they can be "token rejected" or "rate limited"; other sites that refuse or time out are
/// "site busy".
/// </summary>
public static partial class LookupStatus
{
    public static string For(Exception error, AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(error);
        ArgumentNullException.ThrowIfNull(app);
        var lx = error as LookupException;
        string why = $"{error.Message} {lx?.Body}";
        int code = lx?.Status is HttpStatusCode s ? (int)s : 0;
        if (code == 0)
        {
            Match m = CodeRegex().Match(why);
            if (m.Success)
            {
                code = int.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture);
            }
        }

        if (string.Equals(app.Source, "github", StringComparison.OrdinalIgnoreCase))
        {
            if (code == 401 || why.Contains("Bad credentials", StringComparison.OrdinalIgnoreCase))
            {
                return Statuses.TokenRejected;
            }

            if (code is 403 or 429 || why.Contains("rate limit", StringComparison.OrdinalIgnoreCase))
            {
                return Statuses.RateLimited;
            }

            return Statuses.LookupFailed;
        }

        if (code is 403 or 429 or 502 or 503 or 504 || lx?.Unreachable == true || UnreachableRegex().IsMatch(why))
        {
            return Statuses.SiteBusy;
        }

        return Statuses.LookupFailed;
    }

    /// <summary>
    /// The site answered that the project or its release isn't there (any more). That isn't a passing
    /// problem, so a saved answer must not go on saying "up to date".
    /// </summary>
    public static bool IsGone(Exception error) =>
        error is LookupException { Unreachable: false } lx
        && (lx.Status is HttpStatusCode.NotFound or HttpStatusCode.Gone or HttpStatusCode.UnavailableForLegalReasons
            || lx.Body.Contains("invalid game", StringComparison.OrdinalIgnoreCase)); // itch.io's words

    /// <summary>
    /// What went wrong, for the log, to be read after the site's name: "refused the check (403)". A site
    /// that couldn't be reached "didn't answer"; without an HTTP status it is the error's own text.
    /// </summary>
    public static string Explain(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        var lx = error as LookupException;
        if (lx?.Unreachable == true)
        {
            return "didn't answer";
        }

        if (lx?.Status is HttpStatusCode s && (int)s >= 400)
        {
            return (int)s switch
            {
                401 or 403 => $"refused the check ({(int)s})",
                404 => "has no such release or project (404)",
                429 => "asks for fewer checks for now (429)",
                >= 500 => $"has a problem of its own ({(int)s})",
                _ => $"answered with an error ({(int)s})",
            };
        }

        string text = WhitespaceRegex().Replace(error.Message, " ").Trim();
        return "gave an error: " + (text.Length > 200 ? text[..200] + "..." : text);
    }

    [GeneratedRegex(@"\s+")]
    private static partial Regex WhitespaceRegex();

    [GeneratedRegex(@"\b([45]\d\d)\b")]
    private static partial Regex CodeRegex();

    [GeneratedRegex("timed out|Unable to connect|could not be resolved|connection was closed", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UnreachableRegex();
}
