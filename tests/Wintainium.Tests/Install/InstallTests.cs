using System.IO.Compression;
using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>Unpacking, zip updates with backups, mods, the EmuDeck bridge and the update methods.</summary>
public sealed class InstallTests : IDisposable
{
    private const string ZipUrl = "https://dl.example/rel/Mod-v1.3.zip";
    private readonly InstallRig rig;
    private byte[] zipBytes = [];

    public InstallTests()
    {
        rig = new InstallRig(new FakeHttp().On(ZipUrl, _ => new HttpResponseMessage(System.Net.HttpStatusCode.OK) { Content = new ByteArrayContent(zipBytes) }));
    }

    public void Dispose() => rig.Dispose();

    private static byte[] MakeZip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                ZipArchiveEntry e = zip.CreateEntry(name);
                if (!name.EndsWith('/'))
                {
                    using Stream s = e.Open();
                    s.Write(Encoding.UTF8.GetBytes(text));
                }
            }
        }

        return ms.ToArray();
    }

    private string ZipFileOf(params (string Name, string Text)[] entries)
    {
        string f = rig.Dir.File("dl/" + Guid.NewGuid().ToString("N") + ".zip");
        Directory.CreateDirectory(Path.GetDirectoryName(f)!);
        File.WriteAllBytes(f, MakeZip(entries));
        return f;
    }

    private static AppEntry Entry(string json) => new(JsonNode.Parse(json)!.AsObject());

    private static string Esc(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);

    [Fact(DisplayName = "unzip flattens the single top folder")]
    public async Task Unzip_flattens_single_top_folder()
    {
        string dest = rig.Dir.File("apps/Tool");
        await Archives.ExpandToFolderAsync(ZipFileOf(("Tool-1.2/Tool.exe", "x"), ("Tool-1.2/data/a.txt", "a")), dest, rig.Ctx);
        Assert.True(File.Exists(Path.Combine(dest, "Tool.exe")));
        Assert.True(File.Exists(Path.Combine(dest, "data", "a.txt")));
    }

    [Theory(DisplayName = "X-01: archive entries that would land outside the folder are refused")]
    [InlineData("../evil.txt")]
    [InlineData("a/../../evil.txt")]
    public async Task Zip_slip_refused(string entry)
    {
        string dest = rig.Dir.File("apps/Tool");
        await Assert.ThrowsAsync<UnsafeArchiveException>(() => Archives.ExpandToFolderAsync(ZipFileOf(("ok.txt", "x"), (entry, "evil")), dest, rig.Ctx));
        Assert.False(File.Exists(rig.Dir.File("apps/evil.txt")));
        Assert.False(File.Exists(rig.Dir.File("evil.txt")));
        Assert.Empty(Directory.GetDirectories(rig.Ctx.TempDir));
    }

    [Fact(DisplayName = "X-02: unpacked programs and scripts keep the download mark")]
    public async Task Unpacked_programs_keep_the_mark()
    {
        string zip = ZipFileOf(("Tool.exe", "x"), ("run.bat", "x"), ("readme.txt", "x"));
        rig.Mark.Mark(zip, ZipUrl);
        string dest = rig.Dir.File("apps/Tool");
        await Archives.ExpandToFolderAsync(zip, dest, rig.Ctx);
        Assert.Contains("HostUrl=" + ZipUrl, rig.Mark.Read(Path.Combine(dest, "Tool.exe")), StringComparison.Ordinal);
        Assert.NotNull(rig.Mark.Read(Path.Combine(dest, "run.bat")));
        Assert.Null(rig.Mark.Read(Path.Combine(dest, "readme.txt")));
    }

    [Fact(DisplayName = "X-08: a program kept in a subfolder of the archive updates the right folder")]
    public async Task Exe_in_subfolder_updates_the_right_folder()
    {
        string root = rig.Dir.File("apps/Emu");
        string exe = rig.Dir.Write("apps/Emu/bin/emu.exe", "old");
        AppEntry app = Entry($$"""{ "name": "Emu", "exe": "{{Esc(exe)}}" }""");
        rig.Prompts.Confirms.Enqueue(true);
        Assert.Equal(UpdateResult.Done, await ZipInstaller.InstallAsync(app, ZipFileOf(("Emu-2.0/bin/emu.exe", "new"), ("Emu-2.0/readme.txt", "r")), rig.Ctx));
        Assert.Equal("new", File.ReadAllText(exe));
        Assert.True(File.Exists(Path.Combine(root, "readme.txt")));
        Assert.False(Directory.Exists(Path.Combine(root, "bin", "bin")));

        // the folder that was written (Emu, not Emu\bin) is the one backed up
        string backup = Assert.Single(Directory.GetDirectories(rig.Dir.File("apps"), "Emu.backup-*"));
        Assert.Equal("old", File.ReadAllText(Path.Combine(backup, "bin", "emu.exe")));
        Assert.Empty(Directory.GetDirectories(root, "bin.backup-*"));
        Assert.Contains("the backup is of " + root, rig.Log.AllText, StringComparison.Ordinal);
    }

    [WindowsFact]
    public async Task A_backup_that_fails_installs_nothing()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "old");
        string locked = rig.Dir.Write("apps/Tool/in-use.dat", "x");
        rig.Prompts.Confirms.Enqueue(true);
        using (new FileStream(locked, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            Assert.Equal(UpdateResult.NotDone, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), ZipFileOf(("Tool.exe", "new")), rig.Ctx));
        }

        Assert.Equal("old", File.ReadAllText(exe));
        Assert.Empty(Directory.GetDirectories(rig.Dir.File("apps"), "Tool.backup-*"));
        Assert.Contains("Could not back up", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public void Backups_sort_by_time_then_counter()
    {
        string dir = rig.Dir.File("apps/Tool");
        Directory.CreateDirectory(dir);
        foreach (string s in new[] { "20261127-1430-9", "20261127-1430-10", "20261127-1430" })
        {
            Directory.CreateDirectory(dir + ".backup-" + s);
        }

        IReadOnlyList<string> removed = ZipInstaller.PruneBackups(dir, 2, new MemoryLog());
        Assert.Equal([dir + ".backup-20261127-1430"], removed);
        Assert.True(Directory.Exists(dir + ".backup-20261127-1430-10"));
    }

    [Fact]
    public async Task Cancelling_stops_the_running_program()
    {
        string file = OperatingSystem.IsWindows() ? Path.Combine(Environment.SystemDirectory, "ping.exe") : "/bin/sleep";
        string[] args = OperatingSystem.IsWindows() ? ["-n", "60", "127.0.0.1"] : ["60"];
        int pid = 0;
        var runner = new ProcessRunner { Started = id => pid = id };
        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => runner.RunAsync(file, args, () => { }, TimeSpan.FromMilliseconds(100), cts.Token));
        Assert.NotEqual(0, pid);

        // already gone when RunAsync comes back, so the files it had open can be deleted
        bool gone;
        try
        {
            using var p = System.Diagnostics.Process.GetProcessById(pid);
            gone = p.HasExited;
        }
        catch (ArgumentException)
        {
            gone = true;
        }

        Assert.True(gone, "the program was still running after cancel");
    }

    [Fact]
    public void Cannot_unpack_other_types_or_7z_without_EmuDeck()
    {
        Assert.True(Archives.CanUnpack("a.ZIP", rig.Ctx.SevenZip));
        Assert.False(Archives.CanUnpack("a.7z", rig.Ctx.SevenZip));
        Assert.False(Archives.CanUnpack("a.exe", rig.Ctx.SevenZip));
        rig.Dir.Write("AppData/EmuDeck/backend/wintools/7z.exe", "x");
        Assert.True(Archives.CanUnpack("a.7z", rig.Ctx.SevenZip));
    }

    [Fact]
    public async Task Seven_zip_is_used_when_EmuDeck_has_it()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/wintools/7z.exe", "x");
        rig.Runner = new FakeRunner((_, args) =>
        {
            string outDir = args.Single(a => a.StartsWith("-o", StringComparison.Ordinal))[2..];
            File.WriteAllText(Path.Combine(outDir, "Tool.exe"), "from 7z");
            return new ProcessOutcome(0, "");
        });
        string dest = rig.Dir.File("apps/Tool");
        await Archives.ExpandToFolderAsync(ZipFileOf(("Tool.exe", "zip")), dest, rig.Rebuild());
        Assert.Equal("from 7z", File.ReadAllText(Path.Combine(dest, "Tool.exe")));
        Assert.Equal(rig.Ctx.SevenZip, rig.Runner.Runs.Single().File);
        Assert.Equal(["x", "-aoa", "-snl-", "--"], rig.Runner.Runs.Single().Args.Where(a => !a.StartsWith("-o", StringComparison.Ordinal) && !a.EndsWith(".zip", StringComparison.Ordinal)));
    }

    [Fact]
    public async Task An_installed_7_Zip_unpacks_7z_files_but_no_zips()
    {
        string own = rig.Dir.Write("PF/7-Zip/7z.exe", "x");
        rig.Runner = new FakeRunner((_, args) =>
        {
            File.WriteAllText(Path.Combine(args.Single(a => a.StartsWith("-o", StringComparison.Ordinal))[2..], "Tool.exe"), "from 7z");
            return new ProcessOutcome(0, "");
        });
        InstallContext basis = rig.Rebuild();
        var ctx = new InstallContext
        {
            Http = basis.Http, Log = basis.Log, Prompts = basis.Prompts, Shell = basis.Shell, Mark = basis.Mark, Processes = basis.Processes,
            DownloadDir = basis.DownloadDir, TempDir = basis.TempDir, EmuDeckData = basis.EmuDeckData, InstalledSevenZip = () => own,
        };
        Assert.True(Archives.CanUnpack("a.7z", ctx.SevenZip));
        await Archives.ExpandToFolderAsync(rig.Dir.Write("dl/Tool.7z", "x"), rig.Dir.File("apps/A"), ctx);
        Assert.Equal(own, rig.Runner.Runs.Single().File);
        await Archives.ExpandToFolderAsync(ZipFileOf(("Tool.exe", "zip")), rig.Dir.File("apps/B"), ctx);
        Assert.Equal("zip", File.ReadAllText(rig.Dir.File("apps/B/Tool.exe")));
        Assert.Single(rig.Runner.Runs);

        string emuDeck = rig.Dir.Write("AppData/EmuDeck/backend/wintools/7z.exe", "x");
        Assert.Equal(emuDeck, ctx.SevenZip); // EmuDeck's still comes first
    }

    [Fact]
    public void Seven_zip_is_only_taken_from_where_its_installer_puts_it()
    {
        string other = Path.GetDirectoryName(rig.Dir.Write("Other/7z.exe", "x"))!;
        InstalledProgram app = new("k", "7-Zip 26.06 (x64)", "", other, "") { IsApp = true, ForWholePc = true };
        string? Find(params InstalledProgram[] entries)
        {
            rig.Installed.Entries.Clear();
            rig.Installed.Entries.AddRange(entries);
            return SevenZipFinder.Find(rig.Dir.File("PF"), rig.Installed);
        }

        Assert.Null(SevenZipFinder.Find("", null));
        Assert.Null(Find());
        Assert.Null(Find(app with { ForWholePc = false })); // any program can write that
        Assert.Null(Find(app with { IsApp = false }));
        Assert.Null(Find(app with { Name = "7-Zipper" }));
        Assert.Null(Find(app with { Folder = "Other" }));
        Assert.Null(Find(app with { Folder = rig.Dir.File("Gone") }));
        Assert.Equal(Path.Combine(other, "7z.exe"), Find(app));
        string usual = rig.Dir.Write("PF/7-Zip/7z.exe", "x");
        Assert.Equal(usual, Find(app));
    }

    [Fact]
    public async Task Other_file_types_are_saved_and_shown()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "x");
        string file = rig.Dir.Write("dl/Tool.msi", "x");
        Assert.Equal(UpdateResult.NotDone, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), file, rig.Ctx));
        Assert.Contains("I cannot unpack this file type here", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal([file], rig.Shell.Shown);
    }

    [Fact]
    public async Task Zip_update_refused_while_the_program_runs()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "x");
        rig.Shell.Running.Add("Tool");
        Assert.Equal(UpdateResult.Running, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), ZipFileOf(("Tool.exe", "n")), rig.Ctx));
        Assert.Contains("Tool is running. Close it and try again.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("x", File.ReadAllText(exe));
    }

    [Fact]
    public async Task Zip_update_cancelled_changes_nothing()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "x");
        rig.Prompts.Confirms.Enqueue(false);
        Assert.Equal(UpdateResult.NotDone, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), ZipFileOf(("Tool.exe", "n")), rig.Ctx));
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("x", File.ReadAllText(exe));
        Assert.Single(Directory.GetDirectories(rig.Dir.File("apps")));
    }

    [Fact]
    public async Task Zip_update_backs_up_says_how_to_roll_back_and_shows_the_hint()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "old");
        rig.Prompts.Confirms.Enqueue(true);
        Assert.Equal(UpdateResult.Done, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}", "hint": "Run it once." }"""), ZipFileOf(("Tool.exe", "new")), rig.Ctx));
        string backup = rig.Dir.File("apps/Tool") + ".backup-20261127-1430";
        Assert.Equal("old", File.ReadAllText(Path.Combine(backup, "Tool.exe")));
        Assert.Equal("new", File.ReadAllText(exe));
        Assert.Contains($"                 to {backup}", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("right-click the app and choose Undo last update.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("  Then: Run it once.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-12: old backups are pruned, the newest kept")]
    public void Old_backups_pruned()
    {
        string dir = rig.Dir.File("apps/Tool");
        Directory.CreateDirectory(dir);
        foreach (string s in new[] { "20260101-0900", "20260301-0900", "20261127-1430", "20261127-1430-2" })
        {
            Directory.CreateDirectory(dir + ".backup-" + s);
        }

        Directory.CreateDirectory(dir + ".backup-mine");
        Directory.CreateDirectory(rig.Dir.File("apps/Tool2.backup-20200101-0000"));
        var log = new MemoryLog();
        IReadOnlyList<string> removed = ZipInstaller.PruneBackups(dir, 2, log);
        Assert.Equal([dir + ".backup-20260301-0900", dir + ".backup-20260101-0900"], removed);
        Assert.True(Directory.Exists(dir + ".backup-20261127-1430-2"));
        Assert.True(Directory.Exists(dir + ".backup-20261127-1430"));
        Assert.True(Directory.Exists(dir + ".backup-mine"));
        Assert.True(Directory.Exists(rig.Dir.File("apps/Tool2.backup-20200101-0000")));
    }

    [Fact(DisplayName = "X-12: files the new release doesn't have are kept and reported, and the folder can be opened")]
    public async Task Leftover_files_are_kept_and_reported()
    {
        string root = rig.Dir.File("apps/Tool");
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "old");
        rig.Dir.Write("apps/Tool/old-plugin.dll", "p");
        rig.Dir.Write("apps/Tool/saves/slot1.sav", "s");
        rig.Prompts.Confirms.Enqueue(true); // Continue?
        rig.Prompts.Confirms.Enqueue(true); // Open the folder now?
        Assert.Equal(UpdateResult.Done, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), ZipFileOf(("Tool.exe", "new"), ("readme.txt", "r")), rig.Ctx));
        Assert.Equal("new", File.ReadAllText(exe));
        Assert.True(File.Exists(Path.Combine(root, "old-plugin.dll")));
        Assert.True(File.Exists(Path.Combine(root, "saves", "slot1.sav")));
        string notice = rig.Prompts.Asked[^1];
        Assert.Contains("2 file(s) in " + root, notice, StringComparison.Ordinal);
        Assert.Contains("Nothing was deleted", notice, StringComparison.Ordinal);
        Assert.Contains("  old-plugin.dll", notice, StringComparison.Ordinal);
        Assert.Contains("  " + Path.Combine("saves", "slot1.sav"), notice, StringComparison.Ordinal);
        Assert.DoesNotContain("readme.txt", notice, StringComparison.Ordinal);
        Assert.Equal([root], rig.Shell.Shown);
    }

    [Fact]
    public async Task No_leftover_notice_when_every_file_was_replaced_or_on_a_first_install()
    {
        string exe = rig.Dir.Write("apps/Tool/Tool.exe", "old");
        rig.Prompts.Confirms.Enqueue(true);
        Assert.Equal(UpdateResult.Done, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }"""), ZipFileOf(("Tool.exe", "new")), rig.Ctx));
        Assert.Single(rig.Prompts.Asked);

        string fresh = rig.Dir.File("apps/New/New.exe");
        rig.Prompts.Confirms.Enqueue(true);
        Assert.Equal(UpdateResult.Done, await ZipInstaller.InstallAsync(Entry($$"""{ "name": "New", "exe": "{{Esc(fresh)}}" }"""), ZipFileOf(("New.exe", "n")), rig.Ctx));
        Assert.Equal(2, rig.Prompts.Asked.Count);
        Assert.Empty(rig.Shell.Shown);
    }

    [Fact]
    public void Long_leftover_lists_are_cut_short()
    {
        string dir = rig.Dir.File("apps/Many");
        for (int i = 0; i < 20; i++)
        {
            rig.Dir.Write($"apps/Many/f{i:00}.dat", "x");
        }

        IReadOnlyList<string> left = ZipInstaller.Leftovers(dir, [Path.Combine(dir, "f00.dat")]);
        Assert.Equal(19, left.Count);
        Assert.Equal("f01.dat", left[0]);
        Assert.Equal(15, ZipInstaller.LeftoversListed);
    }

    [Fact]
    public void Backup_name_counts_up_within_the_same_minute()
    {
        string dir = rig.Dir.File("apps/Tool");
        Directory.CreateDirectory(dir + ".backup-20261127-1430");
        Assert.Equal(dir + ".backup-20261127-1430-2", ZipInstaller.BackupName(dir, rig.Now));
    }

    [Fact(DisplayName = "mod: Get-AppFolder returns installDir")]
    public void App_folder_is_installDir()
    {
        Assert.Equal("/mods/M", ZipInstaller.AppFolder(Entry("""{ "exe": "/mods/M/patches/p.ips", "installDir": "/mods/M" }""")));
        Assert.Equal(Path.GetDirectoryName("/apps/T/t.exe"), ZipInstaller.AppFolder(Entry("""{ "exe": "/apps/T/t.exe" }""")));
    }

    private (AppList List, AppRow Row, string ModDir) Mod(string installedTag = "v1.2")
    {
        string mod = rig.Dir.File("mods/Mod");
        string ips = rig.Dir.Write("mods/Mod/patches/p.ips", "v1.2");
        string listPath = rig.Dir.Write("wintainium-apps.json", $$"""
            [ { "name": "Mod", "exe": "{{Esc(ips)}}", "installDir": "{{Esc(mod)}}", "source": "github", "repo": "o/mod",
                "asset": "Mod-v[^-]*\\.zip$", "update": ["zip", "page"], "installedTag": "{{installedTag}}" } ]
            """);
        AppList list = AppList.Load(listPath, NullLog.Instance);
        AppEntry entry = list.Find("Mod")!;
        var row = new AppRow
        {
            Entry = entry, Status = Statuses.Update, Installed = installedTag, Latest = "v1.3 (cached)", LatestTag = "v1.3", Released = "",
            Methods = entry.Update, Page = "https://gh/mod", Exe = ips, Assets = [new ReleaseAsset("Mod-v1.3.zip", ZipUrl)],
        };
        zipBytes = MakeZip(("Mod/patches/p.ips", "v1.3"), ("Mod/readme.txt", "r"));
        return (list, row, mod);
    }

    [Fact(DisplayName = "mod update: new files in place, nothing in patches\\, backed up first, installedTag saved")]
    public async Task Mod_update()
    {
        (AppList list, AppRow row, string mod) = Mod();
        rig.Prompts.Confirms.Enqueue(true);
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "zip", yes: false);
        Assert.Equal("v1.3", File.ReadAllText(Path.Combine(mod, "patches", "p.ips")));
        Assert.True(File.Exists(Path.Combine(mod, "readme.txt")));
        Assert.False(Directory.Exists(Path.Combine(mod, "patches", "patches")));
        Assert.Equal("v1.2", File.ReadAllText(Path.Combine(mod + ".backup-20261127-1430", "patches", "p.ips")));
        Assert.Contains("\"installedTag\": \"v1.3\"", File.ReadAllText(list.FilePath), StringComparison.Ordinal);
    }

    [Fact(DisplayName = "mod update cancelled: tag unchanged")]
    public async Task Mod_update_cancelled()
    {
        (AppList list, AppRow row, _) = Mod();
        rig.Prompts.Confirms.Enqueue(false);
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "zip", yes: false);
        Assert.Contains("\"installedTag\": \"v1.2\"", File.ReadAllText(list.FilePath), StringComparison.Ordinal);
    }

    [Fact]
    public void EmuDeck_function_names_are_checked()
    {
        Assert.True(EmuDeckBridge.IsInstallFunction("PCSX2QT_install"));
        Assert.True(EmuDeckBridge.IsInstallFunction("ppsspp_install"));
        Assert.False(EmuDeckBridge.IsInstallFunction("PCSX2QT_install; Remove-Item C:\\"));
        Assert.False(EmuDeckBridge.IsInstallFunction("pcsx2qt_uninstall2"));
        Assert.False(EmuDeckBridge.IsInstallFunction(""));
    }

    private AppEntry EmuApp(string fn) =>
        Entry($$"""{ "name": "Emu", "exe": "{{Esc(rig.Dir.File("apps/Emu/emu.exe"))}}", "emudeckFn": "{{fn}}", "update": ["emudeck"] }""");

    [Fact]
    public async Task EmuDeck_without_its_backend_opens_EmuDeck_with_instructions()
    {
        await EmuDeckBridge.InstallAsync(EmuApp("emu_install"), rig.Ctx, yes: false);
        Assert.Contains("EmuDeck manages: Emu", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("EmuDeck not found at", rig.Log.AllText, StringComparison.Ordinal);
        rig.Dir.Write("EmuDeck/EmuDeck.exe", "x");
        await EmuDeckBridge.InstallAsync(EmuApp(""), rig.Ctx, yes: false);
        Assert.Equal([rig.Ctx.EmuDeckExe], rig.Shell.Started);
        Assert.Empty(rig.Runner.Runs);
    }

    [Fact(DisplayName = "X-06: a bad emudeckFn is never run")]
    public async Task Bad_EmuDeck_function_not_run()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        await EmuDeckBridge.InstallAsync(EmuApp("x; calc"), rig.Ctx, yes: true);
        Assert.Empty(rig.Runner.Runs);
        Assert.Contains("isn't an EmuDeck install function", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmuDeck_install_runs_its_function_and_reports_the_new_exe()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        string exe = rig.Dir.Write("apps/Emu/emu.exe", "old");
        File.SetLastWriteTime(exe, new DateTime(2026, 1, 1));
        rig.Runner = new FakeRunner((_, _) =>
        {
            File.WriteAllText(exe, "new");
            File.SetLastWriteTime(exe, new DateTime(2026, 11, 27, 14, 0, 0));
            return new ProcessOutcome(0, "");
        });
        rig.Prompts.Confirms.Enqueue(true);
        await EmuDeckBridge.InstallAsync(EmuApp("emu_install"), rig.Rebuild(), yes: false);
        (string file, IReadOnlyList<string> args) = rig.Runner.Runs.Single();
        Assert.EndsWith("powershell.exe", file, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith("; & emu_install", args[^1], StringComparison.Ordinal);
        Assert.Contains("emu.exe is now dated 2026-11-27", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("MB in EmuDeck's temp folder", rig.Log.LastProgress, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmuDeck_errors_and_an_unchanged_exe_are_reported()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        rig.Dir.Write("apps/Emu/emu.exe", "old");
        rig.Runner = new FakeRunner((_, _) => new ProcessOutcome(1, "download failed\nmore"));
        await EmuDeckBridge.InstallAsync(EmuApp("emu_install"), rig.Rebuild(), yes: true);
        Assert.Contains("  EmuDeck reported: download failed", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("the exe did not change", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue?", rig.Prompts.Asked);
    }

    [Fact]
    public async Task EmuDeck_refused_while_the_emulator_runs()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        rig.Shell.Running.Add("emu");
        await EmuDeckBridge.InstallAsync(EmuApp("emu_install"), rig.Ctx, yes: true);
        Assert.Empty(rig.Runner.Runs);
        Assert.Contains("Emu is running", rig.Log.AllText, StringComparison.Ordinal);
    }

    private static AppRow PlainRow(AppEntry e, string status = Statuses.Update, string page = "https://gh/x") => new()
    {
        Entry = e, Status = status, Installed = "1", Latest = "2", LatestTag = "2", Released = "", Methods = e.Update, Page = page, Exe = e.ExpandedExe,
    };

    [Fact]
    public async Task Inapp_starts_the_program_or_its_launcher_and_shows_the_hint()
    {
        string exe = rig.Dir.Write("apps/A/a.exe", "x");
        string launcher = rig.Dir.Write("apps/A/launch.bat", "x");
        var u = new Updater(rig.Ctx, null);
        await u.InvokeMethodAsync(PlainRow(Entry($$"""{ "name": "A", "exe": "{{Esc(exe)}}", "hint": "Help > Check for updates" }""")), "inapp", false);
        await u.InvokeMethodAsync(PlainRow(Entry($$"""{ "name": "A", "exe": "{{Esc(exe)}}", "launch": "{{Esc(launcher)}}" }""")), "inapp", false);
        await u.InvokeMethodAsync(PlainRow(Entry("""{ "name": "A", "exe": "/nope/a.exe" }""")), "inapp", false);
        Assert.Equal([exe, launcher], rig.Shell.Started);
        Assert.Contains("  Then: Help > Check for updates", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("  Not found: /nope/a.exe", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Installer_download_and_page_methods()
    {
        zipBytes = [1, 2, 3];
        AppEntry e = Entry("""{ "name": "A", "exe": "/x/a.exe" }""");
        AppRow row = PlainRow(e) is var r ? new AppRow
        {
            Entry = e, Status = r.Status, Installed = r.Installed, Latest = r.Latest, LatestTag = r.LatestTag, Released = r.Released,
            Methods = r.Methods, Page = r.Page, Exe = r.Exe, Assets = [new ReleaseAsset("Mod-v1.3.zip", ZipUrl)],
        } : throw new InvalidOperationException();
        var u = new Updater(rig.Ctx, null);
        await u.InvokeMethodAsync(row, "installer", false);
        string file = Path.Combine(rig.Ctx.DownloadDir, "Mod-v1.3.zip");
        Assert.Equal([file], rig.Shell.Setups);
        Assert.Empty(rig.Prompts.Asked); // X-58
        await u.InvokeMethodAsync(row, "download", false);
        Assert.Equal([file], rig.Shell.Shown);
        await u.InvokeMethodAsync(row, "page", false);
        await u.InvokeMethodAsync(PlainRow(e, page: ""), "page", false);
        Assert.Equal(["https://gh/x"], rig.Shell.Opened);
        Assert.Contains("No release page is set for this app", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_app_asks_which_method_when_there_are_several()
    {
        AppEntry e = Entry("""{ "name": "A", "exe": "/x/a.exe", "update": ["inapp", "page"] }""");
        var u = new Updater(rig.Ctx, null);
        rig.Prompts.Choices.Enqueue(1);
        await u.UpdateAppAsync(PlainRow(e));
        Assert.Equal(["https://gh/x"], rig.Shell.Opened);
        Assert.Contains("How do you want to update A?: in-app | release page", rig.Prompts.Asked);
        Assert.Equal(0, rig.Prompts.EnterPicks[0]); // the first method starts selected
        rig.Prompts.Choices.Enqueue(null);
        await u.UpdateAppAsync(PlainRow(e));
        Assert.Single(rig.Shell.Opened);
    }

    [Fact]
    public async Task Update_all_shows_one_tick_list_and_runs_the_ticked_apps()
    {
        var u = new Updater(rig.Ctx, null);
        await u.UpdateAllAsync([PlainRow(Entry("""{ "name": "A" }"""), Statuses.UpToDate), PlainRow(Entry("""{ "name": "S" }"""), Statuses.Skipped), PlainRow(Entry("""{ "name": "P" }"""), Statuses.Paused)]);
        Assert.Contains("Nothing to update.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(rig.Prompts.Asked);

        AppRow[] rows =
        [
            PlainRow(Entry("""{ "name": "A" }"""), page: "https://gh/a"),
            PlainRow(Entry("""{ "name": "B" }"""), Statuses.UpToDate),
            PlainRow(Entry("""{ "name": "C" }"""), page: "https://gh/c"),
            PlainRow(Entry("""{ "name": "D" }"""), page: "https://gh/d"),
        ];
        rig.Prompts.Ticks.Enqueue([0, 2]);
        await u.UpdateAllAsync(rows);
        Assert.Equal(["Which apps do you want to update?: A  (1 to 2, release page) | C  (1 to 2, release page) | D  (1 to 2, release page)"], rig.Prompts.Asked);
        Assert.Equal(["https://gh/a", "https://gh/d"], rig.Shell.Opened);
        Assert.Contains("Finished: A, D", rig.Log.AllText, StringComparison.Ordinal);

        rig.Prompts.Ticks.Enqueue(null);
        await u.UpdateAllAsync(rows);
        Assert.Equal(2, rig.Shell.Opened.Count);
    }

    /// <summary>An app with a zip update; all of them share one download.</summary>
    private AppRow ZipRow(string name, string update = "\"zip\", \"page\"")
    {
        string exe = rig.Dir.Write($"apps/{name}/{name}.exe", "old");
        AppEntry e = Entry($$"""{ "name": "{{name}}", "exe": "{{Esc(exe)}}", "update": [{{update}}] }""");
        return new AppRow
        {
            Entry = e, Status = Statuses.Update, Installed = "1", Latest = "2", LatestTag = "2", Released = "",
            Methods = e.Update, Page = "https://gh/x", Exe = exe, Assets = [new ReleaseAsset("Mod-v1.3.zip", ZipUrl)],
        };
    }

    private string[] Backups => Directory.GetDirectories(rig.Dir.File("apps"), "*.backup-*");

    [Fact]
    public async Task Update_button_runs_the_first_method_without_asking_and_backs_up()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Empty(rig.Prompts.Asked);
        Assert.Equal("new", File.ReadAllText(row.Exe));
        Assert.Equal("old", File.ReadAllText(Path.Combine(Assert.Single(Backups), "Tool.exe")));
    }

    [Fact]
    public async Task Update_button_opens_a_setup_at_once_and_still_asks_for_EmuDeck()
    {
        zipBytes = [1, 2, 3];
        await new Updater(rig.Ctx, null).UpdateNowAsync(ZipRow("Tool", "\"installer\""));
        Assert.Empty(rig.Prompts.Asked);
        Assert.Single(rig.Shell.Setups);

        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        await new Updater(rig.Ctx, null).UpdateNowAsync(PlainRow(EmuApp("emu_install")));
        Assert.Equal("Continue?", rig.Prompts.Asked[^1]);
        Assert.Empty(rig.Runner.Runs);
    }

    [Fact]
    public async Task Update_button_does_not_download_for_a_running_app()
    {
        AppRow row = ZipRow("Tool");
        rig.Shell.Running.Add("Tool");
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Empty(rig.Http.Requests);
        Assert.Contains("Tool is running. Close it and try again.", rig.Log.AllText, StringComparison.Ordinal);
    }

    /// <summary>Presses "Close it for me", then answers like the box: true once nothing is open.</summary>
    private static bool PressClose(CloseQuestion q)
    {
        q.AskToClose();
        return q.StillOpen().Count == 0;
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task An_open_app_is_closed_before_the_download_and_opened_again(bool button)
    {
        AppRow row = ZipRow("Tool", "\"zip\"");
        zipBytes = MakeZip(("Tool.exe", "new"));
        rig.Shell.Running.Add("Tool");
        rig.Prompts.Confirms.Enqueue(true);
        rig.Prompts.Close = q =>
        {
            Assert.Empty(rig.Http.Requests);
            return PressClose(q);
        };
        rig.Shell.OnStart = () => Assert.Equal("new", File.ReadAllText(row.Exe));
        var updater = new Updater(rig.Ctx, null);
        await (button ? updater.UpdateNowAsync(row) : updater.UpdateAppAsync(row));
        Assert.Equal("Close Tool to update it?", Assert.Single(rig.Prompts.ClosesAsked).Question);
        Assert.Equal("new", File.ReadAllText(row.Exe));
        Assert.Equal([row.Exe], rig.Shell.Started);
    }

    [Fact]
    public async Task An_app_that_stays_open_is_not_updated()
    {
        AppRow row = ZipRow("Tool");
        rig.Shell.Running.Add("Tool");
        rig.Shell.StaysOpen.Add("Tool");
        rig.Prompts.Close = PressClose;
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal(["Tool"], rig.Shell.AskedToClose);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Shell.Started);
        Assert.Equal("old", File.ReadAllText(row.Exe));
    }

    [Fact]
    public async Task A_closed_app_opens_again_when_its_update_fails()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = [1, 2, 3];
        rig.Shell.Running.Add("Tool");
        rig.Prompts.Close = PressClose;
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal("old", File.ReadAllText(row.Exe));
        Assert.Equal([row.Exe], rig.Shell.Started);
    }

    [Fact]
    public async Task An_administrator_app_is_closed_and_opened_by_the_person()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("Tool.exe", "new"));
        rig.Shell.Running.Add("Tool");
        rig.Shell.Administrator.Add("Tool");
        rig.Prompts.Close = q =>
        {
            q.AskToClose();
            Assert.Single(q.StillOpen());
            rig.Shell.Running.Clear(); // closed by hand
            return true;
        };
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        CloseText box = Assert.Single(rig.Prompts.ClosesAsked);
        Assert.Equal("Close Tool yourself to update it", box.Question);
        Assert.Equal("", box.MainButton);
        Assert.Empty(rig.Shell.AskedToClose);
        Assert.Equal("new", File.ReadAllText(row.Exe));
        Assert.Empty(rig.Shell.Started);
    }

    [Fact]
    public async Task Update_all_closes_the_open_apps_with_one_box()
    {
        AppRow stuck = ZipRow("Stuck"), open = ZipRow("Open"), good = ZipRow("Good");
        rig.Shell.Running.UnionWith(["Stuck", "Open"]);
        rig.Shell.StaysOpen.Add("Stuck");
        rig.Prompts.Close = q =>
        {
            bool closed = PressClose(q);
            Assert.Equal("Stuck is still open", q.Waiting(q.StillOpen()).Question);
            Assert.Equal("Skip it", q.Waiting(q.StillOpen()).StopButton);
            return closed;
        };
        zipBytes = MakeZip(("new.dll", "new"));
        rig.Prompts.Ticks.Enqueue([0, 1, 2]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([stuck, open, good]);
        CloseText box = Assert.Single(rig.Prompts.ClosesAsked);
        Assert.Equal("Close 2 open apps to update them?", box.Question);
        Assert.Equal(["Stuck", "Open"], box.Apps);
        Assert.Equal([open.Exe], rig.Shell.Started);
        Assert.Equal(
            ["Finished: Open, Good", "Skipped because they are running (close them, then update again): Stuck"],
            rig.Log.Lines.TakeLast(2).Select(l => l.Text));
    }

    [Fact]
    public async Task An_app_skipped_in_Update_all_stays_out_when_it_closes_before_its_turn()
    {
        AppRow first = ZipRow("First"), skipped = ZipRow("Skipped");
        rig.Shell.Running.Add("Skipped");
        zipBytes = MakeZip(("new.dll", "new"));
        rig.Progress.OnSeen = _ => rig.Shell.Running.Clear(); // closed while the first app updates
        rig.Prompts.Ticks.Enqueue([0, 1]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([first, skipped]);
        Assert.Empty(rig.Shell.Running);
        Assert.False(File.Exists(rig.Dir.File("apps/Skipped/new.dll")));
        Assert.Empty(rig.Shell.Started);
        Assert.Equal(
            ["Finished: First", "Skipped because they are running (close them, then update again): Skipped"],
            rig.Log.Lines.TakeLast(2).Select(l => l.Text));
    }

    [Fact]
    public async Task Wintainium_and_apps_EmuDeck_updates_itself_are_not_offered_to_close()
    {
        AppRow own = PlainRow(Entry($$"""{ "name": "Own", "exe": "C:/W/Wintainium.exe", "repo": "{{AppInfo.Repo}}", "update": ["zip"] }"""));
        AppRow emu = PlainRow(EmuApp("emu_install"));
        rig.Shell.Running.UnionWith(["Wintainium", "emu"]);
        rig.Prompts.Close = PressClose;
        await new Updater(rig.Ctx, null).UpdateNowAsync(own);
        await new Updater(rig.Ctx, null).UpdateNowAsync(emu);
        Assert.Empty(rig.Prompts.ClosesAsked);
        Assert.Empty(rig.Shell.AskedToClose);
    }

    [Fact]
    public async Task Choosing_zip_from_the_menu_still_asks()
    {
        AppRow row = ZipRow("Tool", "\"zip\"");
        zipBytes = MakeZip(("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateAppAsync(row);
        Assert.Equal(["Continue?"], rig.Prompts.Asked);
        Assert.Equal("old", File.ReadAllText(row.Exe));
    }

    [Fact]
    public async Task Update_all_skips_running_apps_and_goes_on_after_a_failure()
    {
        AppRow running = ZipRow("Runs"), broken = ZipRow("Broken", "\"inapp\""), good = ZipRow("Good");
        File.Delete(broken.Exe);
        rig.Shell.Running.Add("Runs");
        zipBytes = MakeZip(("Good.exe", "new"));
        rig.Prompts.Ticks.Enqueue([0, 1, 2]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([running, broken, good]);
        Assert.Equal("old", File.ReadAllText(running.Exe));
        Assert.Equal("new", File.ReadAllText(good.Exe));
        Assert.Equal(
            ["Finished: Good", "Skipped because they are running (close them, then update again): Runs", "Not updated (see above): Broken"],
            rig.Log.Lines.TakeLast(3).Select(l => l.Text));
    }

    [Fact]
    public async Task Update_all_logs_leftover_files_without_asking()
    {
        AppRow row = ZipRow("Tool");
        rig.Dir.Write("apps/Tool/slot1.sav", "s");
        zipBytes = MakeZip(("Tool.exe", "new"));
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([row]);
        Assert.Single(rig.Prompts.Asked); // the tick list
        Assert.Contains($"  1 file(s) in {rig.Dir.File("apps/Tool")} are not in the new release. They were kept.\n    slot1.sav", rig.Log.AllText, StringComparison.Ordinal);
        Assert.True(File.Exists(rig.Dir.File("apps/Tool/slot1.sav")));

        // a single update still offers to open the folder
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Contains("Open the folder now?", rig.Prompts.Asked[^1], StringComparison.Ordinal);
    }

    /// <summary>Started while the zip unpacks (the third "working"), or while the backup is made.</summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task An_app_started_during_its_update_is_left_alone(bool duringBackup)
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("a.dll", "new"), ("Tool.exe", "new"));
        rig.Progress.OnSeen = what =>
        {
            if (!duringBackup && rig.Progress.Seen.Count(s => s == "working") == 3)
            {
                rig.Shell.Running.Add("Tool");
            }
            else if (duringBackup && what == "working, no cancel")
            {
                rig.Shell.StartsAfterChecks = 1; // the check before the backup still says no
            }
        };
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([row]);
        Assert.Equal("old", File.ReadAllText(row.Exe));
        Assert.False(File.Exists(rig.Dir.File("apps/Tool/a.dll")));
        Assert.Empty(Backups);
        Assert.Contains("Tool was started meanwhile. Nothing was changed.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Skipped because they are running (close them, then update again): Tool", rig.Log.AllText, StringComparison.Ordinal);
    }

    private static readonly DateTime OldDate = new(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc);

    /// <summary>The row as the next check shows it, for a release from November 2026.</summary>
    private static AppRow Recheck(AppRow row) => StatusEngine.BuildRow(
        row.Entry, new LookupResult { Release = new ReleaseInfo { Tag = "v2", Date = new DateTime(2026, 11, 1, 0, 0, 0, DateTimeKind.Utc) } }, new FileExeProbe().Probe(row.Exe), 0, goldSelf: false);

    /// <summary>Every file and folder below the app folder with its text, to compare before and after.</summary>
    private string[] Snapshot(string name = "Tool")
    {
        string dir = rig.Dir.File("apps/" + name);
        return [.. Directory.GetFileSystemEntries(dir, "*", SearchOption.AllDirectories).Order(StringComparer.Ordinal)
            .Select(p => Path.GetRelativePath(dir, p) + (File.Exists(p) ? "=" + File.ReadAllText(p) + "@" + File.GetLastWriteTimeUtc(p).Ticks : "/"))];
    }

    /// <summary>Makes the copy of <paramref name="next"/> fail once <paramref name="after"/> is in place: a folder appears there.</summary>
    private void FailAt(string after, string next, Action? also = null) => rig.Mark.OnMark = f =>
    {
        if (f.EndsWith(after, StringComparison.Ordinal) && f.StartsWith(rig.Dir.File("apps"), StringComparison.Ordinal))
        {
            File.Delete(rig.Dir.File(next));
            Directory.CreateDirectory(rig.Dir.File(next));
            also?.Invoke();
        }
    };

    [Fact(DisplayName = "X-33: a folder that became a file is kept as .old, and the update finishes")]
    public async Task A_folder_that_became_a_file_is_kept_and_the_update_finishes()
    {
        AppRow row = ZipRow("Tool");
        rig.Dir.Write("apps/Tool/shaders/agb001.shader/manifest.ini", "old");
        rig.Dir.Write("apps/Tool/shaders/agb001.shader/mine.fs", "my own");
        zipBytes = MakeZip(("shaders/agb001.shader", "new"), ("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal("new", File.ReadAllText(row.Exe));
        Assert.Equal("new", File.ReadAllText(rig.Dir.File("apps/Tool/shaders/agb001.shader")));
        Assert.Equal("my own", File.ReadAllText(rig.Dir.File("apps/Tool/shaders/agb001.shader.old/mine.fs")));
        Assert.Equal("old", File.ReadAllText(rig.Dir.File("apps/Tool/shaders/agb001.shader.old/manifest.ini")));
        Assert.True(File.Exists(Path.Combine(Assert.Single(Backups), "shaders", "agb001.shader", "mine.fs")));
        Assert.Contains("was a folder and is a file in the new release. The old one was kept as agb001.shader.old.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains(Path.Combine("shaders", "agb001.shader.old", "mine.fs"), rig.Prompts.Asked[^1], StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-33: a file that became a folder is kept as .old, and the update finishes")]
    public async Task A_file_that_became_a_folder_is_kept_and_the_update_finishes()
    {
        AppRow row = ZipRow("Tool");
        rig.Dir.Write("apps/Tool/data", "old");
        rig.Dir.Write("apps/Tool/data.old", "older");
        zipBytes = MakeZip(("data/a.txt", "new"), ("data.old-2", "in the release"), ("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal("new", File.ReadAllText(row.Exe));
        Assert.Equal("new", File.ReadAllText(rig.Dir.File("apps/Tool/data/a.txt")));
        Assert.Equal("older", File.ReadAllText(rig.Dir.File("apps/Tool/data.old")));
        Assert.Equal("in the release", File.ReadAllText(rig.Dir.File("apps/Tool/data.old-2")));
        Assert.Equal("old", File.ReadAllText(rig.Dir.File("apps/Tool/data.old-3")));
        Assert.Contains("was a file and is a folder in the new release", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_empty_folder_that_became_a_file_leaves_nothing_behind()
    {
        AppRow row = ZipRow("Tool");
        Directory.CreateDirectory(rig.Dir.File("apps/Tool/b.dll/sub"));
        zipBytes = MakeZip(("b.dll", "new"), ("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal("new", File.ReadAllText(rig.Dir.File("apps/Tool/b.dll")));
        Assert.Empty(Directory.GetDirectories(rig.Dir.File("apps/Tool")));
        Assert.DoesNotContain("kept as", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Theory(DisplayName = "X-33: a release that would push the app's own program aside is refused before anything changes")]
    [InlineData("bin")]
    [InlineData("bin/Tool.exe/readme.txt")]
    public async Task A_clash_with_the_program_itself_changes_nothing(string entry)
    {
        string exe = rig.Dir.Write("apps/Tool/bin/Tool.exe", "old");
        AppEntry app = Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}", "installDir": "{{Esc(rig.Dir.File("apps/Tool"))}}" }""");
        string[] before = Snapshot();
        Assert.Equal(UpdateResult.NotDone, await ZipInstaller.InstallAsync(app, ZipFileOf((entry, "new"), ("a.dll", "new")), rig.Ctx, yes: true));
        Assert.Equal(before, Snapshot());
        Assert.Empty(Backups);
        Assert.Contains("Nothing was changed. The download is saved at", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact(DisplayName = "X-33: a copy that fails part-way is taken back completely, and the app still shows UPDATE")]
    public async Task A_copy_that_fails_part_way_is_taken_back()
    {
        AppRow row = ZipRow("Tool");
        File.SetLastWriteTimeUtc(row.Exe, OldDate);
        File.SetLastWriteTimeUtc(rig.Dir.Write("apps/Tool/a.dll", "old"), OldDate);
        rig.Dir.Write("apps/Tool/shader/mine.fs", "my own");
        rig.Dir.Write("apps/Tool/save.dat", "s");
        zipBytes = MakeZip(("a.dll", "new"), ("docs/deep/n.dll", "new"), ("shader", "now a file"), ("Tool.exe", "new"), ("z.dll", "new"));
        string[] before = Snapshot();
        FailAt("n.dll", "apps/Tool/z.dll");
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([row]);
        Directory.Delete(rig.Dir.File("apps/Tool/z.dll")); // the test's own obstacle
        Assert.Equal(before, Snapshot());
        Assert.Equal("old", File.ReadAllText(Path.Combine(Assert.Single(Backups), "a.dll")));
        Assert.Contains($"The update stopped part-way. {rig.Dir.File("apps/Tool")} was put back as it was. The backup was kept too: {Backups[0]}", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not updated (see above): Tool", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("kept as", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(Statuses.Update, Recheck(row).Status);
    }

    [Fact(DisplayName = "X-33: when putting back fails too, the log names the files and the backup, and the app still shows UPDATE")]
    public async Task A_copy_that_cannot_be_taken_back_names_the_backup()
    {
        AppRow row = ZipRow("Tool");
        File.SetLastWriteTimeUtc(row.Exe, OldDate);
        rig.Dir.Write("apps/Tool/a.dll", "old");
        rig.Dir.Write("apps/Tool/b.dll", "old");
        zipBytes = MakeZip(("a.dll", "new"), ("b.dll", "new"), ("Tool.exe", "new"), ("z.dll", "new"));
        FailAt("b.dll", "apps/Tool/z.dll", () => File.Delete(Path.Combine(Backups[0], "a.dll")));
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([row]);
        Assert.Contains("The update stopped part-way, and 1 item(s) in", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("could not be put back:\n    a.dll\n", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains($"rename {Assert.Single(Backups)} back", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal("old", File.ReadAllText(rig.Dir.File("apps/Tool/b.dll"))); // the rest is still put back
        Assert.Equal("old", File.ReadAllText(row.Exe));
        Assert.Equal(Statuses.Update, Recheck(row).Status);
    }

    [Fact(DisplayName = "X-33: the app's own program is replaced last, so a stopped copy never says up to date")]
    public async Task The_program_is_replaced_last()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("Tool.exe", "new"), ("z/z.dll", "new"), ("a.dll", "new"));
        var order = new List<string>();
        rig.Mark.OnMark = f =>
        {
            if (f.StartsWith(rig.Dir.File("apps"), StringComparison.Ordinal))
            {
                order.Add(Path.GetFileName(f));
            }
        };
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Equal(["a.dll", "z.dll", "Tool.exe"], order);
        Assert.Equal(["Tool.exe", "a.dll"], Directory.GetFiles(rig.Dir.File("apps/Tool")).Select(Path.GetFileName).Order(StringComparer.Ordinal));
    }

    [Fact]
    public async Task A_first_install_that_fails_part_way_removes_what_it_unpacked()
    {
        string exe = rig.Dir.File("apps/Tool/Tool.exe");
        AppEntry app = Entry($$"""{ "name": "Tool", "exe": "{{Esc(exe)}}" }""");
        string zip = ZipFileOf(("a.dll", "new"), ("Tool.exe", "new"), ("z.dll", "new"));
        rig.Mark.Mark(zip, ZipUrl);
        FailAt("a.dll", "apps/Tool/z.dll");
        Assert.Equal(UpdateResult.NotDone, await ZipInstaller.InstallAsync(app, zip, rig.Ctx, yes: true));
        Assert.Equal(["z.dll/"], Snapshot()); // the test's own obstacle
        Assert.Contains("The files it had unpacked were removed again.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [WindowsTheory(DisplayName = "X-33: a file in use stops the update, and everything is put back")]
    [InlineData("m.dll")]
    [InlineData("Tool.exe")]
    [InlineData("shader/open.fs")]
    public async Task A_file_in_use_stops_the_update_and_everything_is_put_back(string inUse)
    {
        AppRow row = ZipRow("Tool");
        File.SetLastWriteTimeUtc(row.Exe, OldDate);
        rig.Dir.Write("apps/Tool/a.dll", "old");
        rig.Dir.Write("apps/Tool/m.dll", "old");
        rig.Dir.Write("apps/Tool/shader/open.fs", "old");
        zipBytes = MakeZip(("a.dll", "new"), ("m.dll", "new"), ("n.dll", "new"), ("shader", "now a file"), ("Tool.exe", "new"));
        string[] before = Snapshot();
        using (new FileStream(rig.Dir.File("apps/Tool/" + inUse), FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        }

        Assert.Equal(before, Snapshot());
        Assert.Contains("was put back as it was", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(Statuses.Update, Recheck(row).Status);
    }

    [Fact]
    public async Task Unpacking_into_a_folder_with_a_clash_writes_nothing()
    {
        string dest = rig.Dir.File("apps/Tool");
        rig.Dir.Write("apps/Tool/b.dll/x.txt", "mine");
        IOException ex = await Assert.ThrowsAsync<IOException>(() => Archives.ExpandToFolderAsync(ZipFileOf(("a.dll", "new"), ("b.dll", "new")), dest, rig.Ctx));
        Assert.Contains("is a folder there and a file in the download. Nothing was unpacked.", ex.Message, StringComparison.Ordinal);
        Assert.False(File.Exists(Path.Combine(dest, "a.dll")));
    }

    [Fact]
    public async Task A_bad_download_is_not_called_skipped_when_the_app_was_opened_meanwhile()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = [1, 2, 3]; // not a zip
        rig.Progress.OnSeen = _ =>
        {
            if (rig.Http.Requests.Count > 0)
            {
                rig.Shell.StartsAfterChecks = 1; // the installer's first check still says no
            }
        };
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([row]);
        Assert.Contains("Not updated (see above): Tool", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain("Skipped", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_all_does_not_call_a_missing_EmuDeck_finished()
    {
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([PlainRow(EmuApp("emu_install"))]);
        Assert.Contains("EmuDeck not found at", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not updated (see above): Emu", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Update_all_goes_on_after_an_error()
    {
        AppRow bad = ZipRow("Bad"), good = ZipRow("Good");
        rig.Progress.OnSeen = _ =>
        {
            rig.Progress.OnSeen = null;
            throw new InvalidOperationException("boom");
        };
        zipBytes = MakeZip(("Good.exe", "new"));
        rig.Prompts.Ticks.Enqueue([0, 1]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([bad, good]);
        Assert.Contains("  Error: boom", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Finished: Good", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not updated (see above): Bad", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Progress_has_the_size_and_cancel_is_off_from_the_backup_on()
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("Tool.exe", "new"));
        await new Updater(rig.Ctx, null).UpdateNowAsync(row);
        Assert.Contains($"0 of {zipBytes.Length}", rig.Progress.Seen);
        Assert.Equal("working, no cancel", rig.Progress.Seen[^1]);
        Assert.Single(rig.Progress.Seen, "working, no cancel");
    }

    /// <summary>Cancel pressed while downloading, while unpacking, and in the last moment before the backup.</summary>
    [Theory]
    [InlineData("0 of")]
    [InlineData("working")]
    [InlineData("working, no cancel")]
    public async Task Cancel_before_the_backup_changes_nothing(string at)
    {
        AppRow row = ZipRow("Tool");
        zipBytes = MakeZip(("Tool.exe", "new"));
        using var cancel = new CancellationTokenSource();
        rig.Progress.OnSeen = what =>
        {
            // the first "working" is the start of the update: press during the last one, the unpacking
            if (at == "working" ? rig.Progress.Seen.Count(s => s == at) == 3 : what.StartsWith(at, StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };
        await new Updater(rig.Ctx, null).UpdateNowAsync(row, cancel.Token);
        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal("old", File.ReadAllText(row.Exe));
        Assert.Empty(Backups);
        Assert.Empty(Directory.GetDirectories(rig.Ctx.TempDir));
        Assert.Contains("  Cancelled. Tool was not changed.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Log.Lines, l => l.Color == LogColor.Red);
        Assert.Equal(at != "0 of", File.Exists(Path.Combine(rig.Ctx.DownloadDir, "Mod-v1.3.zip")));
    }

    [Fact]
    public async Task Cancel_during_the_copy_finishes_it_and_stops_the_rest()
    {
        AppRow first = ZipRow("First"), second = ZipRow("Second");
        zipBytes = MakeZip(("First.exe", "new"), ("b.dll", "new"));
        using var cancel = new CancellationTokenSource();
        rig.Mark.OnMark = f =>
        {
            if (f.EndsWith("First.exe", StringComparison.Ordinal))
            {
                cancel.Cancel();
            }
        };
        rig.Prompts.Ticks.Enqueue([0, 1]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([first, second], cancel.Token);
        Assert.True(cancel.IsCancellationRequested);
        Assert.Equal("new", File.ReadAllText(first.Exe));
        Assert.True(File.Exists(rig.Dir.File("apps/First/b.dll")));
        Assert.Single(Backups);
        Assert.Equal("old", File.ReadAllText(second.Exe));
        Assert.Contains("Finished: First", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Not started: Second", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task EmuDeck_is_not_stopped_once_it_runs()
    {
        rig.Dir.Write("AppData/EmuDeck/backend/functions/all.ps1", "#");
        using var cancel = new CancellationTokenSource();
        rig.Progress.OnSeen = what =>
        {
            if (what == "working, no cancel")
            {
                cancel.Cancel();
            }
        };
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Ctx, null).UpdateAllAsync([PlainRow(EmuApp("emu_install"))], cancel.Token);
        Assert.Empty(rig.Runner.Runs); // pressed just before: never started

        using var late = new CancellationTokenSource();
        rig.Progress.OnSeen = null;
        rig.Runner = new FakeRunner((_, _) =>
        {
            late.Cancel();
            return new ProcessOutcome(0, "");
        });
        rig.Prompts.Ticks.Enqueue([0]);
        await new Updater(rig.Rebuild(), null).UpdateAllAsync([PlainRow(EmuApp("emu_install"))], late.Token);
        Assert.Single(rig.Runner.Runs);
        Assert.False(rig.Runner.LastCancel.CanBeCanceled);
    }
}
