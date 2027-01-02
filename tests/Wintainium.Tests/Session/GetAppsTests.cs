using System.IO.Compression;
using System.Net;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>Get apps (X-25), with the network, prompts and folders faked.</summary>
public sealed class GetAppsTests : IDisposable
{
    private const string Base = "https://dl.example/rel/";

    private const string Made = """
        [
          { "name": "Kite", "exe": ["%APPDATA%\\Kites\\kite-qt.exe"], "source": "github", "repo": "o/kite", "tag": "latest", "graceDays": 30,
            "update": ["emudeck", "page"], "emudeckFn": "Kite_install", "asset": "^kite-\\w+-win64\\.zip$", "get": { "about": "Flies high", "how": "zip" } },
          { "name": "Boat", "exe": ["C:\\Boat\\boat.exe"], "source": "github", "repo": "o/boat", "prerelease": true,
            "update": ["page"], "downloadUrl": "https://dl.example/rel/boat-{version}.zip", "asset": "^boat-[\\d.]+\\.zip$", "get": { "about": "Floats", "how": "zip" } },
          { "name": "Anvil", "exe": ["C:\\Anvil\\anvil.exe"], "source": "github", "repo": "o/anvil", "update": ["page"], "asset": "^anvil\\.7z$", "get": { "about": "Heavy", "how": "7z" } },
          { "name": "Drum", "exe": ["{EmulationPath}\\drum.exe"], "source": "github", "repo": "o/drum", "update": ["page"], "get": { "about": "Loud", "how": "installer", "site": "https://drum.example/" } },
          { "name": "Scan only", "exe": ["C:\\S\\s.exe"], "source": "github", "repo": "o/s", "update": ["page"] }
        ]
        """;

