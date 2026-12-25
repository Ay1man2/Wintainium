using System.Globalization;
using System.Net;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Status;

/// <summary>X-27: the list shows the saved lookups at once, and rows change in place as answers come in.</summary>
public sealed class RefreshDisplayTests : IDisposable
{
    private readonly TempDir dir = new();
    private readonly FakeHttp http = new();
    private readonly HttpClient client;
    private readonly MemoryLog log = new();
    private readonly JsonArray apps = [];
    private readonly JsonObject cache = [];

    public RefreshDisplayTests() => client = http.Client();

    public void Dispose()
    {
        client.Dispose();
        http.Dispose();
        dir.Dispose();
    }

    /// <summary>Every program is version 1.2.0, except missing files.</summary>
    private sealed class FakeProbe : IExeProbe
    {
        public ExeInfo Probe(string path) => File.Exists(path) ? new ExeInfo(true, "1.2.0", DateTime.UtcNow) : ExeInfo.Missing;
    }

    /// <summary>Records what the window would show, and applies updates as it does.</summary>
    private sealed class FakeDisplay(FakeHttp http) : IRowsDisplay
    {
        public IReadOnlyList<AppRow> Rows { get; private set; } = [];

        public List<(string App, string Text, string Latest, bool Checking)> First { get; } = [];

        public int RequestsAtShow { get; private set; } = -1;

        public List<string> Updated { get; } = [];

        public void Show(IReadOnlyList<AppRow> rows)
        {
            RequestsAtShow = http.Requests.Count;
            Rows = rows;
            First.Clear();
            First.AddRange(rows.Select(r => (r.App, r.StatusText, r.Latest, r.Checking)));
        }

        public void Update(AppRow shown, AppRow fresh)
        {
            lock (Updated)
            {
                Updated.Add(shown.App);
                shown.Take(fresh);
            }
        }
    }

    private static string Url(string name) => $"https://api.github.com/repos/o/{name}/releases/latest";

    private static string Release(string tag) =>
        $$"""{ "tag_name": "{{tag}}", "published_at": "2026-10-01T00:00:00Z", "html_url": "https://gh/r", "body": "notes of {{tag}}", "assets": [ { "name": "{{tag}}.zip", "browser_download_url": "https://dl/{{tag}}.zip" } ] }""";

    private void Add(string name, string? savedTag = null, double savedHoursAgo = 5, string source = "github", bool missing = false)
    {
        string exe = missing ? dir.File($"{name}/{name}.exe") : dir.Write($"{name}/{name}.exe", "x");
        apps.Add(new JsonObject { ["name"] = name, ["exe"] = exe, ["source"] = source, ["repo"] = $"o/{name}", ["update"] = new JsonArray("zip") });
        if (savedTag is not null)
        {
            cache[name] = new JsonObject
            {
                ["Tag"] = savedTag,
                ["Date"] = "2026-09-01T00:00:00Z",
                ["Page"] = "https://gh/old",
                ["Assets"] = new JsonArray(),
                ["Notes"] = "",
                ["Fetched"] = DateTime.UtcNow.AddHours(-savedHoursAgo).ToString("o", CultureInfo.InvariantCulture),
            };
        }
    }

    private AppSession Open()
    {
        dir.Write(DataFolder.AppsFileName, apps.ToJsonString());
        dir.Write(DataFolder.CacheFileName, cache.ToJsonString());
        return AppSession.Open(dir.Path, log, new FakeProtector(), client, new FakeProbe());
    }

    [Fact]
    public async Task Saved_answers_show_before_anything_is_asked()
    {
        Add("Alpha", "v1.2.0");
        Add("Beta", "v2.0.0");
        Add("New");
        Add("Recent", "v1.2.0", savedHoursAgo: 0.1);
        Add("Manual", source: "manual");
        Add("Gone", "v1.2.0", missing: true);
        http.OnJson(Url("Alpha"), Release("v1.2.0")).OnJson(Url("Beta"), Release("v2.0.0")).OnJson(Url("New"), Release("v1.2.0")).OnJson(Url("Gone"), Release("v1.2.0"));
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        await s.RefreshAsync(false, display: display);

        Assert.Equal(0, display.RequestsAtShow);
        Assert.Equal(
            [
                ("Beta", "UPDATE ...", "v2.0.0", true),
                ("Gone", "exe not found ...", "v1.2.0", true),
                ("Manual", "check manually", "", false),
                ("Alpha", "up to date ...", "v1.2.0", true),
                ("New", "checking...", "", true),
                ("Recent", "up to date", "v1.2.0", false),
            ],
            display.First);
        Assert.All(display.Rows, r => Assert.False(r.Checking));
    }

