using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>X-62: an app that is one .exe is replaced where it is. X-63: the file can get the new version's name.</summary>
public sealed class ReplaceExeTests : IDisposable
{
    private const string Site = "https://github.com/o/tool/releases/download/";
    private readonly InstallRig rig;
    private string served = "MZ new";

    public ReplaceExeTests()
    {
        var http = new FakeHttp();
        foreach (string name in new[] { "tool-1.3.exe", "tool-1.4.exe", "tool-1.5.exe", "tool-setup-1.3.exe", "tool.zip", "app.exe" })
        {
            http.On(Site + name, _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.UTF8.GetBytes(served)) });
        }

        rig = new InstallRig(http);
        rig.Dir.Write("Tools/other.exe", "MZ other");
        rig.Dir.Write("Tools/tool-1.2.exe", "MZ old");
    }

    public void Dispose() => rig.Dispose();

    private string Tools => rig.Dir.File("Tools");

    private string At(string name) => Path.Combine(Tools, name);

    private string[] Here => [.. Directory.GetFileSystemEntries(Tools).Select(p => Path.GetFileName(p)!).Order(StringComparer.Ordinal)];

    private AppList List(bool? rename = null, string exe = "tool-1.2.exe")
    {
        var tool = new JsonObject { ["name"] = "Tool", ["exe"] = At(exe), ["source"] = "github", ["repo"] = "o/tool", ["update"] = new JsonArray("replace", "page") };
        if (rename is bool r)
        {
            tool["renameFile"] = r;
        }

        return AppList.Load(rig.Dir.Write("wintainium-apps.json", new JsonArray(tool).ToJsonString()), NullLog.Instance);
    }

    private AppList Saved() => AppList.Load(rig.Dir.File("wintainium-apps.json"), NullLog.Instance);

    private static AppRow Row(AppList list, string file = "tool-1.3.exe", string tag = "v1.3", string installed = "1.2") => new()
    {
        Entry = list.Find("Tool")!, Status = Statuses.Update, Installed = installed, Latest = tag, LatestTag = tag, Released = "",
        Methods = list.Find("Tool")!.Update, Page = "", Exe = list.Find("Tool")!.ExpandedExe, Assets = [new ReleaseAsset(file, Site + file)],
    };

    private Task<UpdateResult> RunAsync(AppList list, AppRow row, CancellationToken cancel = default) =>
        new Updater(rig.Ctx, list).InvokeMethodAsync(row, "replace", yes: true, cancel: cancel);

    [Fact]
    public async Task The_new_exe_takes_the_old_ones_place_and_name()
    {
        AppList list = List();
        rig.Shortcuts.Targets["Tool"] = At("tool-1.2.exe");
        Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list)));
        Assert.Equal(["other.exe", "tool-1.2.exe", "tool-1.2.exe.backup-20261127-1430"], Here);
        Assert.Equal("MZ new", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe.backup-20261127-1430/tool-1.2.exe")));
        Assert.False(File.Exists(At("tool-1.2.exe.backup-20261127-1430/other.exe"))); // only the app's own file
        Assert.Equal(At("tool-1.2.exe"), Saved().Find("Tool")!.Exe);
        Assert.Equal(At("tool-1.2.exe"), rig.Shortcuts.Targets["Tool"]);
        Assert.Empty(rig.Shell.Shown);
    }

    [Fact]
    public async Task The_file_gets_the_new_name_when_that_was_chosen()
    {
        AppList list = List(rename: true);
        list.Find("Tool")!.Launch = At("tool-1.2.exe");
        rig.Shortcuts.Targets["Tool"] = At("tool-1.2.exe");
        rig.Shortcuts.Targets["For everyone"] = At("tool-1.2.exe");
        rig.Shortcuts.Targets["Other"] = At("other.exe");
        rig.Shortcuts.Locked.Add("For everyone");
        Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list)));
        Assert.Equal(["other.exe", "tool-1.3.exe", "tool-1.3.exe.backup-20261127-1430"], Here);
        Assert.Equal((At("tool-1.3.exe"), At("tool-1.3.exe")), (Saved().Find("Tool")!.Exe, Saved().Find("Tool")!.Launch));
        Assert.Equal((At("tool-1.3.exe"), At("other.exe")), (rig.Shortcuts.Targets["Tool"], rig.Shortcuts.Targets["Other"]));
        Assert.Contains("still open tool-1.2.exe and could not be changed: For everyone", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Undo_brings_the_old_file_and_its_name_back(bool rename)
    {
        AppList list = List(rename);
        rig.Shortcuts.Targets["Tool"] = At("tool-1.2.exe");
        rig.Dir.Write("Tools/settings.ini", "mine");
        await RunAsync(list, Row(list));
        AppRow row = Row(list);
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(new Updater(rig.Ctx, list).Undo(row));
        Assert.Equal(["other.exe", "settings.ini", "tool-1.2.exe"], Here);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal((At("tool-1.2.exe"), "v1.3"), (Saved().Find("Tool")!.Exe, Saved().Find("Tool")!.SkipTag));
        Assert.Equal(At("tool-1.2.exe"), rig.Shortcuts.Targets["Tool"]);
        Assert.Contains("from the backup of 2026-11-27 14:30", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Null(UndoUpdate.Find(list.Find("Tool")!, out _));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_newest_two_backups_stay_also_after_renames(bool rename)
    {
        AppList list = List(rename);
        rig.Dir.Write("Tools/other.exe.backup-20200101-0000/other.exe", "MZ");
        string installed = "1.2";
        foreach (string v in new[] { "1.3", "1.4", "1.5" })
        {
            rig.Now = rig.Now.AddDays(1);
            served = "MZ " + v;
            Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list, $"tool-{v}.exe", "v" + v, installed)));
            installed = v;
        }

        string[] backups = [.. Directory.GetDirectories(Tools, "tool*")];
        Assert.Equal(2, backups.Length);
        Assert.Contains(Directory.GetDirectories(Tools), d => d.EndsWith("other.exe.backup-20200101-0000", StringComparison.Ordinal));

        // and both can be undone, one after the other
        rig.Prompts.Choices.Enqueue(1);
        rig.Prompts.Confirms.Enqueue(true);
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(new Updater(rig.Ctx, list).Undo(Row(list, "tool-1.5.exe", "v1.5")));
        Assert.True(new Updater(rig.Ctx, list).Undo(Row(list, "tool-1.5.exe", "v1.5")));
        Assert.Equal("MZ 1.3", File.ReadAllText(Saved().Find("Tool")!.Exe));
    }

    [Theory]
    [InlineData("tool-setup-1.3.exe", "MZ new", "looks like a setup")]
    [InlineData("tool-1.3.exe", "MZ .. Nullsoft.NSIS ..", "looks like a setup")]
    [InlineData("tool-1.3.exe", "<html>not found</html>", "is not a Windows program")]
    [InlineData("tool.zip", "PK", "is not an .exe")]
    public async Task A_file_that_is_not_the_app_never_replaces_it(string file, string content, string why)
    {
        served = content;
        AppList list = List();
        Assert.Equal(UpdateResult.NotDone, await RunAsync(list, Row(list, file)));
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Contains(why, rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, file)], rig.Shell.Shown);
    }

    [Fact]
    public async Task A_portable_app_packed_with_a_setup_builder_is_replaced()
    {
        rig.Dir.Write("Tools/tool-1.2.exe", "MZ Nullsoft.NSIS old");
        served = "MZ Nullsoft.NSIS new";
        AppList list = List();
        Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list)));
        Assert.Equal(served, File.ReadAllText(At("tool-1.2.exe")));
    }

    [Theory]
    [InlineData("tool-1.2.ini", "tool-1.2.ini is named after it")]
    [InlineData("tool-1.3.exe", "already has a tool-1.3.exe")]
    public async Task The_name_stays_when_settings_or_another_file_would_be_lost(string besides, string why)
    {
        rig.Dir.Write("Tools/" + besides, "mine");
        AppList list = List(rename: true);
        Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list)));
        Assert.Equal("MZ new", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal("mine", File.ReadAllText(At(besides)));
        Assert.Contains(why, rig.Log.AllText, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    public async Task A_running_app_is_left_alone(int startsAfter)
    {
        rig.Shell.StartsAfterChecks = startsAfter;
        AppList list = List(rename: true);
        Assert.Equal(UpdateResult.Running, await RunAsync(list, Row(list)));
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
    }

    [Fact]
    public async Task Running_is_noticed_before_the_download()
    {
        rig.Shell.Running.Add("tool-1.2");
        AppList list = List();
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list));
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task A_rename_that_cannot_be_saved_changes_nothing()
    {
        AppList list = List(rename: true);
        AppRow row = Row(list);
        File.Delete(rig.Dir.File("wintainium-apps.json"));
        Directory.CreateDirectory(rig.Dir.File("wintainium-apps.json/in the way"));
        Assert.Equal(UpdateResult.NotDone, await RunAsync(list, row));
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal(At("tool-1.2.exe"), row.Entry.Exe);
    }

    [Fact]
    public async Task An_undo_that_cannot_be_saved_leaves_the_update()
    {
        AppList list = List(rename: true);
        rig.Shortcuts.Targets["Tool"] = At("tool-1.2.exe");
        await RunAsync(list, Row(list));
        string[] updated = Here;
        File.Delete(rig.Dir.File("wintainium-apps.json"));
        Directory.CreateDirectory(rig.Dir.File("wintainium-apps.json/in the way"));
        rig.Prompts.Choices.Enqueue(1);
        Assert.False(new Updater(rig.Ctx, list).Undo(Row(list)));
        Assert.Equal(updated, Here);
        Assert.Equal("MZ new", File.ReadAllText(At("tool-1.3.exe")));
        Assert.Equal((At("tool-1.3.exe"), At("tool-1.3.exe")), (list.Find("Tool")!.Exe, rig.Shortcuts.Targets["Tool"]));
        Assert.NotNull(UndoUpdate.Find(list.Find("Tool")!, out _));
    }

    [Theory]
    [InlineData("app.exe", "app.exe", null)]
    [InlineData("tool-1.2.exe", "tool-1.3.exe", true)]
    public async Task An_app_in_the_download_folder_is_backed_up_too(string exe, string release, bool? rename)
    {
        string old = rig.Dir.Write("dl/" + exe, "MZ old");
        AppList list = List(rename);
        list.Find("Tool")!.Exe = old;
        Assert.Equal(UpdateResult.Done, await RunAsync(list, Row(list, release)));
        string now = Path.Combine(rig.Ctx.DownloadDir, release);
        Assert.Equal(now, list.Find("Tool")!.Exe);
        Assert.Equal("MZ new", File.ReadAllText(now));
        Assert.Equal("MZ old", File.ReadAllText(Path.Combine(now + ".backup-20261127-1430", exe)));
    }

    [Fact]
    public async Task A_failed_download_leaves_an_app_in_the_download_folder()
    {
        string old = rig.Dir.Write("dl/gone.exe", "MZ old");
        AppList list = List();
        list.Find("Tool")!.Exe = old;
        Assert.Equal(UpdateResult.NotDone, await RunAsync(list, Row(list, "gone.exe")));
        Assert.Equal("MZ old", File.ReadAllText(old));
    }

    [Fact]
    public async Task Cancel_works_until_the_program_is_changed()
    {
        using var cancel = new CancellationTokenSource();
        rig.Progress.OnSeen = s =>
        {
            if (s == "working, no cancel")
            {
                cancel.Cancel();
            }
        };
        AppList list = List();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(list, Row(list), cancel.Token));
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
    }

    [Theory]
    [InlineData("replace", "Finished: Tool")]
    [InlineData("download", "Only downloaded (put the new file in place yourself): Tool")]
    public async Task Update_all_says_what_was_only_downloaded(string method, string expected)
    {
        AppList list = List();
        list.Find("Tool")!.Update = [method];
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, list).UpdateAllAsync([Row(list)]);
        Assert.Contains(expected, rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(method == "replace", rig.Log.AllText.Contains("Finished: Tool", StringComparison.Ordinal));
    }
}