    /// <summary>File names of real releases, looked up 2026-12-25: the one to install, then ones it must not be mistaken for.</summary>
    public static readonly TheoryData<string, string, string[]> RealFiles = new()
    {
        { "PCSX2", "pcsx2-v2.9.263-windows-x64-Qt.7z", ["pcsx2 v2.9.263 source code.zip"] },
        { "DuckStation", "duckstation-windows-x64-release.zip", ["duckstation-windows-x64-sse2-release.zip", "duckstation-windows-arm64-release.zip", "duckstation-windows-x64-release-symbols.7z", "duckstation-windows-x64-installer.exe", "duckstation-mac-release.zip"] },
        { "RPCS3", "rpcs3-v0.0.44-20782-71727479_win64_msvc.7z", [] },
        { "xemu", "xemu-0.8.141-windows-x86_64.zip", ["xemu-win-x86_64-release.zip", "xemu-0.8.141-dbg-windows-x86_64.zip", "xemu-0.8.141-windows-x86_64-pdb.zip", "xemu-0.8.141-windows-arm64.zip"] },
        { "Vita3K", "windows-latest.zip", ["windows-latest.7z", "windows-arm64-latest.zip", "ubuntu-latest.zip"] },
        { "PPSSPP", "PPSSPP-v2.0.2-Windows-x64.zip", ["PPSSPP-v2.0.2-Windows-ARM64.zip", "PPSSPPSDL-macOS-v2.0.2.zip"] },
        { "Xenia Canary", "xenia_canary_windows.7z", ["xenia_canary_linux.AppImage"] },
        { "Azahar", "azahar-windows-msvc-2127.1.1.zip", ["azahar-windows-mxe-2127.1.1.zip", "azahar-windows-msvc-2127.1.1-installer.exe", "azahar-libretro-windows-x86_64-2127.1.1.zip"] },
        { "Cemu", "cemu-2.6-windows-x64.zip", ["cemu-2.6-ubuntu-22.04-x64.zip", "cemu-2.6-macos-12-x64.dmg"] },
        { "Dolphin", "dolphin-2609b-x64.7z", ["dolphin-2609b-arm64.7z"] },
        { "melonDS", "melonDS-1.1-windows-x86_64.zip", ["melonDS-1.1-windows-aarch64.zip", "melonDS-1.1-ubuntu-x86_64.zip", "melonDS-1.1-appimage-x86_64.zip"] },
        { "mGBA", "mGBA-0.11.0-win64.7z", ["mGBA-0.11.0-win32.7z", "mGBA-0.11.0-win64-installer.exe", "mGBA-0.11.0-vita.7z"] },
        // the rest were looked up 2026-12-28
        { "Flycast", "flycast-win64-2.7.zip", ["flycast-macOS-2.7.zip", "flycast-2.7.appx", "flycast-x86_64-2.7.AppImage"] },
        { "NeoStation", "neostation-windows-x64-1.0.0-rc.2+3002.zip", [] },
        { "Moonlight", "MoonlightPortable-x64-6.2.0.zip", ["MoonlightPortable-arm64-6.2.0.zip", "Moonlight-SteamLink-6.2.0.zip", "MoonlightSetup-6.2.0.exe"] },
        { "Prism Launcher", "PrismLauncher-Windows-MSVC-Portable-12.0.0.zip", ["PrismLauncher-Windows-MSVC-12.0.0.zip", "PrismLauncher-Windows-MinGW-w64-Portable-12.0.0.zip", "PrismLauncher-Windows-MSVC-Setup-12.0.0.exe"] },
        { "Notepad++", "npp.8.9.9.1.portable.x64.zip", ["npp.8.9.9.1.Installer.x64.exe", "npp.8.9.9.1.portable.zip", "npp.8.9.9.1.portable.arm64.zip"] },
        { "LocalSend", "LocalSend-1.19.1-windows-x86-64.exe", ["LocalSend-1.19.1-windows-arm-64.exe", "LocalSend-1.19.1-windows-x86-64.zip", "LocalSend-CLI-1.19.1-windows-x86-64.exe"] },
        { "OBS Studio", "OBS-Studio-33.0.3-Windows-x64.zip", ["OBS-Studio-33.0.3-Windows-x64-PDBs.zip", "OBS-Studio-33.0.3-Windows-arm64.zip", "OBS-Studio-33.0.3-Windows-x64-Installer.exe"] },
        { "HandBrake", "HandBrake-1.12.0-x86_64-Win_GUI.zip", ["HandBrake-1.12.0-arm64-Win_GUI.zip", "HandBrake-1.12.0-x86_64-Win_GUI.zip.sig", "HandBrakeCLI-1.12.0-win-x86_64.zip", "LibHB-1.12.0-win-x86_64.zip"] },
        { "Audacity", "audacity-win-4.0.2-x86_64.7z", ["audacity-win-4.0.2-arm64.7z", "audacity-win-4.0.2-x86_64.msi"] },
        { "LosslessCut", "LosslessCut-win-x64.7z", ["LosslessCut-win-arm64.7z", "LosslessCut-win-x64-DONT-USE-THIS-FILE.appx"] },
        { "ScreenToGif", "ScreenToGif.2.43.2.Portable.x64.zip", ["ScreenToGif.2.43.2.Light.Portable.x64.zip", "ScreenToGif.2.43.2.Portable.x86.zip", "ScreenToGif.2.43.2.Portable.Arm64.zip"] },
        { "Upscayl", "upscayl-2.15.0-win.zip", ["upscayl-2.15.0-win.exe"] },
        { "PowerShell", "PowerShell-7.7.1-win-x64.zip", ["PowerShell-7.7.1-win-x86.zip", "PowerShell-7.7.1-win-fxdependent.zip", "PowerShell-7.7.1-win-x64.msi"] },
        { "DB Browser for SQLite", "DB.Browser.for.SQLite-v3.13.1-win64.zip", ["DB.Browser.for.SQLite-v3.13.1-win32.zip", "DB.Browser.for.SQLite-v3.13.1-win64.msi"] },
        { "Bruno", "bruno_4.4.0_x64_win.zip", ["bruno_4.4.0_x64_win.exe", "bruno_4.4.0_x64_win.msi"] },
        { "7-Zip", "7z2606-x64.exe", ["7z2606-arm64.exe", "7z2606.exe", "7z2606-x64.msi"] },
        { "Brave", "BraveBrowserStandaloneSetup.exe", ["BraveBrowserSetup.exe", "BraveBrowserStandaloneSetup32.exe", "BraveBrowserStandaloneSetupArm64.exe", "BraveBrowserStandaloneSilentSetup.exe"] },
        { "Git", "Git-2.56.1.2-64-bit.exe", ["Git-2.56.1.2-arm64.exe", "PortableGit-2.56.1.2-64-bit.7z.exe"] },
        { "GitHub CLI", "gh_2.108.0_windows_amd64.msi", ["gh_2.108.0_windows_arm64.msi", "gh_2.108.0_windows_amd64.zip"] },
        { "Heroic Games Launcher", "Heroic-2.22.4-Setup-x64.exe", ["Heroic-2.22.4-Setup-arm64.exe", "Heroic-2.22.4-Portable-x64.exe"] },
        { "Playnite", "Playnite1068.exe", [] },
        { "PowerToys", "PowerToysUserSetup-0.103.3551.0-x64.exe", ["PowerToysSetup-0.103.3551.0-x64.exe", "PowerToysUserSetup-0.103.3551.0-arm64.exe"] },
        { "Sunshine", "Sunshine-Windows-AMD64-installer.msi", ["Sunshine-Windows-ARM64-installer.msi", "Sunshine-Windows-AMD64-lite.zip"] },
        { "WinMerge", "winmerge-2.16.60.2-x64-exe.zip", ["winmerge-2.16.60.2-exe.zip"] },
    };

