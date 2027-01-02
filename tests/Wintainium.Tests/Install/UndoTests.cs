using System.ComponentModel;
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

namespace Wintainium.Tests.Install;

/// <summary>X-28: "Undo last update". X-34: the shorter box after an update, and Windows' own question answered with No.</summary>
public sealed class UndoTests : IDisposable
{
    private const string ZipUrl = "https://github.com/o/tool/releases/download/v2/tool.zip";
    private static readonly DateTime OldDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);
    private static readonly DateTime SavedLater = new(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);

    private readonly InstallRig rig;
    private byte[] zipBytes = [];

    public UndoTests()
    {
        rig = new InstallRig(new FakeHttp().On(ZipUrl, _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) }));
    }

    public void Dispose() => rig.Dispose();

    private string Exe => At("Tool.exe");

    private string[] Backups => [.. Directory.GetDirectories(rig.Dir.File("apps"), "*.backup-*").Order(StringComparer.Ordinal)];

    private string At(string rel) => rig.Dir.File("apps/Tool/" + rel);

    private string Text(string rel) => File.ReadAllText(At(rel));

    /// <summary>A file of the old version, dated back.</summary>
    private void Old(string rel, string text = "old") => File.SetLastWriteTimeUtc(rig.Dir.Write("apps/Tool/" + rel, text), OldDate);

    /// <summary>What the user or the app writes after the update.</summary>
    private void Later(string rel, string text) => File.SetLastWriteTimeUtc(rig.Dir.Write("apps/Tool/" + rel, text), SavedLater);

    private static byte[] MakeZip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                ZipArchiveEntry e = zip.CreateEntry(name);
                e.LastWriteTime = new DateTimeOffset(2026, 11, 1, 0, 0, 0, TimeSpan.Zero);
                using Stream s = e.Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return ms.ToArray();
    }

    private AppList List(string extra = "")
    {
        string json = new JsonArray(new JsonObject
        {
            ["name"] = "Tool", ["exe"] = Exe, ["source"] = "github", ["repo"] = "o/tool", ["update"] = new JsonArray("zip"),
        }).ToJsonString();
        return AppList.Load(rig.Dir.Write("wintainium-apps.json", json.Replace("\"name\"", extra + "\"name\"", StringComparison.Ordinal)), NullLog.Instance);
    }

    private AppRow Row(AppList list, string tag = "v2", string installed = "1.0") => new()
    {
        Entry = list.Find("Tool")!, Status = Statuses.Update, Installed = installed, Latest = tag, LatestTag = tag, Released = "",
        Methods = ["zip"], Page = "", Exe = Exe, Assets = [new ReleaseAsset("tool.zip", ZipUrl)],
    };

    /// <summary>Updates Tool with a release of these files. Leftover files are only logged.</summary>
    private async Task<Updater> UpdateAsync(AppList list, AppRow row, params (string Name, string Text)[] files)
    {
        zipBytes = MakeZip(files);
        var u = new Updater(rig.Ctx, list);
        Assert.Equal(UpdateResult.Done, await u.InvokeMethodAsync(row, "zip", yes: true, offerFolder: false));
        return u;
    }

    private string[] Snapshot() =>
        [.. Directory.GetFileSystemEntries(At(""), "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(At(""), p) + (File.Exists(p) ? "=" + File.ReadAllText(p) + "@" + File.GetLastWriteTimeUtc(p).Ticks : "/"))];

    [Fact(DisplayName = "X-28: undo puts the folder back exactly as it was before the update")]
    public async Task Undo_puts_everything_back()
    {
        Old("Tool.exe");
        Old("a.dll");
        Old("shader/mine.fs", "my own");
        Old("data", "a file");
        Old("save.dat", "s");
        string[] before = Snapshot();
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"), ("docs/deep/n.txt", "new"), ("shader", "now a file"), ("data/x", "now a folder"));
        Assert.NotEqual(before, Snapshot());

        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal(before, Snapshot());
        Assert.Contains("Done. Tool is back to 1.0.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("had changed after the update", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(rig.Ctx.TempDir));
        Assert.True(Directory.Exists(Assert.Single(Backups))); // still there, for anything else in it
        Assert.Null(UndoUpdate.Find(row.Entry, out _)); // and used only once
    }

    [Fact(DisplayName = "X-28: saves and settings changed after the update stay, also when the release has a file of that name")]
    public async Task Undo_keeps_what_changed_after_the_update()
    {
        Old("Tool.exe");
        Old("config.ini", "old settings");
        Old("saves/1.sav", "old save");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("config.ini", "default"), ("themes/dark.css", "d"), ("themes/light.css", "l"));
        Later("config.ini", "my settings");
        Later("saves/1.sav", "newer save");
        Later("saves/2.sav", "another");
        Later("themes/dark.css", "my theme");

        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal("old", Text("Tool.exe"));
        Assert.Equal("my settings", Text("config.ini"));
        Assert.Equal("newer save", Text("saves/1.sav"));
        Assert.Equal("another", Text("saves/2.sav"));
        Assert.Equal("my theme", Text("themes/dark.css"));
        Assert.False(File.Exists(At("themes/light.css")));
        Assert.Equal("old settings", File.ReadAllText(Path.Combine(Assert.Single(Backups), "config.ini")));
        Assert.Contains("2 file(s) had changed after the update and stay as they are now", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("    config.ini\n", rig.Log.AllText.ReplaceLineEndings("\n"), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_new_date_alone_is_not_a_change()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("b.dll", "new"));
        File.SetLastWriteTimeUtc(Exe, SavedLater); // the download mark was removed
        File.SetLastWriteTimeUtc(At("b.dll"), SavedLater);
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(u.Undo(row));
        Assert.Equal("old", Text("Tool.exe"));
        Assert.False(File.Exists(At("b.dll")));
    }

    [Fact(DisplayName = "X-28: links in the app folder stay links")]
    public async Task Undo_keeps_links()
    {
        if (OperatingSystem.IsWindows())
        {
            return; // making links needs special rights there
        }

        Old("Tool.exe");
        string saves = rig.Dir.File("elsewhere/saves");
        Directory.CreateDirectory(saves);
        File.WriteAllText(rig.Dir.File("elsewhere/readme.txt"), "old");
        Directory.CreateSymbolicLink(At("saves"), saves);
        File.CreateSymbolicLink(At("readme.txt"), rig.Dir.File("elsewhere/readme.txt"));
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("saves/default.sav", "new"), ("readme.txt", "new"));
        Later("saves/1.sav", "mine");
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal(saves, new DirectoryInfo(At("saves")).LinkTarget);
        Assert.NotNull(new FileInfo(At("readme.txt")).LinkTarget);
        Assert.Equal("old", File.ReadAllText(rig.Dir.File("elsewhere/readme.txt")));
        Assert.Equal([Path.Combine(saves, "1.sav")], Directory.GetFiles(saves));
    }

    [Fact(DisplayName = "X-70: undo of a paused app doesn't offer to skip, since nothing is offered")]
    public async Task Undo_of_a_paused_app()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"));
        row.Entry.Paused = true;
        rig.Prompts.Confirms.Enqueue(true);
        Assert.True(u.Undo(row));
        Assert.Equal("Undo the update of Tool from 1.0 to v2?", Assert.Single(rig.Prompts.Asked));
        AppEntry saved = AppList.Load(list.FilePath, NullLog.Instance).Find("Tool")!;
        Assert.Equal("", saved.SkipTag);
        Assert.Equal(Statuses.Paused, Check(saved).Status);
    }

    [Fact(DisplayName = "X-28: undo and skip in one step; the row says skipped, not up to date")]
    public async Task Undo_and_skip()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"));
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(u.Undo(row));
        Assert.Equal("Undo the update of Tool from 1.0 to v2?: Undo, and skip v2 until a newer version is out | Undo, and keep offering v2", Assert.Single(rig.Prompts.Asked));
        Assert.Equal(0, rig.Prompts.EnterPicks[^1]);
        AppEntry saved = AppList.Load(list.FilePath, NullLog.Instance).Find("Tool")!;
        Assert.Equal("v2", saved.SkipTag);
        Assert.Equal(Statuses.Skipped, Check(saved).Status);

        // updated again on purpose, then undone the other way
        rig.Now = rig.Now.AddHours(1);
        await UpdateAsync(list, row, ("Tool.exe", "new"));
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        saved = AppList.Load(list.FilePath, NullLog.Instance).Find("Tool")!;
        Assert.Equal("", saved.SkipTag);
        Assert.Equal(Statuses.Update, Check(saved).Status);
    }

    private static AppRow Check(AppEntry e) => StatusEngine.BuildRow(
        e, new LookupResult { Release = new ReleaseInfo { Tag = "v2", Date = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc) } }, new FileExeProbe().Probe(e.ExpandedExe), 3, goldSelf: false);

    [Fact]
    public async Task Cancelling_or_a_running_app_changes_nothing()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"));
        string[] updated = Snapshot();
        rig.Prompts.Choices.Enqueue(null);
        Assert.False(u.Undo(row));
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        rig.Shell.Running.Add("Tool");
        Assert.False(u.Undo(row));
        Assert.Single(rig.Prompts.Asked);
        Assert.Contains("Tool is running. Close it and try again.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(updated, Snapshot());
        rig.Shell.Running.Clear();
        rig.Shell.StartsAfterChecks = 1; // started while the question was open
        rig.Prompts.Choices.Enqueue(0);
        Assert.False(u.Undo(row));
        Assert.Equal(updated, Snapshot());
        Assert.Equal("", list.Find("Tool")!.SkipTag);
    }

    [Fact(DisplayName = "X-28: an undo that fails part-way puts the new version back and can be tried again")]
    public async Task A_failed_undo_is_taken_back()
    {
        Old("Tool.exe");
        Old("a.dll");
        Old("z.dll");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"), ("n/new.dll", "new"), ("z.dll", "new"));
        string[] updated = Snapshot();
        string saved = Path.Combine(Assert.Single(Backups), "z.dll");
        rig.Progress.OnSeen = _ => File.Delete(saved); // after the check that the backup is complete
        rig.Prompts.Choices.Enqueue(0);
        Assert.False(u.Undo(row));
        Assert.Equal(updated, Snapshot());
        Assert.Contains("The undo stopped part-way, and", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("was put back as it was", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("", list.Find("Tool")!.SkipTag);

        rig.Progress.OnSeen = null;
        rig.Prompts.Choices.Enqueue(0);
        Assert.False(u.Undo(row));
        Assert.Contains("is not complete any more: 1 file(s) are missing, such as z.dll. Nothing was changed.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(updated, Snapshot());

        File.WriteAllText(saved, "old");
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(u.Undo(row));
        Assert.Equal("old", Text("z.dll"));
        Assert.False(Directory.Exists(At("n")));
    }

    [WindowsTheory(DisplayName = "X-28: a file in use stops the undo, and nothing is reported as lost")]
    [InlineData("Tool.exe")]
    [InlineData("m.dll")]
    public async Task A_file_in_use_stops_the_undo(string inUse)
    {
        Old("Tool.exe");
        Old("a.dll");
        Old("m.dll");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"), ("m.dll", "new"), ("n.dll", "new"));
        string[] updated = Snapshot();
        rig.Prompts.Choices.Enqueue(0);
        using (new FileStream(At(inUse), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            Assert.False(u.Undo(row));
            Assert.Equal(updated, Snapshot());
        }

        Assert.Contains("was put back as it was", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("could not be put back", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFileSystemEntries(rig.Ctx.TempDir));
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(u.Undo(row));
    }

    [Theory(DisplayName = "X-28: a file that can't be read stops the undo instead of being taken for a changed one")]
    [InlineData("Tool.exe", "can't be read, most likely because it is in use. Nothing was changed.")]
    [InlineData("m.dll", "was put back as it was")]
    public async Task An_unreadable_file_stops_the_undo(string inUse, string says)
    {
        Old("Tool.exe");
        Old("m.dll");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"), ("m.dll", "new"));
        string[] updated = Snapshot();
        rig.Prompts.Choices.Enqueue(0);
        using (new FileStream(At(inUse), FileMode.Open, FileAccess.Read, FileShare.None))
        {
            Assert.False(u.Undo(row));
        }

        Assert.Equal(updated, Snapshot());
        Assert.Contains(says, rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("", list.Find("Tool")!.SkipTag);
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal("old", Text(inUse));
        Assert.DoesNotContain("had changed after the update", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "X-28: a change that keeps a file's size and date is still a change")]
    [InlineData("config.ini", true)]
    [InlineData("Tool.exe", false)]
    public async Task Same_size_and_date_is_not_trusted(string changed, bool undone)
    {
        Old("Tool.exe");
        Old("config.ini", "vsync=2");
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "vsync=1"), ("config.ini", "vsync=1"));
        DateTime date = File.GetLastWriteTimeUtc(At(changed));
        File.WriteAllText(At(changed), "vsync=0");
        File.SetLastWriteTimeUtc(At(changed), date);
        rig.Prompts.Choices.Enqueue(1);
        Assert.Equal(undone, u.Undo(row));
        Assert.Equal("vsync=0", Text(changed));
        Assert.Contains(undone ? "1 file(s) had changed after the update" : "was changed after its last update", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-28: an undo that was cut short is finished by the next one")]
    public async Task A_cut_short_undo_can_be_finished()
    {
        Old("Tool.exe");
        Old("a.dll");
        Old("b.dll");
        string[] before = Snapshot();
        AppList list = List();
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"), ("b.dll", "new"), ("n.dll", "new"));
        File.Copy(Path.Combine(Assert.Single(Backups), "a.dll"), At("a.dll"), overwrite: true);
        File.Delete(At("n.dll"));
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal(before, Snapshot());
        Assert.DoesNotContain("had changed after the update", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-28: the update before the last one can be undone next")]
    public async Task Two_updates_undone_one_after_the_other()
    {
        Old("Tool.exe", "one");
        string[] before = Snapshot();
        AppList list = List();
        AppRow second = Row(list, "v2");
        await UpdateAsync(list, second, ("Tool.exe", "second"));
        rig.Now = rig.Now.AddDays(1);
        AppRow third = Row(list, "v3", "2.0");
        Updater u = await UpdateAsync(list, third, ("Tool.exe", "thirdd"), ("n.dll", "3"));
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(third));
        Assert.Equal("second", Text("Tool.exe"));

        rig.Prompts.Confirms.Enqueue(true); // v3 is the latest, so skipping v2 is not offered
        Assert.True(u.Undo(third));
        Assert.Equal(before, Snapshot());
        Assert.Equal("Undo the update of Tool from 1.0 to v2?", rig.Prompts.Asked[^1]);
    }

    [Fact]
    public async Task Not_offered_without_a_record_or_after_another_update()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        Assert.Null(UndoUpdate.Find(row.Entry, out string why));
        Assert.Contains("There is no update of Tool to undo", why, StringComparison.Ordinal);

        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"));
        Assert.NotNull(UndoUpdate.Find(row.Entry, out why));
        Assert.Equal("", why);

        // a backup of a later update that failed has no record and doesn't count
        Directory.CreateDirectory(rig.Dir.File("apps/Tool.backup-20261231-0000"));
        Assert.NotNull(UndoUpdate.Find(row.Entry, out _));

        // another app in the same folder has its own updates
        string other = rig.Dir.Write("apps/Tool/Other.exe", "x");
        Assert.Null(UndoUpdate.Find(new AppEntry(new JsonObject { ["name"] = "Other", ["exe"] = other }), out _));

        // the app updated itself
        Later("Tool.exe", "newer");
        Assert.Null(UndoUpdate.Find(row.Entry, out why));
        Assert.Contains("was changed after its last update", why, StringComparison.Ordinal);
        Assert.False(u.Undo(row));
        Assert.Empty(rig.Prompts.Asked);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("not json")]
    [InlineData("[1]")]
    [InlineData("OUTSIDE")]
    [InlineData("OTHER")]
    public async Task A_record_that_cannot_be_trusted_is_ignored(string text)
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        await UpdateAsync(list, row, ("Tool.exe", "new"), ("a.dll", "new"));
        string file = Path.Combine(Assert.Single(Backups), "wintainium-update.json");
        string good = File.ReadAllText(file);
        File.WriteAllText(file, text switch
        {
            "OUTSIDE" => good.Replace("a.dll", "../../a.dll", StringComparison.Ordinal),
            "OTHER" => good.Replace("Tool.backup-", "Other.backup-", StringComparison.Ordinal),
            _ => text,
        });
        Assert.Null(UndoUpdate.Find(row.Entry, out _));
    }

    [Fact(DisplayName = "X-28: found too when the archive held the whole app folder, one level up (X-08)")]
    public async Task Undo_finds_a_backup_one_level_up()
    {
        string exe = rig.Dir.Write("apps/Tool/bin/Tool.exe", "old");
        File.SetLastWriteTimeUtc(exe, OldDate);
        AppList list = List();
        AppRow row = Row(list);
        row.Entry.Exe = exe;
        Updater u = await UpdateAsync(list, row, ("Tool-2/bin/Tool.exe", "new"), ("Tool-2/readme.txt", "r"));
        Assert.Equal("new", File.ReadAllText(exe));
        rig.Prompts.Choices.Enqueue(1);
        Assert.True(u.Undo(row));
        Assert.Equal("old", File.ReadAllText(exe));
        Assert.False(File.Exists(At("readme.txt")));
    }

    [Fact(DisplayName = "X-28: undoing a mod's update puts installedTag back")]
    public async Task Undo_restores_the_installed_tag()
    {
        Old("Tool.exe");
        AppList list = List("\"installedTag\": \"v1\", ");
        AppRow row = Row(list);
        Updater u = await UpdateAsync(list, row, ("Tool.exe", "new"));
        Assert.Equal("v2", list.Find("Tool")!.InstalledTag);
        rig.Prompts.Choices.Enqueue(0);
        Assert.True(u.Undo(row));
        AppEntry saved = AppList.Load(list.FilePath, NullLog.Instance).Find("Tool")!;
        Assert.Equal("v1", saved.InstalledTag);
        Assert.Equal(Statuses.Skipped, Check(saved).Status);
    }

    [Fact(DisplayName = "X-34: the box after an update names a few files; the log has them all")]
    public async Task The_box_after_an_update_is_short()
    {
        Old("Tool.exe");
        for (int i = 0; i < 20; i++)
        {
            Old($"shaders/s{i:00}.shader/manifest.ini");
        }

        AppList list = List();
        zipBytes = MakeZip([("Tool.exe", "new"), .. Enumerable.Range(0, 20).Select(i => ($"shaders/s{i:00}.shader", "new"))]);
        string logAtQuestion = "";
        rig.Prompts.OnConfirm = () => logAtQuestion = rig.Log.AllText;
        await new Updater(rig.Ctx, list).InvokeMethodAsync(Row(list), "zip", yes: true);
        string box = Assert.Single(rig.Prompts.Asked);
        Assert.Equal(5, box.Split("manifest.ini").Length - 1);
        Assert.Contains("...and 15 more, listed in the log after this", box, StringComparison.Ordinal);
        Assert.Contains("20 files and folders were in the way of the new release. They were kept with .old added to their names: s00.shader.old, s01.shader.old, s02.shader.old and 17 more.", logAtQuestion, StringComparison.Ordinal);
        Assert.DoesNotContain("manifest.ini", logAtQuestion, StringComparison.Ordinal);
        Assert.Equal(20, rig.Log.AllText.Split("manifest.ini").Length - 1);
    }

    [Fact(DisplayName = "X-34: No to Windows' own question about a program is \"Cancelled\", not an error")]
    public async Task Answering_no_to_Windows_is_not_an_error()
    {
        Old("Tool.exe");
        AppList list = List();
        AppRow row = Row(list);
        rig.Shell.StartFails = new Win32Exception(1223, "The operation was canceled by the user.");
        RowActions.Launch(row, rig.Shell, rig.Log);
        Assert.EndsWith("  Cancelled.", rig.Log.AllText.TrimEnd(), StringComparison.Ordinal);
        Assert.Equal(UpdateResult.NotDone, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "inapp", yes: true));

        rig.Shell.StartFails = new Win32Exception(2, "The system cannot find the file specified.");
        Assert.Throws<Win32Exception>(() => RowActions.Launch(row, rig.Shell, rig.Log));
    }
}
