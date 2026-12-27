using System.Net;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Releases;

public class ReleaseLookupTests
{
    private static AppEntry App(string json) => new(System.Text.Json.Nodes.JsonNode.Parse(json)!.AsObject());

    private static readonly AppEntry ItchNew = App("""{ "name": "ItchNew", "source": "itch", "url": "https://dev.itch.io/fresh" }""");
    private static readonly AppEntry ItchCached = App("""{ "name": "ItchCached", "source": "itch", "url": "https://dev.itch.io/cached" }""");
    private static readonly AppEntry ForgeDown = App("""{ "name": "ForgeDown", "source": "gitea", "api": "https://codeberg.org/api/v1/repos/x/y/releases/latest" }""");
    private static readonly AppEntry GhBadToken = App("""{ "name": "GhBadToken", "source": "github", "repo": "o/badtoken" }""");
    private static readonly AppEntry GhOk = App("""{ "name": "GhOk", "source": "github", "repo": "o/ok" }""");
    private static readonly AppEntry Broken = App("""{ "name": "Broken", "source": "github", "repo": "o/broken" }""");
    private static readonly AppEntry Limited = App("""{ "name": "Limited", "source": "github", "repo": "o/limited" }""");
    private static readonly AppEntry HttpForge = App("""{ "name": "HttpForge", "source": "gitea", "api": "http://git.example/api/v1/repos/x/y/releases/latest" }""");

    private static FakeHttp Network() => new FakeHttp()
        .OnStatus("https://api.itch.io/wharf/latest?target=dev/fresh&channel_name=windows", HttpStatusCode.Forbidden)
        .OnStatus("https://api.itch.io/wharf/latest?target=dev/cached&channel_name=windows", HttpStatusCode.Forbidden)
        .OnStatus("https://codeberg.org/api/v1/repos/x/y/releases/latest", HttpStatusCode.ServiceUnavailable)
        .OnJson("https://api.github.com/repos/o/badtoken/releases/latest", """{"message":"Bad credentials"}""", HttpStatusCode.Unauthorized)
        .OnJson("https://api.github.com/repos/o/ok/releases/latest", """{ "tag_name": "v1.0", "published_at": "2026-10-01T00:00:00Z", "html_url": "https://gh/ok", "assets": [] }""")
        .OnJson("https://api.github.com/repos/o/limited/releases/latest", """{"message":"API rate limit exceeded"}""", HttpStatusCode.Forbidden);

    private static (ReleaseLookup Lookup, ReleaseCache Cache, TempDir Dir) Make(HttpClient client, DateTime now)
    {
        var dir = new TempDir();
        string cachePath = dir.Write(DataFolder.CacheFileName, $$"""
            { "ItchCached": { "Tag": "2.1.0", "Date": "2026-10-01T00:00:00Z", "Page": "https://dev.itch.io/cached", "Assets": [], "Notes": "",
                              "Fetched": "{{now.AddHours(-5).ToString("o", System.Globalization.CultureInfo.InvariantCulture)}}" } }

            """);
        ReleaseCache cache = ReleaseCache.Load(cachePath);
        return (new ReleaseLookup(new ReleaseSources(client), cache, 60, () => now), cache, dir);
    }

    private static readonly DateTime Now = new(2026, 11, 27, 12, 0, 0, DateTimeKind.Utc);