    private readonly InstallRig rig;
    private readonly AppList list;
    private readonly HashSet<string> onDisk = [];
    private readonly List<AppEntry> lookups = [];
    private ReleaseInfo? latest;
    private Exception? lookupFails;

    public GetAppsTests()
    {
        rig = new InstallRig(new FakeHttp()
            .On(Base + "kite-abc123-win64.zip", _ => Zip("other.exe", "Kite-QT.exe", "kite.exe"))
            .On(Base + "boat-1.5.zip", _ => Zip("boat.exe"))
            .On(Base + "oar-1.5.exe", _ => new(HttpStatusCode.OK) { Content = new ByteArrayContent([.. "MZ"u8]) }));
        rig.Dir.Write("apps.json", "[]");
        list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
    }

    public void Dispose() => rig.Dispose();

    private static HttpResponseMessage Zip(params string[] files)
    {
        using var ms = new MemoryStream();
        using (var zip = new ZipArchive(ms, ZipArchiveMode.Create, leaveOpen: true))
        {
            foreach (string f in files)
            {
                using Stream s = zip.CreateEntry(f).Open();
                s.WriteByte(1);
            }
        }

        return new(HttpStatusCode.OK) { Content = new ByteArrayContent(ms.ToArray()) };
    }

    private static ReleaseInfo Release(string tag, params string[] files) => new() { Tag = tag, Date = new DateTime(2027, 1, 1, 12, 0, 0, DateTimeKind.Utc), Assets = [.. files.Select(f => new ReleaseAsset(f, Base + f))] };

    private GetApps Get(bool sevenZip = true) => new(Catalog.Parse(Made), Add, rig.Log, () => sevenZip, onDisk.Contains);

    private AddApp Add(ILog log)
    {
        InstallContext ctx = Logging(log);
        return new AddApp(ctx, new Updater(ctx, list), list, rig.Dir.File("Apps"), (e, _) =>
        {
            lookups.Add(e);
            return lookupFails is null ? Task.FromResult(latest) : throw lookupFails;
        });
    }

    // ---- apps that are in the list but not on this PC (X-54) ----

    private AppEntry Listed(string json)
    {
        var e = new AppEntry((JsonObject)JsonNode.Parse(json)!);
        list.Add(e);
        list.Save();
        return e;
    }