    [Fact]
    public async Task Rows_change_in_place_and_are_sorted_once_at_the_end()
    {
        Add("Alpha", "v1.2.0");
        Add("Beta", "v1.2.0");
        http.OnJson(Url("Alpha"), Release("v1.2.0")).OnJson(Url("Beta"), Release("v2.0.0"));
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        IReadOnlyList<AppRow> end = await s.RefreshAsync(false, display: display);

        Assert.Equal(["Alpha", "Beta"], display.Rows.Select(r => r.App));
        Assert.Equal(["Beta", "Alpha"], end.Select(r => r.App));
        Assert.Same(display.Rows[1], end[0]);
        Assert.Same(end, s.Rows);
        AppRow beta = end[0];
        Assert.Equal(
            (Statuses.Update, Statuses.Update, "v2.0.0", "v2.0.0", "https://gh/r", "notes of v2.0.0"),
            (beta.Status, beta.StatusText, beta.Latest, beta.LatestTag, beta.Page, beta.Notes));
        Assert.Equal("v2.0.0.zip", Assert.Single(beta.Assets).Name);
    }

    [Fact]
    public async Task A_later_refresh_keeps_the_places_until_it_is_done()
    {
        Add("Alpha");
        Add("Beta", "v1.2.0");
        http.OnJson(Url("Beta"), Release("v1.2.0")); // Alpha answers 404
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        Assert.Equal(["Alpha", "Beta"], (await s.RefreshAsync(false, display: display)).Select(r => r.App));

        // by status Beta (UPDATE) would come first now; it stays second while the check runs
        s.Cache.Set("Beta", s.Cache.Get("Beta")!.Release with { Tag = "v2.0.0" }, DateTime.UtcNow);
        IReadOnlyList<AppRow> end = await s.RefreshAsync(false, display: display);
        Assert.Equal([("Alpha", "checking...", "", true), ("Beta", "UPDATE", "v2.0.0", false)], display.First);
        Assert.Equal(["Beta", "Alpha"], end.Select(r => r.App));
        Assert.Equal(Statuses.LookupFailed, end[1].Status);
    }

    /// <summary>X-23: after a row's Update button, no other app's button may move under the mouse.</summary>
    [Fact]
    public async Task After_a_row_button_every_row_keeps_its_place()
    {
        Add("Alpha", "v2.0.0", savedHoursAgo: 0.1);
        Add("Beta", "v2.0.0", savedHoursAgo: 0.1);
        Add("Gamma", "v1.2.0", savedHoursAgo: 0.1);
        using AppSession s = Open();
        IReadOnlyList<AppRow> shown = await s.RefreshAsync(false, display: new FakeDisplay(http));
        Assert.Equal(["Alpha", "Beta", "Gamma"], shown.Select(r => r.App));

        // Alpha was updated; on screen the user had sorted the list the other way round
        s.Cache.Set("Alpha", s.Cache.Get("Alpha")!.Release with { Tag = "v1.2.0" }, DateTime.UtcNow);
        var display = new FakeDisplay(http);
        IReadOnlyList<AppRow> end = await s.RefreshAsync(false, display: display, keepOrder: [shown[2], shown[0], shown[1]]);
        Assert.Equal(["Gamma", "Alpha", "Beta"], end.Select(r => r.App));
        Assert.Equal(end, display.Rows);
        Assert.Same(end, s.Rows);
        Assert.Equal(Statuses.UpToDate, end[1].Status);

        Assert.Equal(["Beta", "Alpha", "Gamma"], (await s.RefreshAsync(false, display: display)).Select(r => r.App));
    }

    [Fact]
    public async Task Two_row_updates_in_a_row_leave_both_rows_under_Only_show_updates()
    {
        foreach (string name in new[] { "Alpha", "Beta", "Gamma" })
        {
            Add(name, "v2.0.0", savedHoursAgo: 0.1);
        }

        using AppSession s = Open();
        var filter = new RowFilter();
        filter.Change("", onlyUpdates: true);
        IReadOnlyList<AppRow> rows = await s.RefreshAsync(false, display: new FakeDisplay(http));
        foreach (string name in new[] { "Alpha", "Beta" })
        {
            s.Cache.Set(name, s.Cache.Get(name)!.Release with { Tag = "v1.2.0" }, DateTime.UtcNow);
            filter.Refreshing(name);
            rows = await s.RefreshAsync(false, display: new FakeDisplay(http), keepOrder: [.. rows.Where(filter.Shows)]);
            Assert.Equal(["Alpha", "Beta", "Gamma"], rows.Where(filter.Shows).Select(r => r.App));
        }

        Assert.Equal([Statuses.UpToDate, Statuses.UpToDate, Statuses.Update], rows.Select(r => r.Status));

        // the next refresh, or a changed filter, tidies the list
        filter.Refreshing(null);
        Assert.Equal(["Gamma"], rows.Where(filter.Shows).Select(r => r.App));
        filter.Refreshing("Alpha");
        filter.Change("", onlyUpdates: true);
        Assert.Equal(["Gamma"], rows.Where(filter.Shows).Select(r => r.App));
    }

