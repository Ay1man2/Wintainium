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
        foreach (string name in new[] { "tool-1.3.exe", "tool-1.4.exe", "tool-1.5.exe", "tool-setup-1.3.exe", "tool.zip", "app.exe", "7z2601-x64.exe" })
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

    private static AppRow Row(AppList list, string file = "tool-1.3.exe", string tag = "v1.3", string installed = "1.2", InstalledProgram? windows = null)
    {
        ReleaseAsset[] assets = [new ReleaseAsset(file, Site + file)];
        AppEntry tool = list.Find("Tool")!;
        return new()
        {
            Entry = tool, Status = Statuses.Update, Installed = installed, Latest = tag, LatestTag = tag, Released = "",
            InstalledCell = new VersionCell(installed, false, ""), LatestCell = new VersionCell(tag.TrimStart('v'), false, ""),
            Methods = InPlace.Methods(tool, assets, () => windows is null ? [] : [windows]), Page = "", Exe = tool.ExpandedExe, Assets = assets,
        };
    }

    private Task<UpdateResult> RunAsync(AppList list, AppRow row, CancellationToken cancel = default) =>
        new Updater(rig.Ctx, list).InvokeMethodAsync(row, "replace", yes: true, cancel: cancel);

    [Fact]
    public async Task The_new_exe_takes_the_old_ones_place_and_name()
    {
        AppList list = List(rename: false);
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
        AppList list = List(rename: false);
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
        AppList list = List(rename: false);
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
        AppList list = List(rename: false);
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
        AppList list = List(rename: false);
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
        AppList list = List(rename: false);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => RunAsync(list, Row(list), cancel.Token));
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
    }

    [Theory]
    [InlineData("replace", "Finished: Tool")]
    [InlineData("download", "Only downloaded (put the new file in place yourself): Tool")]
    public async Task Update_all_says_what_was_only_downloaded(string method, string expected)
    {
        AppList list = List(rename: false); // chosen, so "download" stays what it is
        list.Find("Tool")!.Update = [method];
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, list).UpdateAllAsync([Row(list)]);
        Assert.Contains(expected, rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(method == "replace", rig.Log.AllText.Contains("Finished: Tool", StringComparison.Ordinal));
    }

    /// <summary>An app from before "replace", or one Scan added: nobody was asked yet.</summary>
    private AppList Unasked(string exe = "tool-1.2.exe", string method = "download")
    {
        rig.Dir.Write("Tools/" + exe, "MZ old");
        AppList list = List(exe: exe);
        list.Find("Tool")!.Update = [method, "page"];
        return list;
    }

    [Theory]
    [InlineData("download", false)]
    [InlineData("download", true)]
    [InlineData("replace", true)]
    public async Task The_first_update_asks_once_what_the_file_is_called(string method, bool rename)
    {
        AppList list = Unasked(method: method);
        rig.Prompts.Renames.Enqueue(rename);
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list));
        RenameQuestion asked = Assert.Single(rig.Prompts.RenamesAsked);
        Assert.Equal(("Update Tool from 1.2 to 1.3", Tools, "tool-1.2.exe", "tool-1.3.exe"), (asked.Update, asked.Folder, asked.Now, asked.Next));
        string now = At(rename ? "tool-1.3.exe" : "tool-1.2.exe");
        Assert.Equal("MZ new", File.ReadAllText(now));
        AppEntry saved = Saved().Find("Tool")!;
        Assert.Equal((now, rename), (saved.Exe, saved.RenameFile));
        Assert.Equal(["replace", "page"], saved.Update);
        Assert.Empty(rig.Shell.Shown);

        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list, "tool-1.4.exe", "v1.4", "1.3"));
        Assert.Single(rig.Prompts.RenamesAsked);
        Assert.Equal(At(rename ? "tool-1.4.exe" : "tool-1.2.exe"), Saved().Find("Tool")!.Exe);
    }

    [Fact]
    public async Task Cancelling_the_name_question_downloads_and_changes_nothing()
    {
        AppList list = Unasked();
        string before = list.Find("Tool")!.Json.ToJsonString();
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list));
        Assert.Single(rig.Prompts.RenamesAsked);
        Assert.Empty(rig.Http.Requests);
        Assert.Equal(before, list.Find("Tool")!.Json.ToJsonString());
        Assert.Equal(["other.exe", "tool-1.2.exe"], Here);
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_without_a_version_stays_without_asking()
    {
        AppList list = Unasked("tool.exe");
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list));
        Assert.Empty(rig.Prompts.RenamesAsked);
        Assert.Equal("MZ new", File.ReadAllText(At("tool.exe")));
        Assert.Equal(["replace", "page"], Saved().Find("Tool")!.Update);
        Assert.Equal(At("tool.exe"), Saved().Find("Tool")!.Exe);
    }

    [Theory]
    [InlineData("tool.zip", null)]
    [InlineData("tool-setup-1.3.exe", null)]
    [InlineData("tool-1.3.exe", false)] // picked in Edit
    public async Task Download_stays_for_other_files_and_when_it_was_chosen(string file, bool? chosen)
    {
        AppList list = Unasked();
        list.Find("Tool")!.RenameFile = chosen;
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list, file));
        Assert.Empty(rig.Prompts.RenamesAsked);
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, file)], rig.Shell.Shown);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal(["download", "page"], list.Find("Tool")!.Update);
    }

    [Theory]
    [InlineData("7zFM.exe", "7z2601-x64.exe", false)] // a setup that isn't called one, for a program of another name
    [InlineData("tool.exe", "tool-1.3.exe", true)] // called like the program, but a setup put that there
    public async Task An_installed_program_is_never_replaced_by_itself(string exe, string file, bool listed)
    {
        AppList list = Unasked(exe);
        var windows = new InstalledProgram("k", "Tool", "", Tools, "") { IsApp = true };
        AppRow row = Row(list, file, windows: listed ? windows : null);
        Assert.Equal("download", row.Via);
        await new Updater(rig.Ctx, list).UpdateNowAsync(row);
        Assert.Empty(rig.Prompts.RenamesAsked);
        Assert.Equal("MZ old", File.ReadAllText(At(exe)));
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, file)], rig.Shell.Shown);
        Assert.Equal(["download", "page"], list.Find("Tool")!.Update);
    }

    [Fact]
    public async Task Download_picked_from_the_list_only_downloads()
    {
        AppList list = Unasked();
        list.Find("Tool")!.Update = ["zip", "download", "page"];
        rig.Prompts.Choices.Enqueue(1);
        await new Updater(rig.Ctx, list).UpdateAppAsync(Row(list));
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, "tool-1.3.exe")], rig.Shell.Shown);
        Assert.Equal(["zip", "download", "page"], list.Find("Tool")!.Update);
    }

    [Fact]
    public async Task A_replace_that_fails_shows_the_download()
    {
        AppList list = List(rename: false);
        rig.Progress.OnSeen = s =>
        {
            if (s == "working, no cancel")
            {
                File.WriteAllText(At("tool-1.2.exe.backup-20261127-1430"), "in the way"); // no backup folder can be made
            }
        };
        Assert.Equal(UpdateResult.NotDone, await RunAsync(list, Row(list)));
        string file = Assert.Single(rig.Shell.Shown);
        Assert.Equal("MZ new", File.ReadAllText(file));
        Assert.Contains($"The download is saved at: {file}", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("MZ old", File.ReadAllText(At("tool-1.2.exe")));
    }

    [Theory]
    [InlineData("rufus-4.15.exe", "rufus-4.16.exe", true)]
    [InlineData("rufus.exe", "rufus-4.16p.exe", false)]
    [InlineData("Tool.exe", "tool_v1.3_windows_x64_portable.exe", true)]
    [InlineData("tool-x86.exe", "tool-1.3-beta.2-win64.exe", true)]
    [InlineData("yt-dlp.exe", "yt-dlp_x86.exe", true)]
    [InlineData("7zFM.exe", "7z2601-x64.exe", false)]
    [InlineData("tool.exe", "tool-helper-1.3.exe", false)]
    [InlineData("tool.exe", "tool-setup-1.3.exe", false)]
    [InlineData("tool.exe", "tool-1.3.zip", false)]
    [InlineData("1.2.exe", "1.3.exe", false)]
    public void Only_a_file_called_like_the_program_is_the_app(string exe, string file, bool fits) => Assert.Equal(fits, InPlace.Fits("/x/" + exe, file));

    [Fact]
    public async Task Update_all_asks_too_and_counts_it_as_finished()
    {
        AppList list = Unasked();
        rig.Prompts.Ticks.Enqueue([0]);
        rig.Prompts.Renames.Enqueue(false);
        await new Updater(rig.Ctx, list).UpdateAllAsync([Row(list)]);
        Assert.Contains("replace file)", rig.Prompts.Asked[0], StringComparison.Ordinal);
        Assert.Contains("Finished: Tool", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("MZ new", File.ReadAllText(At("tool-1.2.exe")));
    }

    [Fact]
    public async Task A_running_app_on_download_is_noticed_before_the_question()
    {
        rig.Shell.Running.Add("tool-1.2");
        AppList list = Unasked();
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(list));
        Assert.Empty(rig.Prompts.RenamesAsked);
        Assert.Empty(rig.Http.Requests);
    }

    [Theory]
    [InlineData("rufus-4.16.exe", "rufus-4.17.exe")]
    [InlineData("rufus-4.16p.exe", "rufus-4.17p.exe")]
    [InlineData("Tool_v2.exe", "Tool_v3.exe")]
    [InlineData("tool-v1.2.9-win64.exe", "tool-v1.2.10-win64.exe")]
    [InlineData("tool-x86_64-1.09.exe", "tool-x86_64-1.10.exe")]
    [InlineData("7zr2301.exe", "7zr2302.exe")]
    [InlineData("tool-2026-12-24.exe", "tool-2026-12-25.exe")]
    [InlineData("tool.exe", null)]
    [InlineData("tool2.exe", null)]
    [InlineData("x264.exe", null)]
    [InlineData("tool-301.exe", "tool-302.exe")]
    [InlineData("tool-x86_64.exe", null)]
    [InlineData("tool-win32.exe", null)]
    [InlineData("tool-arm64.exe", null)]
    public void Names_with_a_version_are_recognized(string name, string? next) => Assert.Equal(next, FileRules.NextVersionName(name));
}