    private GetApps Missing(params AppEntry[] apps) => GetApps.ForMissing(apps, Catalog.Parse(Made), Add, rig.Log, () => true);

    [Fact]
    public async Task A_missing_app_is_installed_into_its_own_entry()
    {
        AppEntry other = Listed("""{ "name": "Other", "exe": "C:\\o.exe", "source": "manual" }""");
        AppEntry kite = Listed("""{ "name": "My kite", "exe": "C:\\gone\\kite.exe", "source": "github", "repo": "O/Kite", "update": ["emudeck", "page"], "tags": ["Fun"], "future": 1 }""");
        GetApps get = Missing(kite);
        Assert.Equal("My kite:Ready", Show(get));
        latest = Release("v1", "kite-abc123-win64.zip", "kite-abc123-linux.zip");
        rig.Probe.Set(Path.Combine(rig.Dir.File("Apps"), "My kite", "Kite-QT.exe"), "");
        GetResult r = await get.InstallAsync(get.Apps[0]);
        Assert.Same(kite, r.Added);

        AppEntry[] saved = [.. AppList.Load(list.FilePath, rig.Log).Entries];
        Assert.Equal(["Other", "My kite"], saved.Select(e => e.Name));
        Assert.Equal(other.Json.ToJsonString(), saved[0].Json.ToJsonString());
        Assert.True(File.Exists(saved[1].Exe), saved[1].Exe);
        Assert.Equal("Kite-QT.exe", Path.GetFileName(saved[1].Exe));
        Assert.Equal("v1", (string?)saved[1].Json["installedRelease"]!["tag"]); // X-71
        Assert.Equal(["zip", "page", "Fun"], [.. saved[1].Update, .. saved[1].Tags]);
        Assert.Equal(("O/Kite", 1), (saved[1].Repo, (int)saved[1].Json["future"]!));
    }

    [Fact]
    public async Task An_unknown_missing_app_gets_the_file_its_entry_names()
    {
        AppEntry e = Listed("""{ "name": "Raft", "exe": "C:\\gone\\boat.exe", "source": "github", "repo": "x/raft", "asset": "^boat-.+\\.zip$", "update": ["zip", "page"] }""");
        GetApps get = Missing(e);
        latest = Release("v1.5", "boat-1.5.zip", "boat-src.tar.gz");
        Assert.NotNull((await get.InstallAsync(get.Apps[0])).Added);
        Assert.True(File.Exists(e.Exe), e.Exe);

        string before = e.Json.ToJsonString();
        latest = Release("v2", "raft-a.zip", "raft-b.zip");
        GetResult r = await get.InstallAsync(get.Apps[0]);
        Assert.Null(r.Added);
        Assert.Contains("Open release page", r.Problem, StringComparison.Ordinal);
        Assert.Equal(before, e.Json.ToJsonString());
    }

    [Theory]
    [InlineData("replace")]
    [InlineData("download")]
    public async Task A_missing_single_exe_keeps_the_way_it_updates(string method)
    {
        AppEntry e = Listed($$"""{ "name": "Oar", "exe": "C:\\gone\\oar-1.4.exe", "source": "github", "repo": "x/oar", "asset": "^oar-.+\\.exe$", "update": ["{{method}}", "page"], "renameFile": true }""");
        latest = Release("v1.5", "oar-1.5.exe");
        GetApps get = Missing(e);
        Assert.NotNull((await get.InstallAsync(get.Apps[0])).Added);
        Assert.Equal("oar-1.5.exe", Path.GetFileName(e.Exe));
        Assert.Equal([method, "page"], e.Update);
        Assert.True(e.RenameFile);
    }