    [Fact]
    public async Task Recheck_all_marks_recent_answers_too()
    {
        Add("Recent", "v1.2.0", savedHoursAgo: 0.1);
        http.OnJson(Url("Recent"), Release("v2.0.0"));
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        AppRow row = Assert.Single(await s.RefreshAsync(true, display: display));
        Assert.Equal(("Recent", "up to date ...", "v1.2.0", true), Assert.Single(display.First));
        Assert.Equal(Statuses.Update, row.Status);
    }

    [Fact]
    public async Task A_failed_lookup_keeps_the_saved_answer_and_says_cached()
    {
        Add("Alpha", "v1.2.0");
        http.OnJson(Url("Alpha"), """{"message":"API rate limit exceeded"}""", HttpStatusCode.Forbidden);
        using AppSession s = Open();
        AppRow row = Assert.Single(await s.RefreshAsync(false, display: new FakeDisplay(http)));
        Assert.Equal((Statuses.UpToDate, "v1.2.0 (cached)"), (row.StatusText, row.Latest));
        Assert.Equal(Statuses.RateLimited, row.Stale!.Reason);
    }

    [Fact]
    public async Task The_result_is_the_same_with_and_without_a_display()
    {
        Add("Alpha", "v1.2.0");
        Add("Beta");
        Add("Gone", missing: true);
        Add("Manual", source: "manual");
        http.OnJson(Url("Alpha"), Release("v2.0.0"));
        using AppSession s = Open();
        static IEnumerable<object> Texts(IReadOnlyList<AppRow> rows) =>
            rows.Select(r => (r.App, r.StatusText, r.Installed, r.Latest, r.Released, r.Via, r.Page, r.Notes)).Cast<object>().ToList();
        IEnumerable<object> plain = Texts(await s.RefreshAsync(true));
        Assert.Equal(plain, Texts(await s.RefreshAsync(true, display: new FakeDisplay(http))));
    }

    [Fact]
    public async Task A_stopped_check_leaves_no_row_marked_as_being_checked()
    {
        Add("Alpha", "v2.0.0");
        Add("New");
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.RefreshAsync(false, display: display, cancel: cts.Token));
        Assert.Equal(
            [("Alpha", Statuses.Update), ("New", Statuses.LookupFailed)],
            display.Rows.Select(r => (r.App, r.StatusText)));
    }

    [Fact]
    public async Task A_stopped_check_leaves_the_session_with_the_rows_on_screen()
    {
        Add("Alpha", "v2.0.0");
        using AppSession s = Open();
        var display = new FakeDisplay(http);
        using var cts = new CancellationTokenSource();
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.RefreshAsync(false, display: display, cancel: cts.Token));
        Assert.Same(display.Rows, s.Rows);
        Assert.Equal(Statuses.Update, Assert.Single(s.Rows).Status);
        Assert.Equal("1 app  -  the check didn't finish, see the log below", StatusSummary.Stopped(s.Rows));

        // a later refresh that stops: still the rows on screen, not those of the refresh before
        http.OnJson(Url("Alpha"), Release("v2.0.0"));
        IReadOnlyList<AppRow> done = await s.RefreshAsync(false, display: display);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => s.RefreshAsync(true, display: display, cancel: cts.Token));
        Assert.NotSame(done, s.Rows);
        Assert.Same(display.Rows, s.Rows);
    }

    [Fact]
    public async Task A_row_tells_the_window_that_it_changed()
    {
        Add("Alpha", "v1.2.0");
        http.OnJson(Url("Alpha"), Release("v2.0.0"));
        using AppSession s = Open();
        var display = new NotifyingDisplay();
        await s.RefreshAsync(false, display: display);
        Assert.Equal(1, display.Changes);
    }

    private sealed class NotifyingDisplay : IRowsDisplay
    {
        public int Changes { get; private set; }

        public void Show(IReadOnlyList<AppRow> rows) => rows[0].PropertyChanged += (_, _) => Changes++;

        public void Update(AppRow shown, AppRow fresh) => shown.Take(fresh);
    }

    [Fact]
    public async Task Rows_without_an_answer_yet_are_not_updates()
    {
        Add("New");
        Add("Old", "v1.2.0");
        http.OnJson(Url("New"), Release("v1.2.0")).OnJson(Url("Old"), Release("v1.2.0"));
        using AppSession s = Open();
        var display = new CheckingDisplay();
        IReadOnlyList<AppRow> end = await s.RefreshAsync(false, display: display);
        Assert.Equal("2 apps  -  checking 2 for updates...", display.Summary);
        Assert.False(display.NewVisible);
        Assert.Equal("Checking...", StatusSummary.Checking(end));
    }

    private sealed class CheckingDisplay : IRowsDisplay
    {
        public string Summary { get; private set; } = "";

        public bool NewVisible { get; private set; } = true;

        public void Show(IReadOnlyList<AppRow> rows)
        {
            Summary = StatusSummary.Checking(rows);
            NewVisible = RowViews.IsVisible(rows.Single(r => r.App == "New"), "", onlyUpdates: true);
        }

        public void Update(AppRow shown, AppRow fresh) => shown.Take(fresh);
    }
}
