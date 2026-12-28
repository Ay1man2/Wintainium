using System.Net;
using System.Text.Json;

namespace Wintainium.Core.VirusTotal;

/// <summary>
/// Asks VirusTotal's public API (v3) for the report on a file by its SHA-256. Files are never uploaded.
/// The key goes into a header of requests to www.virustotal.com only, so the <see cref="HttpClient"/> must
/// not follow redirects: .NET would send that header on to wherever one points.
/// </summary>
public static class VirusTotalClient
{
    public const string FilesUrl = "https://www.virustotal.com/api/v3/files/";

    /// <summary>The EICAR test file, which VirusTotal always has a report on: checks a key.</summary>
    public const string TestFileSha256 = "275a021bbfb6489e54d471899f7db9d1663fc695ec2fe2a2c4538aabf651fd0f";

    public const string NetworkMessage = "Could not reach VirusTotal. Check your internet connection and try again.";

    public const string UnreadableMessage = "VirusTotal's answer could not be read. Try again later.";

    /// <summary>How long a request may take before it counts as a network problem.</summary>
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    /// <summary>A client for this class. The window's other requests follow redirects, which these must not.</summary>
    public static HttpClient NewHttpClient() => new(new SocketsHttpHandler { AllowAutoRedirect = false })
    {
        Timeout = System.Threading.Timeout.InfiniteTimeSpan,
    };

    /// <summary>
    /// Throws <see cref="OperationCanceledException"/> only when <paramref name="cancel"/> was cancelled.
    /// <see cref="VirusTotalAnswer.Limited"/> comes without a time: VirusTotal doesn't say how long to wait.
    /// </summary>
    public static async Task<VirusTotalCheck> GetReportAsync(HttpClient http, string key, string sha256, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(http);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancel);
        timeout.CancelAfter(Timeout);
        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, FilesUrl + sha256);
            req.Headers.UserAgent.ParseAdd("Wintainium");
            req.Headers.Add("x-apikey", key);
            using HttpResponseMessage resp = await http.SendAsync(req, timeout.Token).ConfigureAwait(false);
            return resp.StatusCode switch
            {
                HttpStatusCode.OK => Read(await resp.Content.ReadAsStringAsync(timeout.Token).ConfigureAwait(false)),
                HttpStatusCode.NotFound => new(VirusTotalAnswer.Report, VirusTotalReport.None),
                HttpStatusCode.Unauthorized => new(VirusTotalAnswer.KeyRejected),
                HttpStatusCode.TooManyRequests => new(VirusTotalAnswer.Limited),
                _ => Failed($"VirusTotal can't answer right now (HTTP {(int)resp.StatusCode}). Try again later."),
            };
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException)
        {
            return Failed(NetworkMessage);
        }
    }

    private static VirusTotalCheck Failed(string message) => new(VirusTotalAnswer.Failed, Message: message);

    private static VirusTotalCheck Read(string body)
    {
        try
        {
            using JsonDocument doc = JsonDocument.Parse(body);
            JsonElement attributes = doc.RootElement.GetProperty("data").GetProperty("attributes");
            if (!attributes.TryGetProperty("last_analysis_stats", out JsonElement stats))
            {
                return new(VirusTotalAnswer.Report, VirusTotalReport.None); // known, but not scanned yet
            }

            // timeouts, failures and unsupported file types are no verdict, so they don't count
            int flagged = Count("malicious") + Count("suspicious");
            int engines = flagged + Count("harmless") + Count("undetected");
            DateTime? scanned = attributes.TryGetProperty("last_analysis_date", out JsonElement d) && d.TryGetInt64(out long s) && s is > 0 and < 253402300800
                ? DateTimeOffset.FromUnixTimeSeconds(s).UtcDateTime
                : null;
            return new(VirusTotalAnswer.Report, engines > 0 ? new VirusTotalReport(flagged, engines, scanned) : VirusTotalReport.None);

            int Count(string name) => stats.TryGetProperty(name, out JsonElement n) ? Math.Clamp(n.GetInt32(), 0, 10_000) : 0;
        }
        catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
        {
            return Failed(UnreadableMessage);
        }
    }
}