    [Fact]
    public void Missing_apps_without_files_open_their_page()
    {
        GetApps get = Missing(
            new AppEntry { Name = "Site", Source = "manual", Url = "https://site.example/", Update = ["page"] },
            new AppEntry { Name = "Game", Source = "itch", Url = "https://a.itch.io/game", Update = ["page"] },
            new AppEntry { Name = "Only page", Source = "github", Repo = "x/y", Update = ["page"] },
            new AppEntry { Name = "Set", Source = "github", Repo = "x/z", Asset = @"^set\.exe$", Update = ["installer", "page"] });
        Assert.Equal("Set:Ready, Game:Page, Only page:Page, Site:Page", Show(get));
        Assert.Equal(["https://github.com/x/z/releases", "https://a.itch.io/game", "https://github.com/x/y/releases", "https://site.example/"], get.Rows().Select(r => r.App.Page));
        Assert.True(get.Rows()[0].App.IsSetup);
    }

    [Fact]
    public void Seven_zip_is_offered_when_a_missing_app_needs_it()
    {
        var anvil = new AppEntry { Name = "Anvil", Source = "github", Repo = "o/anvil" };
        GetApps without = GetApps.ForMissing([anvil], Catalog.LoadBuiltIn().Concat(Catalog.Parse(Made)), Add, rig.Log, () => false, _ => false);
        Assert.Equal(["7-Zip", "Anvil"], without.Apps.Select(a => a.Name).Order());
        Assert.True(without.Rows().Single(r => r.App.Name == "Anvil").NeedsSevenZip);
        Assert.Single(Missing(anvil).Apps);
    }

    private InstallContext Logging(ILog log) => new()
    {
        Http = rig.Client,
        Log = log,
        Prompts = rig.Prompts,
        Shell = rig.Shell,
        Mark = rig.Mark,
        Progress = rig.Progress,
        DownloadDir = rig.Ctx.DownloadDir,
        EmuDeckExe = rig.Ctx.EmuDeckExe,
        EmuDeckData = rig.Ctx.EmuDeckData,
        TempDir = rig.Ctx.TempDir,
        Delay = (_, _) => Task.CompletedTask,
    };

    private static KnownApp App(GetApps get, string name) => get.Apps.Single(a => a.Name == name);

    private static string Show(GetApps get) => string.Join(", ", get.Rows().Select(r => $"{r.App.Name}:{r.State}"));

    // ---- the built-in list ----

    [Fact]
    public void Every_known_app_says_how_it_is_installed()
    {
        foreach (JsonObject json in Catalog.LoadBuiltIn())
        {
            KnownApp? a = KnownApp.From(json);
            if (a is null)
            {
                Assert.True(json.ContainsKey("installed")); // only Scan uses these
                continue;
            }

            Assert.NotEmpty(a.About);
            Assert.True(Links.IsHttps(a.Page), a.Name);
            Assert.True(a.How is "zip" or "7z" or "setup" or "installer" or "page", a.Name);
            if (a.How is "zip" or "7z")
            {
                Assert.EndsWith(@"\." + a.How + "$", a.Asset, StringComparison.Ordinal);
            }
        }
    }

    [Theory]
    [MemberData(nameof(RealFiles))]
    public void Pattern_matches_only_the_file_to_install(string name, string file, string[] others)
    {
        KnownApp a = Catalog.LoadBuiltIn().Select(KnownApp.From).Single(x => x?.Name == name)!;
        Assert.Equal([file], others.Append(file).Where(f => Regex.IsMatch(f, a.Asset, RegexOptions.IgnoreCase)));
        Assert.EndsWith(a.IsSetup ? Path.GetExtension(a.Asset.TrimEnd('$')) : "." + a.How, file, StringComparison.Ordinal);
        if (a.IsSetup)
        {
            Assert.True(Path.GetExtension(file) is ".exe" or ".msi", name);
            Assert.All(a.Exe, e => Assert.StartsWith("%", e, StringComparison.Ordinal)); // where its setup puts it
        }
    }

