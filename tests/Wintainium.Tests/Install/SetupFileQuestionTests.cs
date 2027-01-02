using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>X-72: an app that was only downloaded, where the release's .exe could be a setup or the app itself.</summary>
public sealed class SetupFileQuestionTests : IDisposable
{
    private const string Unclear = "7z2601-x64.exe";
    private const string Site = "https://github.com/o/tool/releases/download/";
    private readonly InstallRig rig;
    private readonly string exe;
    private string served = "MZ new";

    public SetupFileQuestionTests()
    {
        var http = new FakeHttp();
        foreach (string name in new[] { Unclear, "tool-setup-1.3.exe", "tool-1.3.msi", "tool-1.3.exe", "tool.zip" })
        {
            http.On(Site + name, _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(served)) });
        }

        rig = new InstallRig(http);
        exe = rig.Dir.Write("Tool/7zFM.exe", "MZ old");
        rig.Shell.OnSetup = () => rig.Probe.Set(exe, "1.3", 2);
    }

    public void Dispose() => rig.Dispose();

    private AppList List(bool? renameFile = null, params string[] update)
    {
        var tool = new JsonObject
        {
            ["name"] = "Tool", ["exe"] = exe, ["source"] = "github", ["repo"] = "o/tool",
            ["update"] = new JsonArray([.. (update.Length > 0 ? update : ["download", "page"]).Select(u => (JsonNode)u)]),
        };
        if (renameFile is bool r)
        {
            tool["renameFile"] = r;
        }

        return AppList.Load(rig.Dir.Write("wintainium-apps.json", new JsonArray(tool).ToJsonString()), NullLog.Instance);
    }

    private AppEntry Saved() => AppList.Load(rig.Dir.File("wintainium-apps.json"), NullLog.Instance).Find("Tool")!;

    private AppRow Row(AppList list, string file = Unclear)
    {
        ReleaseAsset[] assets = [new ReleaseAsset(file, Site + file)];
        AppEntry tool = list.Find("Tool")!;
        var windows = new InstalledProgram("k", "Tool", exe, "", "") { IsApp = true };
        return new()
        {
            Entry = tool, Status = Statuses.Update, Installed = "1.2", Latest = "v1.3", LatestTag = "v1.3", Released = "",
            InstalledCell = new VersionCell("1.2", false, ""), LatestCell = new VersionCell("1.3", false, ""),
            Methods = InPlace.Methods(tool, assets, () => [windows]), Page = "", Exe = tool.ExpandedExe, Assets = assets,
        };
    }

    private Task UpdateAsync(AppList list, string file = Unclear) => new Updater(rig.Ctx, list).UpdateNowAsync(Row(list, file));

    [Fact]
    public async Task Yes_runs_the_setup_waits_for_it_and_is_remembered()
    {
        AppList list = List();
        Assert.Equal("download", Row(list).Via);
        rig.Prompts.SetupFiles.Enqueue(true);
        await UpdateAsync(list);
        SetupFileQuestion asked = Assert.Single(rig.Prompts.SetupFilesAsked);
        Assert.Equal(("Update Tool from 1.2 to 1.3", Unclear, Path.GetDirectoryName(exe)), (asked.Update, asked.File, asked.Folder));
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, Unclear)], rig.Shell.Setups);
        Assert.Single(rig.Prompts.SetupsWaitedFor);
        Assert.Equal(["installer", "page"], Saved().Update);
        Assert.Contains("Tool is updated.", rig.Log.AllText, StringComparison.Ordinal);

        Assert.Equal("installer", Row(list).Via);
        await UpdateAsync(list);
        Assert.Single(rig.Prompts.SetupFilesAsked);
        Assert.Equal(2, rig.Shell.Setups.Count);
    }

    [Fact]
    public async Task Yes_is_remembered_when_the_setup_is_finished_later()
    {
        AppList list = List();
        rig.Shell.OnSetup = null;
        rig.Prompts.SetupFiles.Enqueue(true);
        await UpdateAsync(list);
        Assert.Contains("wasn't updated yet", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(["installer", "page"], Saved().Update);
    }

    [Fact]
    public async Task No_puts_the_file_in_the_old_ones_place_and_is_remembered()
    {
        AppList list = List();
        rig.Prompts.SetupFiles.Enqueue(false);
        await UpdateAsync(list);
        Assert.Empty(rig.Shell.Setups);
        Assert.Equal("MZ new", File.ReadAllText(exe));
        Assert.Equal(["replace", "page"], Saved().Update);
        await UpdateAsync(list);
        Assert.Single(rig.Prompts.SetupFilesAsked);
    }

    [Fact]
    public async Task No_closes_an_open_app_before_the_download_and_opens_it_again()
    {
        AppList list = List();
        rig.Shell.Running.Add("7zFM");
        rig.Prompts.SetupFiles.Enqueue(false);
        rig.Prompts.Close = q =>
        {
            Assert.Empty(rig.Http.Requests);
            q.AskToClose();
            return q.StillOpen().Count == 0;
        };
        await UpdateAsync(list);
        Assert.Equal("Close Tool to update it?", Assert.Single(rig.Prompts.ClosesAsked).Question);
        Assert.Equal("MZ new", File.ReadAllText(exe));
        Assert.Equal([exe], rig.Shell.Started);
    }

    [Fact]
    public async Task No_for_an_open_app_that_stays_open_changes_nothing()
    {
        AppList list = List();
        rig.Shell.Running.Add("7zFM");
        rig.Prompts.SetupFiles.Enqueue(false);
        await UpdateAsync(list);
        Assert.Single(rig.Prompts.ClosesAsked);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Shell.Started);
        Assert.Equal("MZ old", File.ReadAllText(exe));
        Assert.Equal(["download", "page"], Saved().Update);
    }

    [Fact]
    public async Task Yes_does_not_close_an_open_app()
    {
        AppList list = List();
        rig.Shell.Running.Add("7zFM");
        rig.Prompts.SetupFiles.Enqueue(true);
        await UpdateAsync(list);
        Assert.Empty(rig.Prompts.ClosesAsked);
        Assert.Single(rig.Shell.Setups);
    }

    [Fact]
    public async Task No_for_a_file_that_is_a_setup_inside_changes_nothing()
    {
        AppList list = List();
        served = "MZ .. Nullsoft.NSIS ..";
        rig.Prompts.SetupFiles.Enqueue(false);
        await UpdateAsync(list);
        Assert.Equal("MZ old", File.ReadAllText(exe));
        Assert.Contains("looks like a setup", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(["download", "page"], Saved().Update);
    }

    [Fact]
    public async Task Cancel_downloads_and_changes_nothing()
    {
        AppList list = List();
        await UpdateAsync(list);
        Assert.Single(rig.Prompts.SetupFilesAsked);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Shell.Setups);
        Assert.Equal(["download", "page"], Saved().Update);
    }

    [Theory]
    [InlineData("tool-setup-1.3.exe")]
    [InlineData("tool-1.3.msi")]
    public async Task A_file_that_is_called_a_setup_runs_without_asking(string file)
    {
        AppList list = List();
        Assert.Equal("installer", Row(list, file).Via);
        await UpdateAsync(list, file);
        Assert.Empty(rig.Prompts.SetupFilesAsked);
        Assert.Single(rig.Prompts.SetupsWaitedFor);
        Assert.Equal(["installer", "page"], Saved().Update);
    }

    [Theory]
    [InlineData(Unclear, false, "download")] // picked in Edit
    [InlineData("tool-setup-1.3.exe", false, "download")]
    [InlineData("tool.zip", null, "download")]
    public async Task Download_is_left_alone_when_it_was_picked_or_the_file_is_an_archive(string file, bool? renameFile, string via)
    {
        AppList list = List(renameFile);
        Assert.Equal(via, Row(list, file).Via);
        await UpdateAsync(list, file);
        Assert.Empty(rig.Prompts.SetupFilesAsked);
        Assert.Empty(rig.Shell.Setups);
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, file)], rig.Shell.Shown);
        Assert.Equal(["download", "page"], Saved().Update);
    }

    [Fact]
    public async Task Update_all_asks_when_it_gets_to_the_app_and_cancel_skips_only_that_app()
    {
        string other = rig.Dir.Write("Other/tool.exe", "MZ old");
        AppList list = List();
        var second = new AppEntry(new JsonObject { ["name"] = "Other", ["exe"] = other, ["source"] = "github", ["repo"] = "o/tool", ["update"] = new JsonArray("replace") });
        AppRow unclear = Row(list);
        ReleaseAsset file = new("tool-1.3.exe", Site + "tool-1.3.exe");
        var clear = new AppRow
        {
            Entry = second, Status = Statuses.Update, Installed = "1.2", Latest = "v1.3", LatestTag = "v1.3", Released = "",
            InstalledCell = new VersionCell("1.2", false, ""), LatestCell = new VersionCell("1.3", false, ""),
            Methods = second.Update, Page = "", Exe = other, Assets = [file],
        };
        rig.Prompts.Ticks.Enqueue([0, 1]);
        await new Updater(rig.Ctx, list).UpdateAllAsync([unclear, clear]);
        Assert.Single(rig.Prompts.SetupFilesAsked);
        Assert.Equal("MZ new", File.ReadAllText(other));
        Assert.Contains("Finished: Other", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not updated (see above): Tool", rig.Log.AllText, StringComparison.Ordinal);
        Assert.True(rig.Log.AllText.IndexOf("Other: 1.2", StringComparison.Ordinal) < rig.Log.AllText.IndexOf("Tool: 1.2", StringComparison.Ordinal)); // what may need the person comes last
    }

    [Fact]
    public async Task Update_all_counts_an_app_whose_setup_ran_as_finished()
    {
        AppList list = List();
        rig.Prompts.Ticks.Enqueue([0]);
        rig.Prompts.SetupFiles.Enqueue(true);
        await new Updater(rig.Ctx, list).UpdateAllAsync([Row(list)]);
        Assert.Contains("Finished: Tool", rig.Log.AllText, StringComparison.Ordinal);
    }
}