    [Fact(DisplayName = "itch.io 403 without a saved answer is \"site busy\", not a GitHub status")]
    public async Task Itch_403_is_site_busy()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.SiteBusy, (await lookup.LookupAsync(ItchNew, force: false)).FailureStatus);
        }
    }

    [Fact(DisplayName = "itch.io 403 with a saved answer falls back to it")]
    public async Task Itch_403_falls_back_to_the_saved_answer()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            LookupResult r = await lookup.LookupAsync(ItchCached, force: false);
            Assert.Equal("2.1.0", r.Release!.Tag);
            Assert.Equal(Statuses.SiteBusy, r.Stale!.Reason);
            Assert.Equal("itch.io", r.Stale.Site);
            Assert.Equal("refused the check (403)", r.Stale.Problem);
            Assert.Equal(Now.AddHours(-5), r.Stale.FetchedUtc);
        }
    }

    [Theory]
    [InlineData(410, "", true)]
    [InlineData(451, "", true)]
    [InlineData(400, """{"errors":["invalid game"]}""", true)]
    [InlineData(500, "", false)]
    public async Task A_page_that_is_gone_is_not_up_to_date(int status, string body, bool gone)
    {
        var http = new FakeHttp();
        foreach (string address in ItchVersion.Addresses(ItchCached.Url))
        {
            http.OnJson(address, body, (System.Net.HttpStatusCode)status);
        }

        using HttpClient client = http.Client();
        (ReleaseLookup lookup, ReleaseCache cache, TempDir dir) = Make(client, Now);
        using (dir)
        {
            LookupResult r = await lookup.LookupAsync(ItchCached, force: true);
            Assert.Equal((gone, gone ? Statuses.LookupFailed : null), (r.Release is null, r.FailureStatus));
            Assert.Equal(gone, cache.Get(ItchCached.Name) is null);
        }
    }

    [Fact]
    public async Task A_recent_answer_is_not_used_after_the_page_was_gone()
    {
        const string Url = "https://api.github.com/repos/o/kite/releases/latest";
        AppEntry app = new(System.Text.Json.Nodes.JsonNode.Parse("""{ "name": "Kite", "source": "github", "repo": "o/kite" }""")!.AsObject());
        using HttpClient ok = new FakeHttp().OnJson(Url, """{ "tag_name": "v1", "assets": [] }""").Client();
        (ReleaseLookup first, ReleaseCache cache, TempDir dir) = Make(ok, Now);
        using (dir)
        {
            Assert.Equal("v1", (await first.LookupAsync(app, force: false)).Release!.Tag);
            Assert.True(first.Saved(app, force: false).Recent);
            using HttpClient none = new FakeHttp().Client(); // answers 404
            var later = new ReleaseLookup(new ReleaseSources(none), cache, 60, () => Now);
            foreach (bool force in new[] { true, false })
            {
                LookupResult r = await later.LookupAsync(app, force);
                Assert.Equal((null, Statuses.LookupFailed, "has no such release or project (404)"), (r.Release, r.FailureStatus, r.Problem));
            }

            // nor when the site is only busy the next time
            using HttpClient busy = new FakeHttp().OnStatus(Url, System.Net.HttpStatusCode.Forbidden).Client();
            Assert.Null((await new ReleaseLookup(new ReleaseSources(busy), cache, 60, () => Now).LookupAsync(app, force: true)).Release);
        }
    }

    private static readonly ExeInfo OldBuild = new(true, "", new DateTime(2026, 9, 1, 8, 0, 0, DateTimeKind.Utc));

    /// <summary>One check of ItchCached (saved: 2.1.0) that answers <paramref name="latest"/>, and the status it gives.</summary>
    private static async Task<(ReleaseInfo Release, string Status)> CheckItch(ReleaseCache cache, string latest, ExeInfo exe)
    {
        using HttpClient client = new FakeHttp().OnJson("https://api.itch.io/wharf/latest?target=dev/cached&channel_name=windows", $$"""{"latest":"{{latest}}"}""").Client();
        var lookup = new ReleaseLookup(new ReleaseSources(client), cache, 60, () => Now, _ => exe.LastWriteUtc);
        LookupResult r = (await lookup.LookupAllAsync([ItchCached], force: true))[ItchCached];
        return (r.Release!, StatusEngine.BuildRow(ItchCached, r, exe, 3, goldSelf: false).Status);
    }

    [Fact(DisplayName = "itch.io: the same version keeps its saved date")]
    public async Task Itch_same_version_keeps_its_date()
    {
        (_, ReleaseCache cache, TempDir dir) = Make(new FakeHttp().Client(), Now);
        using (dir)
        {
            Assert.Equal(new DateTime(2026, 10, 1, 0, 0, 0, DateTimeKind.Utc), (await CheckItch(cache, "2.1.0", OldBuild)).Release.Date);
        }
    }

    [Theory(DisplayName = "itch.io: a new version is an update until the program changes, however old its build date is")]
    [InlineData("a8c30565", "")]
    [InlineData("1.4", "2022.3.5.1")]
    public async Task Itch_update_clears_once_installed(string latest, string exeVersion)
    {
        (_, ReleaseCache cache, TempDir dir) = Make(new FakeHttp().Client(), Now);
        using (dir)
        {
            ExeInfo before = OldBuild with { ProductVersion = exeVersion };
            (ReleaseInfo release, string status) = await CheckItch(cache, latest, before);
            Assert.Equal((Now, Statuses.Update), (release.Date, status));

            // still not installed, and the saved file is read again
            cache = ReleaseCache.Load(cache.FilePath);
            Assert.Equal(Statuses.Update, (await CheckItch(cache, latest, before)).Status);

            // installed: the unzipped program carries a build date weeks before the version was first seen
            ExeInfo after = before with { LastWriteUtc = Now.AddDays(-30) };
            Assert.Equal(Statuses.UpToDate, (await CheckItch(cache, latest, after)).Status);

            // and the next version is an update again
            Assert.Equal(Statuses.Update, (await CheckItch(cache, "b7", after)).Status);
        }
    }

    [Fact(DisplayName = "itch.io: a different tag saved from the game page is no update")]
    public async Task Itch_answer_from_the_page_is_not_compared()
    {
        using var dir = new TempDir();
        ReleaseCache cache = ReleaseCache.Load(dir.File("c.json"));
        cache.Set("ItchCached", new ReleaseInfo { Tag = "game-win.zip", Date = Now.AddDays(-60), Notes = "Latest upload: game-win.zip" }, Now.AddDays(-9));
        (ReleaseInfo release, string status) = await CheckItch(cache, "a8c30565", OldBuild);
        Assert.Null(release.Date);
        Assert.Equal(Statuses.UpToDate, status);
        Assert.Equal(Statuses.Update, (await CheckItch(cache, "b7", OldBuild)).Status);
    }

    [Fact(DisplayName = "itch.io: a version first seen while the program is missing isn't an update once it is there")]
    public async Task Itch_version_seen_without_the_program_has_no_date()
    {
        (_, ReleaseCache cache, TempDir dir) = Make(new FakeHttp().Client(), Now);
        using (dir)
        {
            Assert.Null((await CheckItch(cache, "a8c30565", ExeInfo.Missing)).Release.Date);
            Assert.Equal(Statuses.UpToDate, (await CheckItch(cache, "a8c30565", OldBuild)).Status);
        }
    }

    [Fact]
    public async Task The_first_itch_answer_has_no_date()
    {
        using HttpClient client = new FakeHttp().OnJson("https://api.itch.io/wharf/latest?target=dev/fresh&channel_name=windows", """{"latest":"a8c30565"}""").Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Null((await lookup.LookupAsync(ItchNew, force: false)).Release!.Date);
        }
    }

    [Theory]
    [InlineData(401, "refused the check (401)")]
    [InlineData(403, "refused the check (403)")]
    [InlineData(404, "has no such release or project (404)")]
    [InlineData(429, "asks for fewer checks for now (429)")]
    [InlineData(503, "has a problem of its own (503)")]
    [InlineData(418, "answered with an error (418)")]
    public void Refusals_are_explained(int code, string text) =>
        Assert.Equal(text, LookupStatus.Explain(new LookupException("x", (HttpStatusCode)code, "", unreachable: false)));

    [Fact]
    public void Other_failures_are_explained()
    {
        Assert.Equal("didn't answer", LookupStatus.Explain(new LookupException("timed out", null, "", unreachable: true)));
        Assert.Equal("gave an error: odd charset", LookupStatus.Explain(new InvalidOperationException("odd\r\n  charset")));
        Assert.Equal(218, LookupStatus.Explain(new InvalidOperationException(new string('x', 500))).Length);
    }

    [Fact(DisplayName = "Codeberg 503 is \"site busy\"")]
    public async Task Codeberg_503_is_site_busy()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.SiteBusy, (await lookup.LookupAsync(ForgeDown, force: false)).FailureStatus);
        }
    }

    [Fact(DisplayName = "GitHub 401 is \"token rejected\"")]
    public async Task GitHub_401_is_token_rejected()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.TokenRejected, (await lookup.LookupAsync(GhBadToken, force: false)).FailureStatus);
        }
    }

    [Fact(DisplayName = "GitHub lookups still work")]
    public async Task GitHub_lookups_still_work()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            LookupResult r = await lookup.LookupAsync(GhOk, force: false);
            Assert.Equal("v1.0", r.Release!.Tag);
            Assert.Null(r.Stale);
        }
    }

    [Fact]
    public async Task GitHub_403_is_rate_limited_and_404_lookup_failed()
    {
        using HttpClient client = Network().Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.RateLimited, (await lookup.LookupAsync(Limited, force: false)).FailureStatus);
            Assert.Equal(Statuses.LookupFailed, (await lookup.LookupAsync(Broken, force: false)).FailureStatus);
        }
    }

    [Fact(DisplayName = "http release address shows \"lookup failed\"")]
    public async Task Http_address_is_lookup_failed()
    {
        var http = Network();
        using HttpClient client = http.Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.LookupFailed, (await lookup.LookupAsync(HttpForge, force: false)).FailureStatus);
            Assert.DoesNotContain(http.Requests, r => r.RequestUri!.Scheme == "http");
        }
    }

    [Fact]
    public async Task Unreachable_sites_are_busy_but_GitHub_is_lookup_failed()
    {
        var http = new FakeHttp()
            .OnThrow("https://codeberg.org/api/v1/repos/x/y/releases/latest", new HttpRequestException(HttpRequestError.NameResolutionError, "No such host is known."))
            .OnThrow("https://api.github.com/repos/o/ok/releases/latest", new HttpRequestException(HttpRequestError.ConnectionError, "Connection refused"));
        using HttpClient client = http.Client();
        (ReleaseLookup lookup, _, TempDir dir) = Make(client, Now);
        using (dir)
        {
            Assert.Equal(Statuses.SiteBusy, (await lookup.LookupAsync(ForgeDown, force: false)).FailureStatus);
            Assert.Equal(Statuses.LookupFailed, (await lookup.LookupAsync(GhOk, force: false)).FailureStatus);
        }
    }

    [Fact(DisplayName = "second run served from cache (only failed ones retried)")]
    public async Task Second_run_served_from_cache()
    {
        var http = Network();
        using HttpClient client = http.Client();
        (ReleaseLookup lookup, ReleaseCache cache, TempDir dir) = Make(client, Now);
        using (dir)
        {
            AppEntry[] apps = [GhOk, ForgeDown, ItchCached];
            await lookup.LookupAllAsync(apps, force: false);
            int first = http.Requests.Count;
            Assert.Equal(3, first);
            Assert.True(File.Exists(cache.FilePath));

            await lookup.LookupAllAsync(apps, force: false);
            // GhOk is cached now; ForgeDown failed and ItchCached's saved answer is old, so both are asked again
            Assert.Equal(first + 2, http.Requests.Count);
            Assert.Equal(1, http.CountFor("https://api.github.com/"));

            await lookup.LookupAllAsync(apps, force: true);
            Assert.Equal(2, http.CountFor("https://api.github.com/"));
        }
    }

    [Fact]
    public async Task Cache_is_reused_only_inside_the_window()
    {
        var http = Network();
        using HttpClient client = http.Client();
        DateTime now = Now;
        using var dir = new TempDir();
        ReleaseCache cache = ReleaseCache.Load(dir.File("c.json"));
        var lookup = new ReleaseLookup(new ReleaseSources(client), cache, 60, () => now);
        await lookup.LookupAsync(GhOk, false);
        now = now.AddMinutes(59);
        await lookup.LookupAsync(GhOk, false);
        Assert.Single(http.Requests);
        now = now.AddMinutes(2);
        await lookup.LookupAsync(GhOk, false);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task One_unexpected_failure_does_not_lose_the_others_or_the_cache()
    {
        var http = Network().On("https://api.github.com/repos/o/broken/releases/latest", _ => throw new InvalidOperationException("odd charset"));
        using HttpClient client = http.Client();
        (ReleaseLookup lookup, ReleaseCache cache, TempDir dir) = Make(client, Now);
        using (dir)
        {
            IReadOnlyDictionary<AppEntry, LookupResult> all = await lookup.LookupAllAsync([Broken, GhOk], false);
            Assert.Equal(Statuses.LookupFailed, all[Broken].FailureStatus);
            Assert.Equal("gave an error: odd charset", all[Broken].Problem);
            Assert.Equal("v1.0", all[GhOk].Release!.Tag);
            Assert.Equal("v1.0", ReleaseCache.Load(cache.FilePath).Get("GhOk")!.Release.Tag);
        }
    }

    [Fact]
    public async Task Cancelling_still_saves_what_was_found()
    {
        var http = Network();
        using HttpClient client = http.Client();
        (ReleaseLookup lookup, ReleaseCache cache, TempDir dir) = Make(client, Now);
        using (dir)
        {
            await lookup.LookupAsync(GhOk, false);
            using var cts = new CancellationTokenSource();
            await cts.CancelAsync();
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => lookup.LookupAllAsync([GhOk, Limited], true, cancel: cts.Token));
            Assert.NotNull(ReleaseCache.Load(cache.FilePath).Get("GhOk"));
        }
    }

    [Fact]
    public async Task A_fetch_time_in_the_future_counts_as_stale()
    {
        var http = Network();
        using HttpClient client = http.Client();
        DateTime now = Now;
        using var dir = new TempDir();
        var lookup = new ReleaseLookup(new ReleaseSources(client), ReleaseCache.Load(dir.File("c.json")), 60, () => now);
        await lookup.LookupAsync(GhOk, false);
        now = now.AddHours(-3); // the clock went back
        await lookup.LookupAsync(GhOk, false);
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Manual_apps_are_not_looked_up()
    {
        var http = Network();
        using HttpClient client = http.Client();
        using var dir = new TempDir();
        var lookup = new ReleaseLookup(new ReleaseSources(client), ReleaseCache.Load(dir.File("c.json")), 60);
        IReadOnlyDictionary<AppEntry, LookupResult> all = await lookup.LookupAllAsync([App("""{ "name": "M", "source": "manual" }""")], false);
        Assert.Empty(all);
        Assert.Empty(http.Requests);
    }
}