    [Fact]
    public void Every_app_that_installs_has_a_checked_file()
    {
        // ScummVM's file isn't on its release: "downloadUrl" makes it, and the pattern has to fit that
        KnownApp[] apps = [.. Catalog.LoadBuiltIn().Select(KnownApp.From).OfType<KnownApp>().Where(a => a.How is "zip" or "7z" or "setup")];
        KnownApp made = Assert.Single(apps, a => a.Source.DownloadUrl.Length > 0);
        Assert.Matches(made.Asset, AssetPicker.FromTemplate(made.Source.DownloadUrl, "v2026.4.0").Name);
        Assert.Equal(apps.Where(a => a != made).Select(a => a.Name).Order(), RealFiles.Select(r => (string)r[0]).Order());
    }

    // ---- the rows ----

    [Fact]
    public void Rows_put_what_can_be_installed_first()
    {
        Assert.Equal("Anvil:Ready, Boat:Ready, Kite:Ready, Drum:Page", Show(Get()));
        GetApps without = Get(sevenZip: false);
        Assert.Equal("Boat:Ready, Kite:Ready, Anvil:Page, Drum:Page", Show(without));
        Assert.Contains("7-Zip", without.Rows()[2].Note, StringComparison.Ordinal);
        Assert.Equal("https://github.com/o/anvil/releases", without.Rows()[2].App.Page);
        Assert.Equal("https://drum.example/", without.Rows()[3].App.Page);
    }

    [Fact]
    public void Rows_show_what_is_here_already()
    {
        list.Add(new AppEntry { Name = "My boat", Source = "github", Repo = "O/Boat", Exe = "x" });
        list.Add(new AppEntry { Name = "drum", Source = "manual", Exe = "y" });
        onDisk.Add(@"C:\Anvil\anvil.exe");
        Assert.Equal("Kite:Ready, Anvil:OnThisPc, Boat:Listed, Drum:Listed", Show(Get()));
    }

    [Theory]
    [InlineData("", 4)]
    [InlineData(null, 4)]
    [InlineData("KITE", 1)]
    [InlineData(" high  flies ", 1)]
    [InlineData("kite floats", 0)]
    public void Search_looks_at_name_and_description(string? text, int found) =>
        Assert.Equal(found, Get().Apps.Count(a => GetApps.Matches(a, text)));

    // ---- installing ----

