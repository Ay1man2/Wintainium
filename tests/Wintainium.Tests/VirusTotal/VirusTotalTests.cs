using System.Globalization;
using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Core.VirusTotal;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.VirusTotal;

/// <summary>X-45: the VirusTotal column, its boxes and the key in Setup.</summary>
public sealed class VirusTotalTests : IDisposable
{
    private const string Key = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";
    private const string TestFile = VirusTotalClient.FilesUrl + VirusTotalClient.TestFileSha256;

    private static readonly string HashA = new('a', 64);
    private static readonly string HashB = new('b', 64);
    private static readonly DateTimeOffset Noon = new(2026, 12, 28, 12, 0, 0, TimeSpan.Zero);

    private readonly TempDir dir = new();
    private readonly FakeHttp http = new();
    private readonly HttpClient client;
    private readonly MemoryLog log = new();
    private readonly FakeClock clock = new(Noon);
    private readonly VirusTotalKeyStore keys;
    private readonly VirusTotalReports reports;

    public VirusTotalTests()
    {
        client = http.Client();
        keys = new VirusTotalKeyStore(dir.File("wintainium-virustotal.xml"), new FakeProtector());
        reports = new VirusTotalReports(client, keys, clock, log);
    }

    public void Dispose()
    {
        client.Dispose();
        http.Dispose();
        dir.Dispose();
    }

    private static string Url(string hash) => VirusTotalClient.FilesUrl + hash;

    private static string Report(int malicious, int suspicious = 0, int undetected = 60, int harmless = 0, long date = 1797811200) =>
        $$"""
        { "data": { "type": "file", "attributes": { "last_analysis_date": {{date}}, "last_analysis_stats": {
          "malicious": {{malicious}}, "suspicious": {{suspicious}}, "undetected": {{undetected}}, "harmless": {{harmless}},
          "timeout": 2, "confirmed-timeout": 1, "failure": 3, "type-unsupported": 9 } } } }
        """;

    private static ReleaseAsset File(string name, string? hash) => new(name, "https://dl.example/" + name, hash is null ? "" : "sha256:" + hash);

    private static AppRow Row(IReadOnlyList<ReleaseAsset> assets, string more = "")
    {
        var e = new AppEntry(JsonNode.Parse($$"""{ "name": "App", "exe": "a.exe"{{more}} }""")!.AsObject());
        return new AppRow { Entry = e, Status = Statuses.Update, Installed = "1.0", Latest = "2.0", Released = "", Methods = ["zip"], Page = "", Exe = "a.exe", Assets = assets };
    }

    private static ReportFile FileA => new("a.zip", HashA);

    private Task<VirusTotalCheck> Check(ReportFile file) => reports.CheckAsync(file, [file], () => { });

    // ---- which file ----

    [Fact]
    public void The_file_is_the_one_an_update_would_get()
    {
        ReleaseAsset[] assets = [File("app-linux.tar.gz", HashB), File("app-win-x64.zip", HashA), File("app-win-x64.pdb", HashB)];
        Assert.Equal([new ReportFile("app-win-x64.zip", HashA)], ReportFiles.Of(Row(assets), Architecture.X64));
        Assert.Equal([new ReportFile("app-linux.tar.gz", HashB)], ReportFiles.Of(Row(assets, """, "asset": "linux" """), Architecture.X64));
    }

    [Fact]
    public void Files_that_fit_equally_well_are_all_offered()
    {
        ReleaseAsset[] assets = [File("app-setup.exe", HashA), File("app-portable.exe", HashB), File("app-linux.AppImage", HashA)];
        Assert.Equal(["app-setup.exe", "app-portable.exe"], ReportFiles.Of(Row(assets), Architecture.X64).Select(f => f.Name));
    }

    [Fact]
    public void Nothing_to_look_up_without_a_sha256()
    {
        Assert.Empty(ReportFiles.Of(Row([]), Architecture.X64));
        Assert.Empty(ReportFiles.Of(Row([File("app.zip", null)]), Architecture.X64));
        Assert.Empty(ReportFiles.Of(Row([new ReleaseAsset("app.zip", "https://dl.example/app.zip", "md5:abc")]), Architecture.X64));

        // the best file has none: the score of another one would mislead
        Assert.Empty(ReportFiles.Of(Row([File("app-win-x64.zip", null), File("app-linux.tar.gz", HashA)]), Architecture.X64));

        // "downloadUrl" is another file than the release's own
        Assert.Empty(ReportFiles.Of(Row([File("app.zip", HashA)], """, "downloadUrl": "https://example.org/{version}.zip" """), Architecture.X64));
    }

