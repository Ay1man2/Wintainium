using System.IO.Compression;
using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>Add app (A-01 to A-09), with the network, prompts and folders faked.</summary>
public sealed class AddAppTests : IDisposable
{
    private const string Base = "https://dl.example/rel/";
    private readonly InstallRig rig;
    private readonly AppList list;
    private ReleaseInfo? latest;
    private int lookups;

    private static readonly byte[] SummedZip = Zip(("Sum/sum.exe", "exe"));

    public AddAppTests()
    {
        string sum = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(SummedZip));
        var http = new FakeHttp()
            .On(Base + "Sum-1.0.zip", _ => Bytes(SummedZip))
            .On(Base + "Deep-1.0.zip", _ => Bytes(Zip(("Deep/sub/data.bin", "x"))))
            .On(Base + "Sum-1.0.zip.sha256", _ => Bytes(Encoding.UTF8.GetBytes(sum + "  Sum-1.0.zip\n")))
            .On(Base + "Tool-1.4.2-windows-x64.zip", _ => Bytes(Zip(("Tool/tool.exe", "exe"), ("Tool/readme.txt", "hi"))))
            .On(Base + "Pack-v3.zip", _ => Bytes(Zip(("patches/a.ips", "x"), ("readme.txt", "hi"))))
            .On(Base + "Single-1.4.2.exe", _ => Bytes(Encoding.UTF8.GetBytes("program")))
            .On(Base + "Many-1.0.zip", _ => Bytes(Zip(("a.exe", "new"), ("sub/b.txt", "b"), ("top.txt", "t"), ("zz/last.txt", "x"))))
            .On(Base + "Two-1.0.zip", _ => Bytes(Zip(("a.exe", "a"), ("sub/b.exe", "b"))));
        rig = new InstallRig(http);
        rig.Dir.Write("apps.json", "[]");
        list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
    }

    public void Dispose() => rig.Dispose();

    private static HttpResponseMessage Bytes(byte[] b) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(b) };

    private static byte[] Zip(params (string Name, string Text)[] entries)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach ((string name, string text) in entries)
            {
                using Stream s = zip.CreateEntry(name).Open();
                s.Write(Encoding.UTF8.GetBytes(text));
            }
        }

        return ms.ToArray();
    }

    private static ReleaseInfo Release(string tag, params string[] files) => new()
    {
        Tag = tag,
        Date = new DateTime(2026, 11, 20, 0, 0, 0, DateTimeKind.Utc),
        Page = "https://github.com/o/tool/releases/tag/" + tag,
        Assets = [.. files.Select(f => new ReleaseAsset(f, Base + f))],
        Notes = "",
    };

    private AddApp Flow()
    {
        var updater = new Updater(rig.Ctx, list);
        return new AddApp(rig.Ctx, updater, list, rig.Dir.File("Apps"), (_, _) =>
        {
            lookups++;
            return Task.FromResult(latest);
        });
    }

    /// <summary>Paste a link, change some answers, press Install (or Add).</summary>
    private async Task<AppEntry?> AddAsync(string link, Action<AddPlan>? edit = null, bool prerelease = false, AddApp? flow = null, CancellationToken cancel = default)
    {
        flow ??= Flow();
        AddPlan plan = await flow.PlanAsync(AddApp.ParseSource(link)!, prerelease, cancel);
        edit?.Invoke(plan);
        return await flow.CarryOutAsync(plan, cancel);
    }

    private static Action<AddPlan> Have(string path, bool isLatest = true) => p =>
    {
        p.AlreadyInstalled = true;
        p.InstalledPath = path;
        p.FolderIsLatest = isLatest;
    };

    private AppEntry Saved() => Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);

    // ---- A-01: links ----

    [Theory]
    [InlineData("https://github.com/PCSX2/pcsx2", "github", "PCSX2/pcsx2", "", "", "pcsx2")]
    [InlineData("https://github.com/PCSX2/pcsx2.git", "github", "PCSX2/pcsx2", "", "", "pcsx2")]
    [InlineData("https://github.com/PCSX2/pcsx2/releases/tag/v2.0", "github", "PCSX2/pcsx2", "", "", "pcsx2")]
    [InlineData("  PCSX2/pcsx2  ", "github", "PCSX2/pcsx2", "", "", "pcsx2")]
    [InlineData("https://maker.itch.io/cool-game", "itch", "", "https://maker.itch.io/cool-game", "", "cool-game")]
    [InlineData("http://maker.itch.io/cool-game/devlog", "itch", "", "https://maker.itch.io/cool-game", "", "cool-game")]
    [InlineData("https://gitlab.com/group/sub/proj", "gitlab", "", "", "https://gitlab.com/api/v4/projects/group%2Fsub%2Fproj/releases/permalink/latest", "proj")]
    [InlineData("https://gitlab.com/group/proj/-/releases", "gitlab", "", "", "https://gitlab.com/api/v4/projects/group%2Fproj/releases/permalink/latest", "proj")]
    [InlineData("https://codeberg.org/owner/app", "gitea", "", "", "https://codeberg.org/api/v1/repos/owner/app/releases/latest", "app")]
    [InlineData("https://git.example.org/owner/app.git", "gitea", "", "", "https://git.example.org/api/v1/repos/owner/app/releases/latest", "app")]
    [InlineData("https://github.com/o/tool?tab=readme-ov-file", "github", "o/tool", "", "", "tool")]
    [InlineData("https://github.com/o/tool#readme", "github", "o/tool", "", "", "tool")]
    [InlineData("https://github.com/o/tool.git?x=1#y", "github", "o/tool", "", "", "tool")]
    [InlineData("https://github.com/o/tool/?tab=readme-ov-file#install", "github", "o/tool", "", "", "tool")]
    [InlineData("https://github.com/o/tool/releases?q=a/b&expanded=true", "github", "o/tool", "", "", "tool")]
    [InlineData("https://maker.itch.io/cool-game?download#files", "itch", "", "https://maker.itch.io/cool-game", "", "cool-game")]
    [InlineData("https://gitlab.com/group/sub/proj?ref_type=heads", "gitlab", "", "", "https://gitlab.com/api/v4/projects/group%2Fsub%2Fproj/releases/permalink/latest", "proj")]
    [InlineData("https://gitlab.com/group/proj/#readme", "gitlab", "", "", "https://gitlab.com/api/v4/projects/group%2Fproj/releases/permalink/latest", "proj")]
    [InlineData("https://gitlab.com/group/proj/-/releases?sort=asc", "gitlab", "", "", "https://gitlab.com/api/v4/projects/group%2Fproj/releases/permalink/latest", "proj")]
    [InlineData("https://codeberg.org/owner/app?lang=de", "gitea", "", "", "https://codeberg.org/api/v1/repos/owner/app/releases/latest", "app")]
    [InlineData("https://codeberg.org/owner/app#install", "gitea", "", "", "https://codeberg.org/api/v1/repos/owner/app/releases/latest", "app")]
    public void Links_are_recognised(string text, string source, string repo, string url, string api, string shortName) =>
        Assert.Equal(new AddSource(source, repo, url, api, shortName), AddApp.ParseSource(text));

    [Theory]
    [InlineData("")]
    [InlineData("just words")]
    [InlineData("https://example.org")]
    [InlineData("ftp://example.org/a/b")]
    public void Other_text_is_not_a_link(string text) => Assert.Null(AddApp.ParseSource(text));

    [Fact]
    public void Passwords_in_a_link_are_dropped()
    {
        AddSource? s = AddApp.ParseSource("https://user:secret@git.example.org/owner/app");
        Assert.Equal("https://git.example.org/api/v1/repos/owner/app/releases/latest", s!.Api);
    }

    [Theory]
    [InlineData("Tool-1.4.2-windows-x64.zip", "v1.4.2", @"^Tool-.+-windows-x64\.zip$")]
    [InlineData("Pack.zip", "v3", @"^Pack\.zip$")]
    [InlineData("Pack.zip", "nightly", @"^Pack\.zip$")]
    public void Asset_pattern_wildcards_the_version(string file, string tag, string pattern) =>
        Assert.Equal(pattern, AddApp.AssetPattern(file, tag));

    // ---- flows ----

    [Fact]
    public async Task Working_out_the_defaults_downloads_and_saves_nothing()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-linux.AppImage", "Tool-1.4.2-windows-x64.zip");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("https://github.com/o/Tool")!);
        Assert.Equal("Tool", plan.AppName);
        Assert.Equal(rig.Dir.File("Apps/Tool"), plan.Folder);
        Assert.Equal("Tool-1.4.2-windows-x64.zip", plan.File!.Name);
        Assert.False(plan.Prerelease);
        Assert.False(plan.AlreadyInstalled);
        Assert.Null(plan.Missing());
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(rig.Prompts.Asked);
        Assert.False(Directory.Exists(rig.Dir.File("Apps")));
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task Itch_tracks_an_installed_copy()
    {
        string exe = rig.Dir.Write("Cool/cool.exe", "x");
        AppEntry? e = await AddAsync("https://maker.itch.io/cool-game", p => p.InstalledPath = $"\"{exe}\"");
        Assert.NotNull(e);
        AppEntry saved = Saved();
        Assert.Equal("cool-game", saved.Name);
        Assert.Equal("itch", saved.Source);
        Assert.Equal(exe, saved.Exe);
        Assert.Equal(["page"], saved.Update);
        Assert.Equal(["name", "source", "url", "exe", "update"], saved.Json.Select(kv => kv.Key));
        Assert.Contains("Updates open its itch.io page.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(0, lookups);
    }

    // ---- X-61: the program's own name ----

    private void Named(string exe, string product, string description = "") =>
        rig.Probe.Programs[exe] = new Core.Status.ExeInfo(true, "4.15", DateTime.UtcNow) { ProductName = product, Description = description };

    [Fact]
    public async Task A_picked_program_gives_its_own_name()
    {
        string exe = rig.Dir.Write("MyTools/Rufus/rufus-4.15.exe", "x");
        Named(exe, "Rufus");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("https://github.com/pbatard/rufus")!);
        Assert.Equal("rufus", plan.AppName);
        Have(exe)(plan);
        plan.ProgramName = Flow().ProgramNameOf(plan);
        Assert.Equal("Rufus", plan.AppName);
        plan.AlreadyInstalled = false;
        Assert.Equal(("rufus", ""), (plan.AppName, Flow().ProgramNameOf(plan)));
        plan.AlreadyInstalled = true;
        await Flow().CarryOutAsync(plan);
        Assert.Equal("Rufus", Saved().Name);
    }

    [Fact]
    public async Task A_typed_name_is_never_replaced()
    {
        string exe = rig.Dir.Write("rufus-4.15.exe", "x");
        Named(exe, "Rufus");
        await AddAsync("pbatard/rufus", Have(exe) + (p => p.Name = "rufus"));
        Assert.Equal("rufus", Saved().Name);
    }

    [Fact]
    public async Task An_installed_program_gives_its_own_name()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Named(rig.Dir.File("Apps/tool/tool.exe"), "Tool");
        await AddAsync("o/tool");
        AppEntry saved = Saved();
        Assert.Equal("Tool", saved.Name);
        Assert.StartsWith(rig.Dir.File("Apps/tool"), saved.Exe, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_name_typed_before_installing_stays()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Named(rig.Dir.File("Apps/tool/tool.exe"), "Tool");
        await AddAsync("o/tool", p => p.Name = "tool");
        Assert.Equal("tool", Saved().Name);
    }

    [Fact]
    public async Task An_installed_programs_name_that_another_app_has_is_not_used()
    {
        list.Add(new AppEntry { Name = "GitHub Tool" });
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Named(rig.Dir.File("Apps/tool/tool.exe"), "GitHub Tool");
        Assert.Equal("tool", (await AddAsync("o/tool"))!.Name);
    }

    [Fact]
    public async Task Itch_games_get_their_own_name_too()
    {
        string exe = rig.Dir.Write("Cool/cool.exe", "x");
        Named(exe, "Cool Game");
        await AddAsync("https://maker.itch.io/cool-game", p => p.InstalledPath = exe);
        Assert.Equal("Cool Game", Saved().Name);
    }

    [Theory]
    // fits the link
    [InlineData("rufus-4.15.exe", "rufus", "Rufus", "", "Rufus")]
    [InlineData("notepad++.exe", "notepad-plus-plus", "Notepad++", "Notepad++", "Notepad++")]
    [InlineData("prismlauncher.exe", "PrismLauncher", "Prism Launcher", "", "Prism Launcher")]
    [InlineData("GitHubDesktop.exe", "desktop", "GitHub Desktop", "", "GitHub Desktop")]
    [InlineData("stremio.exe", "stremio-shell-ng", "Stremio", "", "Stremio")]
    [InlineData("obs64.exe", "obs-studio", "", "OBS Studio", "OBS Studio")]
    [InlineData("x.exe", "rufus", " Rufus® \0", "", "Rufus")]
    [InlineData("x.exe", "rufus", "Rufus 4.15.2389", "", "Rufus")]
    [InlineData("x.exe", "rufus", "Rufus v4.15 (64-bit)", "", "Rufus")]
    [InlineData("x.exe", "electron", "Electron", "", "Electron")]
    // fits the program's file name
    [InlineData("Bitwarden.exe", "clients", "Bitwarden", "", "Bitwarden")]
    [InlineData("notepad.exe", "clients", "Microsoft® Windows® Operating System", "Notepad", "Notepad")]
    // no name, an engine's, a template's, a helper's or another program's: the link's name stays
    [InlineData("rufus.exe", "rufus", "", "", "")]
    [InlineData("rufus.exe", "rufus", " ", "4.15", "")]
    [InlineData("electron.exe", "cool-app", "Electron", "Electron", "")]
    [InlineData("cool.exe", "cool-game", "Godot Engine", "Godot Engine", "")]
    [InlineData("WindowsFormsApp1.exe", "cool-game", "WindowsFormsApp1", "", "")]
    [InlineData("app.exe", "cool-game", "App", "", "")]
    [InlineData("game.exe", "cool-game", "Game", "", "")]
    [InlineData("setup.exe", "cool-game", "Cool Game Setup", "", "")]
    [InlineData("Cool.App.Wpf.exe", "cool", "Cool.App.Wpf", "", "")]
    [InlineData("x.exe", "packages", "Pack", "", "")]
    [InlineData("x.exe", "cool-game", "Something Else", "", "")]
    [InlineData("x.exe", "cool", "Cool makes your computer a lot cooler than before", "", "")]
    // only the link has the capitals
    [InlineData("pcsx2.exe", "PCSX2", "pcsx2", "", "")]
    public void Program_names_are_used_when_they_fit(string exe, string link, string product, string description, string name) =>
        Assert.Equal(name, ProgramName.From(exe, new Core.Status.ExeInfo(true, "", null) { ProductName = product, Description = description }, link));

    [Theory]
    [InlineData("-1.1", 48)]
    [InlineData("-1.1", 20000)]
    [InlineData(" (x64)", 30)]
    [InlineData(" ", 30000)]
    public void A_crafted_product_name_is_turned_down_quickly(string part, int times)
    {
        string name = "Tool" + string.Concat(Enumerable.Repeat(part, times)) + " x";
        var watch = System.Diagnostics.Stopwatch.StartNew();
        ProgramName.From("tool.exe", new Core.Status.ExeInfo(true, "", null) { ProductName = name, Description = name }, "other");
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(2), $"took {watch.Elapsed}");
    }

    [Fact]
    public void The_program_file_is_read_for_its_name()
    {
        // .NET reads its own assemblies on any OS
        Core.Status.ExeInfo info = new Core.Status.FileExeProbe().Probe(typeof(AddApp).Assembly.Location);
        Assert.NotEmpty(info.ProductName);
        Assert.NotEmpty(info.Description);
    }

    [Fact]
    public async Task Itch_without_an_exe_is_cancelled()
    {
        Assert.Null(await AddAsync("https://maker.itch.io/cool-game"));
        Assert.Contains("Install the app from there, then pick its .exe here.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_installed_exe_is_tracked_by_download()
    {
        string exe = rig.Dir.Write("Tools/tool.exe", "x");
        await AddAsync("o/tool", Have(exe) + (p => p.Name = " My Tool "), prerelease: true);
        AppEntry saved = Saved();
        Assert.Equal("My Tool", saved.Name);
        Assert.True(saved.Prerelease);
        Assert.Equal(["download", "page"], saved.Update);
        Assert.Equal(exe, saved.Exe);
        Assert.Empty(rig.Prompts.Asked);
        Assert.Contains("  Added My Tool. To change how it updates, right-click it and choose Edit.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task An_installed_mod_folder_is_tracked_by_release()
    {
        string mod = rig.Dir.Write("Mods/Pack/patches/b.ips", "x");
        rig.Dir.Write("Mods/Pack/a.txt", "x");
        latest = Release("v3");
        await AddAsync("o/pack", Have(rig.Dir.File("Mods/Pack")));
        AppEntry saved = Saved();
        Assert.Equal(mod, saved.Exe);
        Assert.Equal(rig.Dir.File("Mods/Pack"), saved.InstallDir);
        Assert.Equal("v3", saved.InstalledTag);
        Assert.Equal(["zip", "page"], saved.Update);
    }

    [Fact]
    public async Task A_mod_folder_not_on_the_latest_release_is_unknown()
    {
        rig.Dir.Write("Mods/Pack/a.txt", "x");
        latest = Release("v3");
        await AddAsync("o/pack", Have(rig.Dir.File("Mods/Pack"), isLatest: false));
        AppEntry saved = Saved();
        Assert.Equal("unknown", saved.InstalledTag);
        Assert.Equal(rig.Dir.File("Mods/Pack/a.txt"), saved.Exe);
    }

    [Fact]
    public async Task An_empty_mod_folder_is_refused()
    {
        Directory.CreateDirectory(rig.Dir.File("Mods/Empty"));
        latest = Release("v3");
        Assert.Null(await AddAsync("o/pack", Have(rig.Dir.File("Mods/Empty"))));
        Assert.Contains("That folder is empty, so I am not adding it.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task Release_errors_are_reported()
    {
        Assert.Null(await AddAsync("o/tool", flow: Failing(new LookupException("GitHub said 404"))));
        Assert.Contains(("  Could not read the releases: GitHub said 404", LogColor.Red), rig.Log.Lines);
    }

    [Fact]
    public async Task Install_now_unpacks_into_the_default_folder_and_saves_the_pattern()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-linux.AppImage", "Tool-1.4.2-windows-x64.zip");
        await AddAsync("o/tool", p => p.Name = "Tool");
        string dir = rig.Dir.File("Apps/Tool");
        AppEntry saved = Saved();
        Assert.Equal(Path.Combine(dir, "tool.exe"), saved.Exe);
        Assert.Equal(@"^Tool-.+-windows-x64\.zip$", saved.Asset);
        Assert.Equal(["zip", "page"], saved.Update);
        Assert.False(saved.HasInstalledTag);
        Assert.Contains("  Latest release: v1.4.2", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains($"  Installed into {dir}", rig.Log.AllText, StringComparison.Ordinal);
        Assert.DoesNotContain(rig.Prompts.Asked, q => q.StartsWith("Which file?", StringComparison.Ordinal)); // the AppImage isn't offered
    }

    [Fact]
    public async Task Install_now_checks_the_published_checksum()
    {
        latest = Release("v1.0", "Sum-1.0.zip", "Sum-1.0.zip.sha256");
        await AddAsync("o/sum", p => p.Name = "Sum");
        Assert.Contains("  SHA-256 matches the published checksum (Sum-1.0.zip.sha256).", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(rig.Dir.File("Apps/Sum/sum.exe"), Saved().Exe);
    }

    [Theory(DisplayName = "X-29: a file replaced while a question was open is checked against GitHub's current SHA-256")]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Install_now_asks_again_on_a_mismatch(bool replaced)
    {
        latest = Release("v1.4.2", "Single-1.4.2.exe");
        ReleaseAsset asset = latest.Assets[0];
        using HttpResponseMessage resp = await rig.Client.GetAsync(asset.Url);
        string hash = Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(await resp.Content.ReadAsByteArrayAsync()));
        latest = latest with { Assets = [asset with { Digest = "sha256:" + new string('0', 64) }] };
        ReleaseInfo now = replaced ? latest with { Assets = [asset with { Digest = "sha256:" + hash }] } : latest;
        AppEntry? asked = null;
        var updater = new Updater(rig.Ctx, list, (e, _) =>
        {
            asked = e;
            return Task.FromResult<ReleaseInfo?>(now);
        });
        var flow = new AddApp(rig.Ctx, updater, list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(latest));
        AppEntry? added = await AddAsync("o/tool", p => p.InstallDir = rig.Dir.File("Here"), flow: flow);
        Assert.Equal(replaced, added is not null);
        Assert.Equal(("github", "o/tool"), (asked!.Source, asked.Repo));
    }

    [Fact]
    public async Task Install_now_copies_a_non_archive()
    {
        latest = Release("v1.4.2", "Single-1.4.2.exe");
        await AddAsync("o/tool", p => p.InstallDir = rig.Dir.File("Here"));
        AppEntry saved = Saved();
        Assert.Equal(rig.Dir.File("Here/Single-1.4.2.exe"), saved.Exe);
        Assert.Equal(["replace", "page"], saved.Update);
        Assert.Null(saved.RenameFile); // not asked here, so the first update asks
        Assert.Equal(@"^Single-.+\.exe$", saved.Asset);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task The_answer_about_the_file_name_is_saved(bool rename)
    {
        latest = Release("v1.4.2", "Single-1.4.2.exe");
        RenameQuestion? asked = null;
        await AddAsync("o/tool", p =>
        {
            asked = p.NameQuestion();
            p.RenameFile = rename;
        });
        Assert.Equal((rig.Dir.File("Apps/tool"), "Single-1.4.2.exe", "Single-1.4.3.exe"), (asked!.Folder, asked.Now, asked.Next));
        Assert.Equal(rename, Saved().RenameFile);
    }

    [Theory]
    [InlineData("tool-1.3.exe", "tool-1.4.exe", "replace", "tool-1.4.exe")]
    [InlineData("tool-1.4.exe", "tool-1.4.exe", "replace", "tool-1.5.exe")] // the latest already: an example of the next one
    [InlineData("tool.exe", "tool-1.4.exe", "replace", null)]
    [InlineData("tool-1.3.exe", "tool-1.4-setup.exe", "download", null)]
    [InlineData("tool-1.3.exe", "tool-1.4.zip", "download", null)]
    public async Task An_installed_single_exe_is_updated_where_it_is(string exe, string release, string method, string? next)
    {
        string path = rig.Dir.Write("Tools/" + exe, "x");
        latest = Release("v1.4", release);
        RenameQuestion? asked = null;
        await AddAsync("o/tool", Have(path) + (p =>
        {
            asked = p.NameQuestion();
            p.RenameFile = true;
        }));
        Assert.Equal(next, asked?.Next);
        AppEntry saved = Saved();
        Assert.Equal((path, next is null ? null : true), (saved.Exe, saved.RenameFile));
        Assert.Equal([method, "page"], saved.Update);
    }

    [Fact]
    public async Task A_program_that_a_setup_installed_is_only_downloaded()
    {
        string path = rig.Dir.Write("Tools/tool.exe", "x");
        rig.Installed.Entries.Add(new InstalledProgram("k", "Tool", $"\"{path}\",0", "", "") { IsApp = true });
        latest = Release("v1.4", "tool-1.4.exe");
        await AddAsync("o/tool", Have(path));
        Assert.Equal(["download", "page"], Saved().Update);
    }

    [Fact]
    public async Task Nothing_is_asked_about_the_name_of_an_archive_or_a_setup()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Assert.Null((await Flow().PlanAsync(AddApp.ParseSource("o/tool")!)).NameQuestion());
        latest = Release("v1.4.2", "Tool-1.4.2.exe");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        Assert.NotNull(plan.NameQuestion());
        plan.RunSetup = true;
        Assert.Null(plan.NameQuestion());
    }

    [Fact]
    public async Task A_folder_with_files_is_only_used_after_asking()
    {
        rig.Dir.Write("Apps/Tool/old.txt", "x");
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Assert.Null(await AddAsync("o/tool", p => p.Name = "Tool"));
        Assert.Contains($"{rig.Dir.File("Apps/Tool")} already has files in it. Install into it anyway?", rig.Prompts.Asked);
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task Several_programs_ask_which_is_main()
    {
        latest = Release("v1.0", "Two-1.0.zip");
        rig.Prompts.Choices.Enqueue(1);
        await AddAsync("o/two", p => p.Name = "Two");
        Assert.Contains($"Which file is the main program?: a.exe | {Path.Combine("sub", "b.exe")}", rig.Prompts.Asked);
        Assert.Equal(0, Assert.Single(rig.Prompts.EnterPicks)); // the first program starts selected
        Assert.Equal(rig.Dir.File("Apps/Two/sub/b.exe"), Saved().Exe);
    }

    [Fact]
    public async Task Cancel_on_the_main_program_adds_nothing()
    {
        latest = Release("v1.0", "Two-1.0.zip");
        rig.Prompts.Choices.Enqueue(null);
        await AddAsync("o/two", p => p.Name = "Two");
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.False(File.Exists(rig.Dir.File("Apps/Two/a.exe")));
    }

    [Fact]
    public async Task A_data_pack_is_tracked_by_release()
    {
        latest = Release("v3", "Pack-v3.zip");
        await AddAsync("o/pack", p => p.Name = "Pack");
        AppEntry saved = Saved();
        string dir = rig.Dir.File("Apps/Pack");
        Assert.Equal(Path.Combine(dir, "patches", "a.ips"), saved.Exe);
        Assert.Equal(dir, saved.InstallDir);
        Assert.Equal("v3", saved.InstalledTag);
        Assert.Contains("  Tracking it by release: v3 is installed. Wintainium flags the next one.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(rig.Prompts.Asked);
    }

    [Fact]
    public async Task An_install_folder_that_is_a_file_is_refused_before_downloading()
    {
        string file = rig.Dir.Write("Apps/Tool", "a file");
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        Assert.Null(await AddAsync("o/tool", p => p.Name = "Tool"));
        Assert.Contains(($"  {file} is a file, not a folder.", LogColor.Yellow), rig.Log.Lines);
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task A_failed_save_leaves_the_list_as_it_was()
    {
        string exe = rig.Dir.Write("Tools/tool.exe", "x");
        File.Delete(list.FilePath);
        Directory.CreateDirectory(list.FilePath); // the list file can't be written now
        await Assert.ThrowsAnyAsync<IOException>(() => AddAsync("o/tool", Have(exe)));
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task No_exe_and_not_a_pack_uses_the_top_files()
    {
        latest = Release("v3", "Pack-v3.zip");
        await AddAsync("o/pack", p => (p.Name, p.PackWithoutProgram) = ("Pack", false));
        Assert.Equal(rig.Dir.File("Apps/Pack/readme.txt"), Saved().Exe);
        Assert.Equal(["zip", "page"], Saved().Update);
    }

    // ---- Cancel stops Add app (v0.3.0 took Cancel as Enter) ----

    [Theory]
    [InlineData(1)] // while the download is checked for removal
    [InlineData(2)] // after unpacking
    public async Task Cancel_while_installing_leaves_nothing_behind(int at)
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        using var stop = new CancellationTokenSource();
        int waits = 0;
        InstallContext ctx = WithDelay(c =>
        {
            if (++waits == at)
            {
                stop.Cancel();
            }

            c.ThrowIfCancellationRequested();
        });
        var flow = new AddApp(ctx, new Updater(ctx, list), list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(latest));
        Assert.Null(await AddAsync("o/tool", flow: flow, cancel: stop.Token));
        Assert.Equal(at, waits);
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(list.Entries);
        Assert.False(Directory.Exists(rig.Dir.File("Apps")));
        Assert.Empty(Directory.GetFiles(rig.Ctx.DownloadDir));
    }

    [Fact]
    public async Task Cancel_after_installing_also_removes_parent_folders_it_made()
    {
        latest = Release("v1.0", "Two-1.0.zip");
        Assert.Null(await AddAsync("o/two", p => p.InstallDir = rig.Dir.File("New/Deeper/Two"))); // "Which file is the main program?" cancelled
        Assert.False(Directory.Exists(rig.Dir.File("New")));
        Assert.True(Directory.Exists(rig.Dir.Path));
    }

    [Fact]
    public async Task A_folder_typed_with_a_trailing_slash_leaves_no_parent_behind()
    {
        latest = Release("v1.0", "Two-1.0.zip");
        Assert.Null(await AddAsync("o/two", p => p.InstallDir = rig.Dir.File("New/Deep") + Path.DirectorySeparatorChar)); // main program cancelled
        Assert.False(Directory.Exists(rig.Dir.File("New")));
    }

    [Fact]
    public async Task A_copy_that_fails_part_way_leaves_only_what_was_there()
    {
        rig.Dir.Write("Apps/Many/mine.txt", "keep");
        rig.Dir.Write("Apps/Many/top.txt", "was here");
        Directory.CreateDirectory(rig.Dir.File("Apps/Many/zz/last.txt")); // a folder where a file must go
        latest = Release("v1.0", "Many-1.0.zip");
        rig.Prompts.Confirms.Enqueue(true); // install into the folder that has files
        await Assert.ThrowsAnyAsync<Exception>(() => AddAsync("o/many", p => p.Name = "Many"));
        Assert.Equal(
            ["mine.txt", "top.txt"],
            Directory.GetFiles(rig.Dir.File("Apps/Many"), "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(rig.Dir.File("Apps/Many"), f)).Order(StringComparer.Ordinal));
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Many/sub")));
        Assert.True(Directory.Exists(rig.Dir.File("Apps/Many/zz/last.txt")));
        Assert.Empty(Directory.GetFiles(rig.Ctx.DownloadDir));
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task Cancel_after_installing_removes_what_it_installed_but_not_files_that_were_there()
    {
        rig.Dir.Write("Apps/Two/mine.txt", "keep");
        Directory.CreateDirectory(rig.Dir.File("Apps/Two/empty-before"));
        latest = Release("v1.0", "Two-1.0.zip");
        rig.Prompts.Confirms.Enqueue(true); // install into the folder that has files
        Assert.Null(await AddAsync("o/two", p => p.Name = "Two")); // "Which file is the main program?" cancelled
        Assert.Empty(list.Entries);
        Assert.Equal("keep", File.ReadAllText(rig.Dir.File("Apps/Two/mine.txt")));
        Assert.False(File.Exists(rig.Dir.File("Apps/Two/a.exe")));
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Two/sub")));
        Assert.True(Directory.Exists(rig.Dir.File("Apps/Two/empty-before")));
        Assert.Empty(Directory.GetFiles(rig.Ctx.DownloadDir));
        Assert.Contains("  Removed the 2 file(s) it had installed.", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Not_a_pack_and_nothing_at_the_top_is_refused()
    {
        latest = Release("v1.0", "Deep-1.0.zip");
        Assert.Null(await AddAsync("o/deep", p => (p.Name, p.PackWithoutProgram) = ("Deep", false)));
        Assert.Contains(("  No program file at the top of that folder, so I am not adding it.", LogColor.Red), rig.Log.Lines);
        Assert.Empty(list.Entries);
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Deep"))); // what it unpacked is taken away again
    }

    [Fact]
    public async Task A_program_removed_by_windows_security_is_not_added()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip");
        InstallContext ctx = WithDelay(_ => File.Delete(rig.Dir.File("Apps/Tool/tool.exe")));
        var flow = new AddApp(ctx, new Updater(rig.Ctx, list), list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(latest));
        Assert.Null(await AddAsync("o/tool", p => p.Name = "Tool", flow: flow));
        Assert.Contains(("  Not adding Tool.", LogColor.Red), rig.Log.Lines);
        Assert.Empty(list.Entries);
    }

    // ---- X-22: the defaults and the answers in the window ----

    [Fact]
    public async Task A_file_is_only_chosen_when_it_is_clear()
    {
        latest = Release("v1", "tool-arm64.zip", "tool-win-arm64.zip", "tool.zip.sha256");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        if (System.Runtime.InteropServices.RuntimeInformation.OSArchitecture != System.Runtime.InteropServices.Architecture.Arm64)
        {
            Assert.Null(plan.File);
            Assert.Equal("Pick which file to download.", plan.Missing());
        }

        plan.File = plan.Release.Files[1];
        Assert.Null(plan.Missing());
        Assert.Equal(2, plan.Release.Files.Count); // the checksum file isn't offered
    }

    [Fact]
    public async Task Tags_are_saved_with_the_new_app()
    {
        latest = Release("v1", "tool.zip");
        string exe = rig.Dir.Write("Have/tool.exe", "x");
        AppEntry? e = await AddAsync("o/tool", p =>
        {
            Have(exe)(p);
            p.Tags = ["Tools", "tools", " My  mods "];
        });
        Assert.Equal(["Tools", "My mods"], e!.Tags);
        Assert.Equal(["Tools", "My mods"], Saved().Tags);
    }

    [Fact]
    public async Task Files_that_look_alike_are_left_to_the_person()
    {
        latest = Release("v1", "tool-16x9-win-x64.zip", "tool-4x3-win-x64.zip");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        Assert.Null(plan.File);
        Assert.Equal("Pick which file to download.", plan.Missing());
        Assert.Null(await Flow().CarryOutAsync(plan));
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task The_picked_file_is_downloaded()
    {
        latest = Release("v1.4.2", "Tool-1.4.2-windows-x64.zip", "Single-1.4.2.exe");
        await AddAsync("o/tool", p => p.File = p.Release.Files.Single(f => f.Name == "Single-1.4.2.exe"));
        Assert.Equal(rig.Dir.File("Apps/tool/Single-1.4.2.exe"), Saved().Exe);
        Assert.Equal(1, rig.Http.CountFor(Base));
        Assert.Empty(rig.Prompts.Asked);
    }

    [Fact]
    public async Task A_new_lookup_keeps_the_edits()
    {
        latest = Release("v1", "a-win-x64.zip", "b-win-x64.zip");
        AddApp flow = Flow();
        AddPlan plan = await flow.PlanAsync(AddApp.ParseSource("o/tool")!);
        plan.Name = "Mine";
        plan.File = plan.Release.Files[1];
        latest = Release("v2-beta", "a-win-x64.zip", "b-win-x64.zip");
        plan.Take(await flow.LookUpAsync(plan.Source, prerelease: true));
        Assert.True(plan.Prerelease);
        Assert.Equal(("Mine", "v2-beta", "b-win-x64.zip"), (plan.AppName, plan.Release.Latest!.Tag, plan.File!.Name));
        latest = Release("v3", "c-win-x64.zip");
        plan.Take(await flow.LookUpAsync(plan.Source, prerelease: false));
        Assert.Equal("c-win-x64.zip", plan.File!.Name);
    }

    [Fact]
    public async Task The_default_folder_follows_the_name_and_stays_below_the_install_folder()
    {
        latest = Release("v1", "a.zip");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        plan.Name = "Tool: Next";
        Assert.Equal(rig.Dir.File("Apps/Tool_ Next"), plan.Folder);
        plan.Name = @"..\..\x";
        Assert.Equal(rig.Dir.File("Apps/.._.._x"), plan.Folder);
        plan.Name = "..";
        Assert.Equal(rig.Dir.File("Apps/app"), plan.Folder);
        plan.InstallDir = "somewhere";
        Assert.Equal("The install folder must be a full path. Use Browse to pick one.", plan.Missing());
        Assert.Equal(Path.Combine(rig.Dir.File("Apps"), "app"), plan.DefaultFolder);
    }

    [Fact]
    public async Task Installed_paths_are_checked()
    {
        latest = Release("v1", "a.zip");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        Have("")(plan);
        Assert.Equal("Pick the app's .exe, or a mod's folder.", plan.Missing());
        plan.InstalledPath = rig.Dir.File("gone.exe");
        Assert.Equal($"Not found: {rig.Dir.File("gone.exe")}", plan.Missing());
        plan.InstalledPath = rig.Dir.Write("tool.lnk", "x");
        Assert.StartsWith("That is a shortcut.", plan.Missing(), StringComparison.Ordinal);
        AddPlan itch = await Flow().PlanAsync(AddApp.ParseSource("https://maker.itch.io/cool-game")!);
        itch.InstalledPath = rig.Dir.Path;
        Assert.Equal("Pick the app's .exe, not a folder.", itch.Missing());
    }

    [Fact]
    public async Task An_installed_exe_needs_no_release_but_a_mod_folder_does()
    {
        AddPlan plan = await Failing(new LookupException("down")).PlanAsync(AddApp.ParseSource("o/tool")!);
        Assert.Equal("Could not read the releases: down", plan.Missing());
        Have(rig.Dir.Write("tool.exe", "x"))(plan);
        Assert.Null(plan.Missing());
        plan.InstalledPath = rig.Dir.Path;
        Assert.Equal("Could not read the releases: down", plan.Missing());
    }

    [Theory]
    [InlineData("o/tool", false, 404, "", "there is no release at that link (404). If the project only has pre-releases, choose Edit and select Include pre-releases.")]
    [InlineData("o/tool", true, 404, "", "there is no release at that link (404).")]
    [InlineData("https://codeberg.org/o/tool", false, 404, "", "there is no release at that link (404).")]
    [InlineData("o/tool", false, 403, "rate limit", "GitHub's hourly lookup limit was reached. It resets within the hour. Click More > Setup to add a free GitHub token (5,000 lookups an hour).")]
    [InlineData("o/tool", false, 401, "Bad credentials", "GitHub rejected the saved token (expired or deleted). Click More > Setup to save a new one.")]
    public async Task A_failed_lookup_says_what_to_do(string link, bool prerelease, int code, string body, string why)
    {
        AddApp flow = Failing(new LookupException("raw text", (HttpStatusCode)code, body, unreachable: false));
        AddPlan plan = await flow.PlanAsync(AddApp.ParseSource(link)!, prerelease);
        Assert.Equal("Could not read the releases: " + why, plan.Release.Problem);
    }

    [Fact]
    public async Task An_unreachable_site_is_named()
    {
        AddApp flow = Failing(new LookupException("raw text", null, "", unreachable: true));
        AddPlan plan = await flow.PlanAsync(AddApp.ParseSource("https://codeberg.org/o/tool")!);
        Assert.Equal("Could not read the releases: codeberg.org can't be reached. Check your internet connection, then try again.", plan.Missing());
    }

    [Fact]
    public async Task No_windows_file_is_said_before_installing()
    {
        latest = Release("v1", "tool-linux.tar.gz", "tool.AppImage");
        AddPlan plan = await Flow().PlanAsync(AddApp.ParseSource("o/tool")!);
        Assert.StartsWith("This release has no Windows download.", plan.Missing(), StringComparison.Ordinal);
        Assert.Null(await Flow().CarryOutAsync(plan));
        Assert.Empty(rig.Http.Requests);
    }

    [Fact]
    public async Task A_project_that_is_already_listed_is_pointed_out()
    {
        list.Add(new AppEntry { Name = "My copy", Repo = "O/Tool" });
        latest = Release("v1", "a.zip");
        AddApp flow = Flow();
        Assert.Equal("My copy", flow.AlreadyListed(await flow.PlanAsync(AddApp.ParseSource("o/tool")!)));
        AddPlan other = await flow.PlanAsync(AddApp.ParseSource("o/other")!);
        Assert.Null(flow.AlreadyListed(other));
        other.Name = "my COPY";
        Assert.Equal("My copy", flow.AlreadyListed(other));
    }

    [Theory]
    [InlineData("https://github.com/o/tool/releases", "https://github.com/o/tool/releases")]
    [InlineData("  https://me:secret@codeberg.org/o/app\r\nA title", "https://codeberg.org/o/app")]
    [InlineData("https://maker.itch.io/cool-game", "https://maker.itch.io/cool-game")]
    [InlineData("and/or", null)]
    [InlineData("see https://github.com/o/tool", null)]
    [InlineData("https://example.org", null)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Only_a_link_is_offered_from_the_clipboard(string? text, string? link) => Assert.Equal(link, AddApp.LinkIn(text));

    [Theory]
    [InlineData("tool", "crash_handler.exe|tool.exe|unins000.exe", "tool.exe")]
    [InlineData("tool", "crash_handler.exe|main.exe", "main.exe")]
    [InlineData("My Tool", "bin/other.exe|mytool-x64.exe", "mytool-x64.exe")]
    [InlineData("tool", "tool-avx2.exe|tool-sse4.exe", null)]
    [InlineData("tool", "a/tool.exe|b/tool.exe", null)]
    [InlineData("tool", "a.exe|b.exe", null)]
    [InlineData("tool", "setup.exe|unins000.exe", null)]
    [InlineData("updater", "a.exe|updater.exe", "updater.exe")]
    public void The_main_program_is_only_picked_when_it_is_clear(string app, string programs, string? main) =>
        Assert.Equal(main, MainProgram.Guess(programs.Split('|'), app));

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task A_clear_main_program_is_not_asked_unless_wanted(bool ask)
    {
        latest = Release("v1.0", "Two-1.0.zip");
        rig.Prompts.Choices.Enqueue(1);
        await AddAsync("o/two", p => (p.Name, p.AskMainProgram) = ("A", ask));
        Assert.Equal(rig.Dir.File(ask ? "Apps/A/sub/b.exe" : "Apps/A/a.exe"), Saved().Exe);
        Assert.Equal(ask ? 1 : 0, rig.Prompts.Asked.Count);
    }

    private AddApp Failing(Exception ex) => new(rig.Ctx, new Updater(rig.Ctx, list), list, rig.Dir.File("Apps"), (_, _) => throw ex);

    /// <summary>The rig's context with something happening during each wait.</summary>
    private InstallContext WithDelay(Action<CancellationToken> during) => new()
    {
        Http = rig.Ctx.Http,
        Log = rig.Ctx.Log,
        Prompts = rig.Ctx.Prompts,
        Shell = rig.Ctx.Shell,
        Mark = rig.Ctx.Mark,
        Threats = rig.Ctx.Threats,
        Processes = rig.Ctx.Processes,
        DownloadDir = rig.Ctx.DownloadDir,
        EmuDeckExe = rig.Ctx.EmuDeckExe,
        EmuDeckData = rig.Ctx.EmuDeckData, // never the real EmuDeck folder (its 7-Zip would take over the unpack)
        TempDir = rig.Ctx.TempDir,
        Delay = (_, c) =>
        {
            during(c);
            return Task.CompletedTask;
        },
    };
}