    [Fact]
    public async Task Install_unpacks_and_saves_the_entry()
    {
        latest = Release("build-717274790b", "kite-abc123-win64.zip", "kite-abc123-linux.zip");
        rig.Probe.Set(Path.Combine(rig.Dir.File("Apps"), "Kite", "Kite-QT.exe"), "");
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Kite"));
        Assert.Equal("", r.Problem);
        AppEntry e = Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);
        Assert.Equal("Kite", e.Name);
        Assert.Equal(Path.Combine(rig.Dir.File("Apps"), "Kite", "Kite-QT.exe"), e.Exe); // the known name wins, without a question
        Assert.Equal(["zip", "page"], e.Update);
        Assert.Equal(@"^kite-\w+-win64\.zip$", e.Asset); // the checked pattern, so the next build is found too
        Assert.Equal("latest", e.Tag);
        Assert.Equal(30, e.GraceDays);
        Assert.Equal("build-717274790b", (string?)e.Json["installedRelease"]!["tag"]); // X-71
        Assert.False(e.Json.ContainsKey("get") || e.Json.ContainsKey("emudeckFn"));
        Assert.Equal("latest", Assert.Single(lookups).Tag);
        Assert.Empty(rig.Prompts.Asked);
        Assert.Equal(GetState.Listed, get.Rows().Single(x => x.App.Name == "Kite").State);
    }

    [Fact]
    public async Task Install_from_a_download_link_outside_the_release()
    {
        latest = Release("v1.5");
        GetApps get = Get();
        AppEntry e = (await get.InstallAsync(App(get, "Boat"))).Added!;
        Assert.True(File.Exists(e.Exe));
        Assert.True(e.Prerelease && lookups[0].Prerelease);
        Assert.Equal("https://dl.example/rel/boat-{version}.zip", e.DownloadUrl);
    }

    [Theory]
    [InlineData("kite-abc123-win32.zip")]
    [InlineData("kite-a-win64.zip", "kite-b-win64.zip")]
    [InlineData]
    public async Task Install_never_guesses_a_file(params string[] files)
    {
        latest = Release("v2", files);
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Kite"));
        Assert.Null(r.Added);
        Assert.Contains("(v2) doesn't have the file", r.Problem, StringComparison.Ordinal);
        Assert.Empty(rig.Http.Requests);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task Failures_are_told_and_add_nothing()
    {
        GetApps get = Get();
        Assert.Contains("no release was found", (await get.InstallAsync(App(get, "Kite"))).Problem, StringComparison.Ordinal);

        latest = Release("v2", "kite-gone-win64.zip"); // the download itself fails
        GetResult r = await get.InstallAsync(App(get, "Kite"));
        Assert.Null(r.Added);
        Assert.NotEmpty(r.Problem);
        Assert.Empty(list.Entries);
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Kite")));
    }

    [Fact]
    public async Task A_failure_keeps_its_own_reason_when_the_next_app_works()
    {
        GetApps get = Get();
        latest = new ReleaseInfo { Tag = "v2", Assets = [new ReleaseAsset("kite-abc123-win64.zip", Base + "kite-abc123-win64.zip", "sha256:" + new string('0', 64))] };
        GetResult bad = await get.InstallAsync(App(get, "Kite"));
        latest = Release("v1.5");
        GetResult good = await get.InstallAsync(App(get, "Boat"));

        Assert.Null(bad.Added);
        Assert.StartsWith("SHA-256 does NOT match", bad.Problem, StringComparison.Ordinal);
        Assert.Equal("", good.Problem);
        Assert.Equal("Boat", Assert.Single(list.Entries).Name);
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Kite")));
        Assert.False(File.Exists(Path.Combine(rig.Ctx.DownloadDir, "kite-abc123-win64.zip")));
    }

    [Fact]
    public async Task Saying_no_to_a_folder_in_use_is_not_a_failure()
    {
        rig.Dir.Write("Apps/Boat/mine.txt", "x");
        latest = Release("v1.5");
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Boat")); // the fake answers No
        Assert.Null(r.Added);
        Assert.Equal("", r.Problem);
        Assert.Single(rig.Prompts.Asked);
    }

    [Fact]
    public async Task A_missing_release_does_not_point_to_Edit()
    {
        lookupFails = new LookupException("404", HttpStatusCode.NotFound, "", unreachable: false);
        GetApps get = Get();
        Assert.Equal("Could not read the releases: there is no release at that link (404).", (await get.InstallAsync(App(get, "Kite"))).Problem);
    }

    [Fact]
    public async Task Cancel_in_the_middle_of_a_download_leaves_nothing()
    {
        latest = Release("v1.5");
        GetApps get = Get();
        using var cancel = new CancellationTokenSource();
        int seen = 0;
        rig.Progress.OnSeen = what =>
        {
            if (what.Contains(" of ", StringComparison.Ordinal))
            {
                seen++;
                cancel.Cancel();
            }
        };
        GetResult r = await get.InstallAsync(App(get, "Boat"), cancel: cancel.Token);
        Assert.True(seen > 0); // the download had started
        Assert.Null(r.Added);
        Assert.Equal("", r.Problem);
        Assert.Empty(list.Entries);
        Assert.False(Directory.Exists(rig.Dir.File("Apps/Boat")));
        Assert.Empty(Directory.GetFiles(rig.Ctx.DownloadDir));
    }

    [Fact]
    public async Task Cancel_is_not_a_failure()
    {
        latest = Release("v2", "kite-abc123-win64.zip");
        GetApps get = Get();
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();
        GetResult r = await get.InstallAsync(App(get, "Kite"), cancel: cancel.Token);
        Assert.Null(r.Added);
        Assert.Equal("", r.Problem);
        Assert.Empty(list.Entries);
    }
}