    // ---- the request ----

    [Fact]
    public async Task Report_is_asked_for_by_hash_with_the_key_in_a_header()
    {
        http.OnJson(Url(HashA), Report(malicious: 1, suspicious: 1, undetected: 60, harmless: 5));
        VirusTotalCheck c = await VirusTotalClient.GetReportAsync(client, Key, HashA);
        Assert.Equal(VirusTotalAnswer.Report, c.Answer);
        Assert.Equal(new VirusTotalReport(2, 67, new DateTime(2026, 12, 21, 0, 0, 0, DateTimeKind.Utc)), c.Report); // timeouts and the like don't count
        HttpRequestMessage req = Assert.Single(http.Requests);
        Assert.Equal(HttpMethod.Get, req.Method);
        Assert.Null(req.Content);
        Assert.Equal("https://www.virustotal.com/api/v3/files/" + HashA, req.RequestUri!.AbsoluteUri);
        Assert.Equal([Key], req.Headers.GetValues("x-apikey"));
        Assert.Null(req.Headers.Authorization);
    }

    [Fact]
    public async Task Answers_without_a_score()
    {
        http.OnStatus(Url(HashA), HttpStatusCode.NotFound);
        Assert.False((await VirusTotalClient.GetReportAsync(client, Key, HashA)).Report!.Exists);

        // known, but not scanned yet
        http.OnJson(Url(HashB), """{ "data": { "attributes": { } } }""");
        Assert.False((await VirusTotalClient.GetReportAsync(client, Key, HashB)).Report!.Exists);
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, VirusTotalAnswer.KeyRejected)]
    [InlineData(HttpStatusCode.TooManyRequests, VirusTotalAnswer.Limited)]
    [InlineData(HttpStatusCode.Forbidden, VirusTotalAnswer.Failed)]
    [InlineData(HttpStatusCode.Redirect, VirusTotalAnswer.Failed)]
    [InlineData(HttpStatusCode.ServiceUnavailable, VirusTotalAnswer.Failed)]
    public async Task Refusals(HttpStatusCode status, VirusTotalAnswer expected)
    {
        http.OnStatus(Url(HashA), status);
        VirusTotalCheck c = await VirusTotalClient.GetReportAsync(client, Key, HashA);
        Assert.Equal(expected, c.Answer);
        Assert.Null(c.Report);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("[]")]
    [InlineData("""{ "data": null }""")]
    [InlineData("""{ "data": { "attributes": { "last_analysis_stats": { "malicious": "0", "undetected": 60 } } } }""")]
    [InlineData("""{ "data": { "attributes": { "last_analysis_stats": { "malicious": 99999999999, "undetected": 60 } } } }""")]
    public async Task Answer_that_makes_no_sense_is_no_score(string body)
    {
        http.OnJson(Url(HashA), body);
        VirusTotalCheck c = await VirusTotalClient.GetReportAsync(client, Key, HashA);
        Assert.Equal((VirusTotalAnswer.Failed, VirusTotalClient.UnreadableMessage), (c.Answer, c.Message));
    }

    [Fact]
    public async Task Network_trouble_is_said_so()
    {
        http.OnThrow(Url(HashA), new HttpRequestException("no route"));
        VirusTotalCheck c = await VirusTotalClient.GetReportAsync(client, Key, HashA);
        Assert.Equal((VirusTotalAnswer.Failed, VirusTotalClient.NetworkMessage), (c.Answer, c.Message));
    }

    /// <summary>.NET passes own headers on when it follows a redirect, so the key's client must not follow any.</summary>
    [Fact]
    public async Task Redirects_are_not_followed()
    {
        using var server = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
        server.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)server.LocalEndpoint).Port}/";
        Task answer = Task.Run(async () =>
        {
            using System.Net.Sockets.TcpClient c = await server.AcceptTcpClientAsync();
            System.Net.Sockets.NetworkStream s = c.GetStream();
            await s.ReadAtLeastAsync(new byte[4096], 1);
            await s.WriteAsync(System.Text.Encoding.ASCII.GetBytes($"HTTP/1.1 302 Found\r\nLocation: {url}other\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"));
        });
        using HttpClient own = VirusTotalClient.NewHttpClient();
        using HttpResponseMessage resp = await own.GetAsync(new Uri(url));
        await answer;
        Assert.Equal(HttpStatusCode.Redirect, resp.StatusCode);
    }

    // ---- the limits ----

    [Fact]
    public void Four_checks_a_minute()
    {
        var limit = new VirusTotalLimit(clock);
        Assert.Null(limit.Take());
        clock.Now += TimeSpan.FromSeconds(18);
        Assert.All(Enumerable.Range(0, 3), _ => Assert.Null(limit.Take()));
        Assert.Equal(new LimitReached(Noon.AddMinutes(1), Daily: false), limit.Take());

        clock.Now = Noon.AddMinutes(1);
        Assert.Null(limit.Take()); // the first one is a minute ago
        Assert.Equal(Noon.AddSeconds(78), limit.Take()!.Until);
    }

    [Fact]
    public void Five_hundred_checks_a_day()
    {
        var limit = new VirusTotalLimit(clock);
        for (int i = 0; i < 500; i++)
        {
            Assert.Null(limit.Take());
            clock.Now += TimeSpan.FromSeconds(20);
        }

        var midnight = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(new LimitReached(midnight, Daily: true), limit.Take());
        clock.Now = midnight;
        Assert.Null(limit.Take());
    }

    [Fact]
    public void Refused_by_VirusTotal_waits_a_minute_then_until_the_next_day()
    {
        var limit = new VirusTotalLimit(clock);
        Assert.Null(limit.Take());
        Assert.Null(limit.Take());
        LimitReached first = limit.Refused();
        Assert.Equal(new LimitReached(Noon.AddMinutes(1), Daily: false, Refused: true), first);
        Assert.Equal(first, limit.Refused()); // the other check that was under way
        Assert.Equal(first, limit.Take());

        clock.Now = Noon.AddMinutes(1);
        Assert.Null(limit.Take());
        Assert.True(limit.Refused().Daily);

        limit.NewKey();
        Assert.Null(limit.Take());
        limit.Answered();
        Assert.False(limit.Refused().Daily);
    }

    [Theory]
    [InlineData("2026-12-28T01:00:00Z", "2026-12-28T09:00:00Z")]
    [InlineData("2026-12-28T23:58:00Z", "2026-12-29T00:02:00Z")]
    public void Refusals_hours_or_a_day_apart_are_both_the_minute_limit(string first, string second)
    {
        var limit = new VirusTotalLimit(clock);
        foreach (string at in new[] { first, second })
        {
            clock.Now = DateTimeOffset.Parse(at, CultureInfo.InvariantCulture);
            Assert.Null(limit.Take());
            Assert.Equal(new LimitReached(clock.Now.AddMinutes(1), Daily: false, Refused: true), limit.Refused());
        }
    }

    // ---- a check ----

    [Fact]
    public async Task Without_a_key_nothing_is_sent()
    {
        Assert.Equal(VirusTotalAnswer.NoKey, (await Check(FileA)).Answer);
        Assert.Empty(http.Requests);
        Assert.Empty(log.Lines);
    }

    [Fact]
    public async Task Key_that_cannot_be_read_counts_as_none()
    {
        dir.Write("wintainium-virustotal.xml", "<broken");
        Assert.Equal(VirusTotalAnswer.NoKey, (await Check(FileA)).Answer);
        Assert.Contains("save the VirusTotal key again", log.Lines.Single().Text, StringComparison.Ordinal);
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Score_replaces_Check_until_the_file_changes()
    {
        keys.Save(Key);
        http.OnJson(Url(HashA), Report(0, undetected: 67));
        AppRow row = Row([File("a.zip", HashA)]);
        reports.Show(row);
        Assert.Equal(VirusTotalCellKind.Check, row.VirusTotal.Kind);

        var seen = new List<VirusTotalCellKind>();
        await reports.CheckAsync(FileA, [FileA], () =>
        {
            reports.Show(row);
            seen.Add(row.VirusTotal.Kind);
        });
        Assert.Equal([VirusTotalCellKind.Checking, VirusTotalCellKind.Score], seen);
        Assert.Equal(("0/67", VirusTotalTone.None), (row.VirusTotal.Score, row.VirusTotal.Tone));

        row.Take(Row([File("a.zip", HashB)]));
        reports.Show(row);
        Assert.Equal(VirusTotalCellKind.Check, row.VirusTotal.Kind);

        row.Take(Row([]));
        reports.Show(row);
        Assert.Equal(VirusTotalCell.Empty, row.VirusTotal);
    }

    [Fact]
    public async Task Failed_check_keeps_the_button()
    {
        keys.Save(Key);
        http.OnThrow(Url(HashA), new HttpRequestException("no route"));
        AppRow row = Row([File("a.zip", HashA)]);
        await reports.CheckAsync(FileA, [FileA], () => reports.Show(row));
        Assert.Equal(VirusTotalCellKind.Check, row.VirusTotal.Kind);
    }

    [Fact]
    public async Task Row_shows_the_file_checked_last()
    {
        keys.Save(Key);
        var b = new ReportFile("b.zip", HashB);
        ReportFile[] both = [FileA, b];
        http.OnJson(Url(HashA), Report(0)).OnJson(Url(HashB), Report(5));
        await reports.CheckAsync(FileA, both, () => { });
        await reports.CheckAsync(b, both, () => { });
        Assert.Equal("b.zip", reports.Known(both)!.Value.File.Name);
    }

    [Fact]
    public async Task Fifth_check_in_a_minute_is_not_sent()
    {
        keys.Save(Key);
        http.OnStatus(Url(HashA), HttpStatusCode.NotFound);
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(VirusTotalAnswer.Report, (await Check(FileA)).Answer);
        }

        VirusTotalCheck fifth = await Check(FileA);
        Assert.Equal((VirusTotalAnswer.Limited, Noon.AddMinutes(1)), (fifth.Answer, fifth.Limit!.Until));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task Scores_are_not_saved()
    {
        keys.Save(Key);
        http.OnJson(Url(HashA), Report(0));
        await Check(FileA);
        Assert.Equal(["wintainium-virustotal.xml"], Directory.GetFiles(dir.Path).Select(Path.GetFileName));
    }

    // ---- the key ----

    [Fact]
    public async Task Key_is_saved_encrypted_once_VirusTotal_accepts_it()
    {
        http.OnJson(TestFile, Report(60));
        Assert.Equal(("Saved. VirusTotal accepted the key.", true), await VirusTotalKeyCheck.CheckAndSaveAsync(client, keys, reports.Limit, $" {Key}\n"));
        Assert.Equal(Key, keys.Read(log));
        Assert.DoesNotContain(Key, System.IO.File.ReadAllText(keys.FilePath), StringComparison.OrdinalIgnoreCase);
        Assert.All(Enumerable.Range(0, 3), _ => Assert.Null(reports.Limit.Take())); // trying it was a check too
        Assert.NotNull(reports.Limit.Take());
    }

    [Theory]
    [InlineData(HttpStatusCode.Unauthorized, "did not accept this key")]
    [InlineData(HttpStatusCode.TooManyRequests, "Try again in a minute")]
    [InlineData(HttpStatusCode.BadGateway, "HTTP 502")]
    public async Task Key_that_does_not_work_is_not_saved(HttpStatusCode status, string says)
    {
        keys.Save("old1");
        http.OnStatus(TestFile, status);
        (string text, bool saved) = await VirusTotalKeyCheck.CheckAndSaveAsync(client, keys, reports.Limit, Key);
        Assert.False(saved);
        Assert.Contains(says, text, StringComparison.Ordinal);
        Assert.EndsWith("Nothing was saved.", text, StringComparison.Ordinal);
        Assert.Equal("old1", keys.Read(log));
    }

    [Theory]
    [InlineData("")]
    [InlineData("ghp_abcdefghijklmnopqrstuvwxyz0123456789")]
    [InlineData("0123456789abcdef0123456789abcdef01234567")] // a GitHub token from before 2021
    [InlineData("two words")]
    [InlineData("a\r\nHost: evil.example")]
    public async Task Text_that_is_no_key_is_not_sent(string typed)
    {
        Assert.False((await VirusTotalKeyCheck.CheckAndSaveAsync(client, keys, reports.Limit, typed)).Saved);
        Assert.Empty(http.Requests);
        Assert.False(keys.HasSavedKey);
    }

    [Fact]
    public async Task VirusTotal_key_in_the_GitHub_box_is_not_sent_to_GitHub()
    {
        using AppSession s = AppSession.Open(dir.Path, log, new FakeProtector(), client);
        (string text, bool saved) = await SetupSteps.CheckAndSaveTokenAsync(s.Http, s.Token, Key + " ");
        Assert.False(saved);
        Assert.StartsWith("This looks like a VirusTotal key", text, StringComparison.Ordinal);
        Assert.Empty(http.Requests);
    }

    // ---- what is shown ----

    [Fact]
    public void Cell_texts()
    {
        var now = new DateTime(2026, 12, 28);
        var scanned = new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc);
        Assert.Equal(new VirusTotalCell(VirusTotalCellKind.Score, "21 Dec", "0/67"), VirusTotalCell.For(new VirusTotalReport(0, 67, scanned), now));
        Assert.Equal(new VirusTotalCell(VirusTotalCellKind.Score, "Dec 2024", "3/66", VirusTotalTone.Some), VirusTotalCell.For(new VirusTotalReport(3, 66, scanned.AddYears(-2)), now));
        Assert.Equal(new VirusTotalCell(VirusTotalCellKind.Score, "", "4/66", VirusTotalTone.Many), VirusTotalCell.For(new VirusTotalReport(4, 66, null), now));
        Assert.Equal(VirusTotalCellKind.NoReport, VirusTotalCell.For(VirusTotalReport.None, now).Kind);
    }

    [Fact]
    public void Box_texts_when_there_is_no_score()
    {
        VirusTotalBoxText none = VirusTotalBoxText.For(new VirusTotalCheck(VirusTotalAnswer.NoKey), "App", "2.0", Noon);
        Assert.Equal(("App 2.0", VirusTotalExtra.AddKey), (none.Title, none.Extra));
        Assert.Equal("To see the score here in the main window, add a free VirusTotal key in Setup.", none.Note);

        VirusTotalBoxText Limited(LimitReached l) => VirusTotalBoxText.For(new VirusTotalCheck(VirusTotalAnswer.Limited, Limit: l), "App", "2.0", Noon);
        Assert.Equal("Your free key allows 4 checks a minute. You can check App again in 42 seconds.", Limited(new LimitReached(Noon.AddSeconds(41.2), false)).Text);
        Assert.Equal("VirusTotal says your key's limit is reached. You can check App again in 1 second.", Limited(new LimitReached(Noon, false, true)).Text);
        var midnight = new DateTimeOffset(2026, 12, 29, 0, 0, 0, TimeSpan.Zero);
        string at = midnight.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
        Assert.Equal($"Your free key allows 500 checks a day. You can check App again after {at}, when VirusTotal's next day starts.", Limited(new LimitReached(midnight, true)).Text);
        Assert.Equal(("App 2.0 - VirusTotal limit reached", VirusTotalExtra.None), (Limited(new LimitReached(midnight, true)).Title, Limited(new LimitReached(midnight, true)).Extra));

        VirusTotalBoxText rejected = VirusTotalBoxText.For(new VirusTotalCheck(VirusTotalAnswer.KeyRejected), "App", "", Noon);
        Assert.Equal(("App - VirusTotal didn't accept your key", VirusTotalExtra.AddKey), (rejected.Title, rejected.Extra));
        Assert.Equal("App", VirusTotalBoxText.For(new VirusTotalCheck(VirusTotalAnswer.Failed, Message: "x"), "App", "", Noon).Title);
    }

    /// <summary>A score is never called proof of a safe file.</summary>
    [Fact]
    public void Box_texts_for_a_score()
    {
        VirusTotalBoxText For(int flagged) => VirusTotalBoxText.For(new VirusTotalReport(flagged, 66, new DateTime(2026, 12, 21, 12, 0, 0, DateTimeKind.Utc)), FileA, "App", "2.0");
        Assert.Equal("0 of 66 antivirus engines flag a.zip. Scanned 2026-12-21.", For(0).Text);
        Assert.Contains("doesn't prove that a file is safe", For(0).Note, StringComparison.Ordinal);
        Assert.StartsWith("1 of 66 antivirus engines flags a.zip.", For(1).Text, StringComparison.Ordinal);
        Assert.Contains("Read the report", For(4).Note, StringComparison.Ordinal);
        Assert.Contains("never uploads files", VirusTotalBoxText.For(VirusTotalReport.None, FileA, "App", "").Note, StringComparison.Ordinal);
        Assert.Equal("https://www.virustotal.com/gui/file/" + HashA, VirusTotalReports.PageOf(FileA));
    }
}
