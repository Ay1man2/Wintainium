using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Status;

/// <summary>X-71: the release Wintainium installed is noted, so one that follows within the grace days isn't missed.</summary>
public sealed class InstalledReleaseTests : IDisposable
{
    private const string Site = "https://github.com/o/tool/releases/download/";
    private static readonly DateTime Out = new(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime Built = Out.AddHours(-2);
    private readonly FakeHttp http = new FakeHttp().On(Site + "tool.exe", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes("MZ new")) });
    private readonly InstallRig rig;

    public InstalledReleaseTests() => rig = new InstallRig(http);

    public void Dispose() => rig.Dispose();

    private static AppEntry Entry(string more = "") =>
        new((JsonObject)JsonNode.Parse($$"""{ "name": "Tool", "exe": "/x/tool.exe", "source": "github", "repo": "o/tool"{{more}} }""")!);

    private static AppEntry Noted(string tag = "v1", string more = "")
    {
        AppEntry e = Entry(more);
        InstalledRelease.Write(e, tag, Out, new ExeInfo(true, "", Built));
        return e;
    }

    private static string StatusOf(AppEntry app, string tag, double daysLater, string version = "", DateTime? written = null, int grace = 3) =>
        StatusEngine.BuildRow(app, new LookupResult { Release = new ReleaseInfo { Tag = tag, Date = Out.AddDays(daysLater) } }, new ExeInfo(true, version, written ?? Built), grace, false).Status;

    [Theory]
    [InlineData("v2", 1)]
    [InlineData("9f27f98", 0.01)]
    public void A_quick_follow_up_is_an_update(string tag, double days)
    {
        Assert.Equal(Statuses.UpToDate, StatusOf(Entry(), tag, days)); // without the note, as before
        Assert.Equal(Statuses.Update, StatusOf(Noted(), tag, days));
    }

    [Fact]
    public void The_noted_release_and_older_ones_are_not()
    {
        // built long before it came out: the dates alone would offer it forever
        AppEntry e = Entry();
        InstalledRelease.Write(e, "v1", Out, new ExeInfo(true, "", Out.AddDays(-9)));
        Assert.Equal(Statuses.Update, StatusOf(Entry(), "v1", 0, written: Out.AddDays(-9)));
        Assert.Equal(Statuses.UpToDate, StatusOf(e, "v1", 0, written: Out.AddDays(-9)));
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted("v2"), "v1", -1)); // v2 was taken back
    }

    [Fact]
    public void A_program_changed_since_is_compared_by_date()
    {
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted(), "v2", 1, written: Out.AddDays(1)));
        Assert.Equal(Statuses.Update, StatusOf(Noted(), "v2", 1, written: Built.AddSeconds(2)));
    }

    [Fact]
    public void Chosen_grace_days_and_rolling_tags_still_wait()
    {
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted(more: ", \"graceDays\": 30"), "v2", 10));
        Assert.Equal(Statuses.Update, StatusOf(Noted(more: ", \"graceDays\": 30"), "v2", 31));
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted(), "v2", 5, grace: 7));
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted("latest"), "latest", 1));
        Assert.Equal(Statuses.Update, StatusOf(Noted("latest"), "latest", 4));
    }

    [Fact]
    public void Version_numbers_come_first()
    {
        Assert.Equal(Statuses.UpToDate, StatusOf(Noted("v1.2"), "v1.3", 1, "1.3.0"));
        Assert.Equal(Statuses.Update, StatusOf(Noted("v1.3"), "v1.3", 0, "1.2.0"));
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("\"v1\"")]
    [InlineData("""{ "tag": "v1", "date": "soon", "fileDate": "2027-01-01T10:00:00Z" }""")]
    [InlineData("""{ "tag": 1, "date": [], "fileDate": null }""")]
    public void A_broken_note_is_ignored(string note) =>
        Assert.Equal(Statuses.UpToDate, StatusOf(Entry($", \"installedRelease\": {note}"), "v2", 1));

    [Fact]
    public void Nothing_is_noted_for_mods_for_Wintainium_or_without_a_date()
    {
        foreach (AppEntry e in new[] { Entry(", \"installedTag\": \"v1\""), new AppEntry { Name = "Wintainium", Repo = Core.AppInfo.Repo } })
        {
            InstalledRelease.Write(e, "v1", Out, new ExeInfo(true, "", Built));
            Assert.False(e.Json.ContainsKey(InstalledRelease.Field));
        }

        AppEntry old = Noted();
        InstalledRelease.Write(old, "v2", null, new ExeInfo(true, "", Built));
        Assert.False(old.Json.ContainsKey(InstalledRelease.Field));
    }

    [Fact]
    public void The_note_survives_a_save_and_stays_out_of_an_export()
    {
        string file = rig.Dir.Write("apps.json", new JsonArray(Noted().Json.DeepClone()).ToJsonString());
        AppList list = AppList.Load(file, NullLog.Instance);
        list.Save();
        AppEntry e = AppList.Load(file, NullLog.Instance).Find("Tool")!;
        Assert.Equal(new InstalledRelease("v1", Out, Built), InstalledRelease.Of(e, new ExeInfo(true, "", Built)));
        Assert.DoesNotContain(InstalledRelease.Field, ListExport.Build([e], "/apps", Out).ToJsonString(), StringComparison.Ordinal);
    }

    private (AppList List, AppRow Row) Listed(string method, string tag, string more = "", string file = "tool.exe")
    {
        string exe = rig.Dir.Write("Tools/tool.exe", "MZ old");
        File.SetLastWriteTimeUtc(exe, Built);
        rig.Probe.Programs[exe] = new ExeInfo(true, "", Built);
        var app = new JsonObject { ["name"] = "Tool", ["exe"] = exe, ["source"] = "github", ["repo"] = "o/tool", ["update"] = new JsonArray(method) };
        if (more.Length > 0)
        {
            app[InstalledRelease.Field] = JsonNode.Parse(more);
        }

        AppList list = AppList.Load(rig.Dir.Write("apps.json", new JsonArray(app).ToJsonString()), NullLog.Instance);
        AppEntry e = list.Find("Tool")!;
        return (list, new AppRow
        {
            Entry = e, Status = Statuses.Update, Installed = "", Latest = tag, LatestTag = tag, LatestDate = Out, Released = "",
            Methods = e.Update, Page = "", Exe = exe, Assets = [new ReleaseAsset(file, Site + file)],
        });
    }

    private InstalledRelease? Saved(AppRow row) =>
        InstalledRelease.Of(AppList.Load(rig.Dir.File("apps.json"), NullLog.Instance).Find("Tool")!, rig.Probe.Probe(row.Exe));

    [Fact]
    public async Task An_update_notes_the_release_and_undo_brings_the_old_note_back()
    {
        AppEntry before = Noted("v0");
        (AppList list, AppRow row) = Listed("replace", "v1", before.Json[InstalledRelease.Field]!.ToJsonString());
        Assert.Equal(UpdateResult.Done, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "replace", yes: true));
        Assert.Equal(new InstalledRelease("v1", Out, Built), Saved(row));
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(new Updater(rig.Ctx, list).Undo(row), rig.Log.AllText);
        Assert.Equal("v0", Saved(row)!.Tag);
    }

    [Fact]
    public async Task Undo_takes_the_note_away_when_there_was_none()
    {
        (AppList list, AppRow row) = Listed("replace", "v1");
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "replace", yes: true);
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(new Updater(rig.Ctx, list).Undo(row), rig.Log.AllText);
        Assert.False(AppList.Load(rig.Dir.File("apps.json"), NullLog.Instance).Find("Tool")!.Json.ContainsKey(InstalledRelease.Field));
    }

    [Fact]
    public async Task A_finished_setup_notes_it_and_a_download_does_not()
    {
        (AppList list, AppRow row) = Listed("download", "v1");
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "download", yes: true);
        Assert.Null(Saved(row));
        rig.Shell.OnSetup = () => rig.Probe.Programs[row.Exe] = new ExeInfo(true, "", Out.AddHours(1));
        Assert.Equal(UpdateResult.Done, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "installer", yes: true));
        Assert.Equal(new InstalledRelease("v1", Out, Out.AddHours(1)), Saved(row));
    }

    [Theory]
    [InlineData("tool.exe", "v1")]
    [InlineData("tool-2.exe", "v0")]
    public async Task A_zip_notes_it_only_when_the_program_was_in_it(string inZip, string noted)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            using Stream s = zip.CreateEntry(inZip).Open();
            s.Write("MZ new"u8);
        }

        http.On(Site + "tool.zip", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(ms.ToArray()) });
        (AppList list, AppRow row) = Listed("zip", "v1", Noted("v0").Json[InstalledRelease.Field]!.ToJsonString(), "tool.zip");
        Assert.Equal(UpdateResult.Done, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "zip", yes: true));
        Assert.Equal(noted, Saved(row)!.Tag);
    }

    [Fact]
    public async Task A_setup_that_changed_nothing_keeps_the_old_note()
    {
        (AppList list, AppRow row) = Listed("installer", "v1", Noted("v0").Json[InstalledRelease.Field]!.ToJsonString());
        rig.Prompts.Setup = _ => SetupAnswer.Updated; // "Setup is done" can be clicked any time
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "installer", yes: true);
        Assert.Equal("v0", Saved(row)!.Tag);
    }

    /// <param name="listed">Windows listed the old program before the setup ran.</param>
    /// <param name="setup">What the setup does: nothing (cancelled), replace the program, or only tell Windows about it.</param>
    [Theory]
    [InlineData(false, "nothing", false)]
    [InlineData(true, "nothing", false)]
    [InlineData(true, "replaces", true)]
    [InlineData(false, "lists", true)]
    public async Task Add_app_notes_it_only_when_the_setup_installed_the_program(bool listed, string setup, bool noted)
    {
        string exe = rig.Dir.Write("Programs/Tool/tool.exe", "MZ");
        rig.Probe.Programs[exe] = new ExeInfo(true, "", Built.AddDays(-60));
        var entry = new InstalledProgram("tool", "Tool", exe, "", "1");
        if (listed)
        {
            rig.Installed.Entries.Add(entry);
        }

        rig.Shell.OnSetup = () =>
        {
            if (setup == "replaces")
            {
                rig.Probe.Programs[exe] = new ExeInfo(true, "", Built);
            }
            else if (setup == "lists")
            {
                rig.Installed.Entries.Add(entry);
            }
        };
        rig.Prompts.Installed = _ => exe;
        http.On(Site + "Tool-Setup.exe", _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes("MZ... Nullsoft.NSIS.exehead")) });
        AppList list = AppList.Load(rig.Dir.Write("apps.json", "[]"), NullLog.Instance);
        var latest = new ReleaseInfo { Tag = "v2", Date = Out, Page = "https://github.com/o/tool", Assets = [new ReleaseAsset("Tool-Setup.exe", Site + "Tool-Setup.exe")] };
        var add = new AddApp(rig.Ctx, new Updater(rig.Ctx, list), list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(latest));
        AppEntry? e = await add.CarryOutAsync(await add.PlanAsync(AddApp.ParseSource("o/tool")!));
        Assert.Equal(noted, e!.Json.ContainsKey(InstalledRelease.Field));
    }
}
