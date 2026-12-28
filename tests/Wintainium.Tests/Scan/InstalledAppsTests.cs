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

namespace Wintainium.Tests.Scan;

/// <summary>Scan reads what Windows lists as installed, and offers only links the apps recorded themselves (X-39).</summary>
public sealed class InstalledAppsTests : IDisposable
{
    /// <summary>The setup files of the known apps that aren't emulators, looked up 2026-12-27.</summary>
    public static readonly TheoryData<string, string, string[]> RealSetups = new()
    {
        { "Notepad++", "npp.8.9.9.1.Installer.x64.exe", ["npp.8.9.9.1.Installer.exe", "npp.8.9.9.1.Installer.arm64.exe", "npp.8.9.9.1.Installer.x64.exe.sig"] },
        { "7-Zip", "7z2606-x64.exe", ["7z2606.exe", "7z2606-arm64.exe", "7z2606-x64.msi"] },
        { "OBS Studio", "OBS-Studio-33.0.3-Windows-x64-Installer.exe", ["OBS-Studio-33.0.3-Windows-arm64-Installer.exe", "OBS-Studio-33.0.3-Windows-x64.zip"] },
        { "ShareX", "ShareX-22.5.0-setup-x64.exe", ["ShareX-22.5.0-setup-arm64.exe", "ShareX-22.5.0-portable-x64.zip"] },
        { "Audacity", "audacity-win-4.0.2-x86_64.msi", ["audacity-win-4.0.2-arm64.msi", "audacity-win-4.0.2-x86_64.7z"] },
        { "HandBrake", "HandBrake-1.10.2-x86_64-Win_GUI.exe", ["HandBrake-1.10.2-arm64-Win_GUI.exe", "HandBrake-1.10.2-x86_64-Win_GUI.zip", "HandBrake-1.10.2-x86_64-Win_GUI.exe.sig"] },
        { "KeePassXC", "KeePassXC-2.8.0-x64.msi", ["KeePassXC-2.8.0-x64.zip"] },
        { "WinMerge", "WinMerge-2.16.60.2-x64-Setup.exe", ["WinMerge-2.16.60.2-Setup.exe", "WinMerge-2.16.60.2-x64-PerUser-Setup.exe"] },
        { "Git", "Git-2.56.1.2-64-bit.exe", ["PortableGit-2.56.1.2-64-bit.7z.exe", "Git-2.56.1.2-arm64.exe"] },
        { "Joplin", "Joplin-Setup-3.7.22.exe", ["JoplinPortable.exe"] },
        { "LocalSend", "LocalSend-1.19.1-windows-x86-64.exe", ["LocalSend-1.19.1-windows-x86-64.zip"] },
        { "Prism Launcher", "PrismLauncher-Windows-MSVC-Setup-12.0.0.exe", ["PrismLauncher-Windows-MSVC-arm64-Setup-12.0.0.exe", "PrismLauncher-Windows-MinGW-w64-Setup-12.0.0.exe"] },
    };

    private readonly TempDir dir = new();

    public void Dispose() => dir.Dispose();

    private InstalledProgram App(string name, string exe = "", string links = "", string publisher = "", string version = "1.0", string key = "", bool part = false) =>
        new(@"LocalMachine\Registry64\" + (key.Length > 0 ? key : name), name, exe.Length > 0 ? $"\"{dir.Write(exe, "x")}\",0" : "", "", "s")
        {
            IsApp = true, Version = version, Publisher = publisher, Links = links, IsPart = part,
        };

    private ScanResult Scan(IReadOnlyList<InstalledProgram> installed, string catalog = "[]", string[]? tracked = null, string[]? ignore = null) => new PcScanner(new ScanOptions
    {
        Installed = installed,
        Catalog = Catalog.Parse(catalog),
        Tracked = [.. (tracked ?? []).Select(t => new AppEntry(JsonNode.Parse(t)!.AsObject()))],
        ScanIgnore = ignore ?? [],
        AppRoots = [dir.File("Apps")],
        DownloadRoots = [dir.File("Downloads")],
        DownloadsFolder = dir.File("Downloads"),
        Marks = marks,
    }).Run();

    private readonly FakeMark marks = new();

    [Theory]
    [InlineData("7-Zip 26.06 (x64)", "7-Zip")]
    [InlineData("Notepad++ (64-bit x64)", "Notepad++")]
    [InlineData("Audacity 3.7.9", "Audacity")]
    [InlineData("Kite version 2.1.0", "Kite")]
    [InlineData("Boat 1.2.3 (64-bit)", "Boat")]
    [InlineData("Area 51", "Area 51")]
    [InlineData("Kite (Preview)", "Kite (Preview)")]
    [InlineData("1.2.3", "1.2.3")]
    public void Names_lose_their_version(string listed, string name) => Assert.Equal(name, InstalledApps.PlainName(listed));

    [Theory]
    [InlineData("https://github.com/o/kite", "github.com|o/kite", "")]
    [InlineData("http://www.github.com/o/kite.git", "github.com|o/kite", "")]
    [InlineData("https://kite.example/\nhttps://github.com/o/kite/issues", "github.com|o/kite", "")]
    [InlineData("https://gitlab.com/grp/sub/kite/-/releases", "gitlab.com|grp/sub/kite", "")]
    [InlineData("https://dev.itch.io/game", "itch.io|", "")]
    [InlineData("http://kite.example/help", "", "https://kite.example/help")]
    [InlineData("https://user:pw@kite.example/", "", "https://kite.example/")]
    [InlineData("https://github.com/sponsors/kite", "", "https://github.com/sponsors/kite")]
    [InlineData("https://github.com/kite", "", "https://github.com/kite")]
    [InlineData("https://sourceforge.net/projects/kite", "", "https://sourceforge.net/projects/kite")]
    [InlineData("file:///C:/kite.html\njavascript:alert(1)\nmailto:a@b.example\n\\\\server\\share", "", "")]
    public void Links_an_app_recorded(string links, string source, string page)
    {
        (RepoInfo? r, string p) = InstalledApps.LinkOf(links);
        Assert.Equal((source, page), (r is null ? "" : $"{r.Site}|{r.Repo}", p));
    }

    [Fact]
    public void Each_app_gets_the_row_its_link_allows_and_nothing_is_ticked()
    {
        ScanResult res = Scan(
        [
            App("Kite 2.1 (x64)", "P/Kite/kite.exe", "https://github.com/o/kite", version: "2.1"),
            App("Boat", "P/Boat/boat.exe", "http://boat.example/"),
            App("Drum", "P/Drum/drum.exe"),
        ]);
        Assert.All(res.Candidates, c => Assert.False(c.Selected));
        Assert.Equal(["Kite:Linked:https://github.com/o/kite", "Boat:Website:https://boat.example/", "Drum:Unknown:"], res.Candidates.Select(c => $"{c.Name}:{c.Kind}:{c.Link}"));
        Assert.Equal(("2.1", dir.File("P/Kite/kite.exe"), "Link found in the app"), (res.Candidates[0].Version, res.Candidates[0].Exe, res.Candidates[0].From));
    }

    [Fact]
    public void Clutter_is_counted_or_skipped()
    {
        ScanResult res = Scan(
        [
            App("Office", publisher: "Microsoft Corporation"),
            App("Some Game", key: "Steam App 42"),
            App("Fast Graphics Driver 5.1"),
            App("Kite Core", part: true),
            App("Tool", "P/Tool/tool.exe", "https://github.com/microsoft/tool", "Microsoft Corporation"),
            App("Wintainium", "P/W/Wintainium.exe"),
        ]);
        Assert.Equal(["Tool"], res.Candidates.Select(c => c.Name));
        Assert.Equal(3, res.LeftOut);
    }

    [Fact]
    public void Tracked_hidden_and_repeated_apps_are_left_out()
    {
        InstalledProgram kite = App("Kite", "P/Kite/kite.exe", "https://github.com/o/kite");
        InstalledProgram boat = App("Boat", "P/Boat/boat.exe");
        Assert.Equal(["Kite", "Boat"], Scan([kite, kite with { Key = "other" }, boat]).Candidates.Select(c => c.Name));
        Assert.Empty(Scan([kite, boat], tracked: ["""{ "name": "x", "repo": "O/Kite" }""", """{ "name": "BOAT" }"""]).Candidates);
        ScanResult hidden = Scan([kite], ignore: ["o/kite"]);
        Assert.Empty(hidden.Candidates);
        Assert.Equal(1, hidden.Hidden);
    }

    [Fact]
    public void A_known_app_is_found_wherever_it_was_installed()
    {
        const string Known = """[{ "name": "Kite", "exe": ["%ProgramFiles%\\Nowhere\\kite.exe"], "installed": ["Kite"], "source": "github", "repo": "o/kite", "update": ["installer", "page"], "asset": "^kite$" }]""";
        ScanCandidate c = Assert.Single(Scan([App("Kite 2.1", "Elsewhere/kite.exe", "https://github.com/other/fork")], Known).Candidates);
        Assert.Equal((CandidateKind.Known, true, "o/kite", dir.File("Elsewhere/kite.exe")), (c.Kind, c.Selected, c.Def.GetString("repo"), c.Def.GetString("exe")));
        Assert.Null(c.Def.GetField("installed"));
        // another program with that name isn't it
        Assert.Equal(CandidateKind.Unknown, Assert.Single(Scan([App("Kite", "Else/other.exe")], Known).Candidates).Kind);
    }

    [Fact]
    public void A_recognized_app_is_not_listed_twice()
    {
        const string Known = """[{ "name": "Kite", "exe": ["{EmulationPath}/kite.exe"], "installed": ["Kite"], "source": "github", "repo": "o/kite", "update": ["page"] }]""";
        string known = Known.Replace("{EmulationPath}", dir.File("P/Kite").Replace('\\', '/'), StringComparison.Ordinal);
        dir.Write("P/Kite/kite.exe", "x");
        // its entry only names an icon, so nothing says where the program is
        ScanCandidate c = Assert.Single(Scan([App("Kite", links: "https://kite.example/")], known).Candidates);
        Assert.Equal(CandidateKind.Known, c.Kind);
        // a copy somewhere else is another one, and so is an app with another name
        Assert.Equal(["Kite", "Kite", "Kite LFS"], Scan([App("Kite", "Else/kite.exe"), App("Kite LFS")], known).Candidates.Select(x => x.Name));
    }

    [Fact]
    public void Two_apps_that_share_a_page_or_a_name_both_get_a_row()
    {
        InstalledProgram[] apps =
        [
            App("Kite", "P/Kite/kite.exe", "https://github.com/o/kite"),
            App("Kite Studio", "P/Studio/studio.exe", "https://github.com/o/kite"),
            App("Boat", "P/Boat/boat.exe"),
            App("Boat", "Q/Boat/boat.exe", key: "other"),
            App("Boat", key: "no program"),
        ];
        ScanCandidate[] all = [.. Scan(apps).Candidates];
        Assert.Equal(["Kite", "Kite Studio", "Boat", "Boat"], all.Select(c => c.Name));
        Assert.Equal(4, all.Select(c => c.Key).Distinct().Count());
        Assert.Equal("o/kite", all[0].Key);
        // each is hidden on its own
        ScanResult hidden = Scan(apps, ignore: [all[0].Key, all[3].Key]);
        Assert.Equal((2, all[1].Key + all[2].Key), (hidden.Hidden, string.Concat(hidden.Candidates.Select(c => c.Key))));
    }

    [Fact]
    public void Microsoft_apps_that_are_known_stay_in()
    {
        string known = """[{ "name": "PowerToys", "exe": ["%ProgramFiles%\\Nowhere\\PowerToys.exe"], "installed": INSTALLED, "source": "github", "repo": "microsoft/PowerToys", "update": ["page"] }]"""
            .Replace("INSTALLED", Catalog.LoadBuiltIn().Single(k => k.GetString("name") == "PowerToys").GetField("installed")!.ToJsonString(), StringComparison.Ordinal);
        ScanCandidate c = Assert.Single(Scan([App("PowerToys (Preview) x64", "D/PowerToys.exe", publisher: "Microsoft Corporation")], known).Candidates);
        Assert.Equal((CandidateKind.Known, dir.File("D/PowerToys.exe")), (c.Kind, c.Exe));
    }

    [Fact]
    public void A_version_without_a_number_is_unknown() =>
        Assert.Equal(["", "2.1"], Scan([App("Boat", version: "%version%"), App("Kite", version: " 2.1 ")]).Candidates.Select(c => c.Version));

    [Fact]
    public void A_download_is_joined_with_the_app_it_installed()
    {
        marks.Mark(dir.Write("Downloads/kite-setup-2.1.exe", "x"), "https://github.com/o/kite/releases/download/v2.1/kite-setup-2.1.exe");
        ScanCandidate c = Assert.Single(Scan([App("Kite", "P/Kite/kite.exe", "https://kite.example/")]).Candidates);
        Assert.Equal((CandidateKind.Linked, "https://github.com/o/kite", "You downloaded kite-setup-2.1.exe from this page", false), (c.Kind, c.Link, c.From, c.Selected));
    }

    [Fact]
    public void The_program_comes_from_the_shortcut_when_the_entry_names_none()
    {
        string exe = dir.Write("P/Kite/app.exe", "x");
        var shortcut = new InstalledProgram("k.lnk", "Kite", exe, "", "s");
        Assert.Equal(exe, Assert.Single(Scan([App("Kite 2.1"), shortcut]).Candidates).Exe);
        Assert.Equal("", Assert.Single(Scan([App("Kite 2.1"), shortcut with { Name = "Kite help" }]).Candidates).Exe);
    }

    [Theory]
    [MemberData(nameof(RealSetups))]
    public void Known_setups_match_only_the_right_file(string name, string file, string[] others)
    {
        string asset = Catalog.LoadBuiltIn().Single(k => k.GetString("name") == name).GetString("asset");
        Assert.Equal([file], others.Append(file).Where(f => Regex.IsMatch(f, asset, RegexOptions.IgnoreCase)));
    }

    // ---- using a link ----

    private static Func<AppEntry, CancellationToken, Task<ReleaseInfo?>> Releases(params string[] files) => (_, _) =>
        Task.FromResult<ReleaseInfo?>(new ReleaseInfo { Tag = "v2.2.0", Assets = [.. files.Select(f => new ReleaseAsset(f, "https://dl.example/" + f))] });

    private static ScanPick Pick(CandidateKind kind, string link = "", string exe = @"C:\P\kite.exe") =>
        new(new ScanCandidate(kind, "Kite", "", exe, [], false, "", "k") { Link = link, HasSetup = true });

    [Fact]
    public async Task An_accepted_link_makes_the_entry()
    {
        ScanPick p = Pick(CandidateKind.Linked, "https://github.com/o/kite");
        Assert.True(p.NeedsLink);
        p.Use(await ScanLinks.CheckAsync(p.Candidate.Link, Releases("kite-2.2.0-setup.exe", "kite-2.2.0.zip")));
        Assert.False(p.NeedsLink);
        var e = new AppEntry(p.Def);
        Assert.Equal(("Kite", "github", "o/kite", @"C:\P\kite.exe", "installer,page"), (e.Name, e.Source, e.Repo, e.Exe, string.Join(',', e.Update)));
        Assert.Matches(e.Asset, "kite-3.0-setup.exe");
        Assert.Equal("Updates will be checked at o/kite. Latest release: v2.2.0", ScanPicker.LinkResult(p.Link!));
    }

    [Fact]
    public async Task Without_one_clear_setup_the_file_is_asked_about_later()
    {
        ScanPick p = Pick(CandidateKind.Unknown, exe: "");
        p.Use(await ScanLinks.CheckAsync("o/kite", Releases("kite-setup.exe", "kite.msi")));
        Assert.True(p.NeedsLocate);
        p.Locate(@"D:\kite.exe");
        var e = new AppEntry(p.Def);
        Assert.Equal((@"D:\kite.exe", "download,page", ""), (e.Exe, string.Join(',', e.Update), e.Asset));
    }

    [Theory]
    [InlineData("kite-arm64-setup.exe", "download")] // the zip next to it is for x64
    [InlineData("kite-x64-setup.exe", "installer")]
    [InlineData("kite-win32-setup.exe", "installer")]
    [InlineData("kite-setup.exe", "installer")]
    public async Task A_setup_for_another_kind_of_pc_is_not_used(string setup, string method)
    {
        LinkCheck c = await ScanLinks.CheckAsync("o/kite", Releases(setup, "kite-x64.zip"));
        Assert.Equal(method, ScanLinks.Entry(c, "Kite", "k.exe", true, System.Runtime.InteropServices.Architecture.X64).Update[0]);
        Assert.Equal("installer", ScanLinks.Entry(c, "Kite", "k.exe", true, System.Runtime.InteropServices.Architecture.Arm64).Update[0]);
    }

    [Theory]
    [InlineData("o/kite", "https://github.com/o/kite")]
    [InlineData("github.com/o/kite", "https://github.com/o/kite")]
    [InlineData("http://github.com/o/kite?tab=readme-ov-file", "https://github.com/o/kite")]
    [InlineData("https://gitlab.com/grp/sub/kite", "https://gitlab.com/grp/sub/kite")]
    [InlineData("https://codeberg.org/o/kite/releases", "https://codeberg.org/o/kite")]
    [InlineData("https://dev.itch.io/kite", "https://dev.itch.io/kite")]
    public async Task The_accepted_page_is_an_https_address(string typed, string page) =>
        Assert.Equal(page, (await ScanLinks.CheckAsync(typed, Releases("kite.zip"))).Page);

    [Fact]
    public async Task Any_failure_is_explained_and_only_a_cancel_throws()
    {
        LinkCheck c = await ScanLinks.CheckAsync("o/kite", (_, _) => throw new FormatException("odd answer"));
        Assert.Equal(("", false), (c.Page, c.Problem.Length == 0));
        using var stop = new CancellationTokenSource();
        await stop.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ScanLinks.CheckAsync("o/kite", (_, t) => Task.FromCanceled<ReleaseInfo?>(t), stop.Token));
    }

    [Fact]
    public async Task A_website_is_added_as_cant_track()
    {
        ScanPick p = Pick(CandidateKind.Website, "https://kite.example/");
        Assert.True(p.CantTrack && !p.NeedsLink && !p.Checked);
        var e = new AppEntry(p.Def);
        Assert.Equal(("manual", "https://kite.example/", "page"), (e.Source, e.Url, string.Join(',', e.Update)));

        // the same for one that was pasted, also when it looks like a project
        foreach (string link in new[] { "https://kite.example/", "https://kite.example/downloads/windows" })
        {
            p = Pick(CandidateKind.Unknown);
            p.Use(await ScanLinks.CheckAsync(link, (_, _) => throw new LookupException("no", HttpStatusCode.NotFound, "", false)));
            Assert.True(p.CantTrack);
            Assert.Equal(link, new AppEntry(p.Def).Url);
        }
    }

    [Fact]
    public async Task Links_that_cant_be_used_say_why()
    {
        int asked = 0;
        Task<ReleaseInfo?> None(AppEntry e, CancellationToken c)
        {
            asked++;
            throw new LookupException("404", HttpStatusCode.NotFound, "", false);
        }

        Assert.Equal(ScanLinks.NotALink, (await ScanLinks.CheckAsync("kite", None)).Problem);
        Assert.Equal(ScanLinks.NotALink, (await ScanLinks.CheckAsync("http://kite.example/a/b", None)).Problem);
        Assert.Equal(0, asked);
        Assert.Equal("That page has no releases to follow.", (await ScanLinks.CheckAsync("https://github.com/o/kite", None)).Problem);
        Assert.Equal(2, asked); // stable, then pre-releases
        LinkCheck offline = await ScanLinks.CheckAsync("https://github.com/o/kite", (_, _) => throw new HttpRequestException("offline"));
        Assert.StartsWith("Could not read the releases: ", offline.Problem, StringComparison.Ordinal);
        Assert.Throws<ArgumentException>(() => Pick(CandidateKind.Linked).Use(offline));
    }

    [Fact]
    public async Task An_itch_page_is_asked_for_its_version_first()
    {
        const string Page = "https://dev.itch.io/kite";
        LinkCheck ok = await ScanLinks.CheckAsync(Page, (e, _) => Task.FromResult<ReleaseInfo?>(new ReleaseInfo { Tag = "1.4", Page = e.Url }));
        Assert.Equal($"Updates will be checked at {Page}. Latest release: 1.4", ScanPicker.LinkResult(ok));
        Assert.Equal(("itch", Page), (ScanLinks.Entry(ok, "Kite", "k.exe", true).Source, ScanLinks.Entry(ok, "Kite", "k.exe", true).Url));

        // through the real lookup: itch.io knows none of the usual Windows names
        var http = new FakeHttp();
        foreach (string address in ItchVersion.Addresses(Page))
        {
            http.OnJson(address, """{"errors":["invalid channel"]}""");
        }

        using HttpClient client = http.Client();
        LinkCheck none = await ScanLinks.CheckAsync(Page, async (e, c) => await new ReleaseSources(client).GetLatestAsync(e, c));
        Assert.Equal(ScanPicker.NoItchVersionNote, ScanPicker.LinkResult(none));
        Assert.Equal(("manual", Page), (ScanLinks.Entry(none, "Kite", "k.exe", true).Source, ScanLinks.Entry(none, "Kite", "k.exe", true).Url));

        var deleted = new FakeHttp();
        foreach (string address in ItchVersion.Addresses(Page))
        {
            deleted.OnJson(address, """{"errors":["invalid game"]}""");
        }

        using HttpClient gone = deleted.Client();
        Assert.Equal("That page has no releases to follow.", (await ScanLinks.CheckAsync(Page, async (e, c) => await new ReleaseSources(gone).GetLatestAsync(e, c))).Problem);

        LinkCheck busy = await ScanLinks.CheckAsync(Page, (_, _) => throw new LookupException("busy", HttpStatusCode.Forbidden, "", false));
        Assert.StartsWith("Could not read the releases: ", busy.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_page_that_cant_be_reached_is_not_taken_for_a_website()
    {
        foreach (string link in new[] { "https://codeberg.org/o/kite", "https://kite.example/a/b" })
        {
            LinkCheck c = await ScanLinks.CheckAsync(link, (_, _) => throw new LookupException("offline", null, "", unreachable: true));
            Assert.Contains("can't be reached", c.Problem, StringComparison.Ordinal);
        }

        Assert.Equal("That page has no releases to follow.",
            (await ScanLinks.CheckAsync("https://codeberg.org/o/kite", (_, _) => throw new LookupException("no", HttpStatusCode.NotFound, "", false))).Problem);
    }

    [Fact]
    public async Task A_project_with_only_pre_releases_follows_those()
    {
        LinkCheck c = await ScanLinks.CheckAsync("https://github.com/o/kite", (e, _) =>
            e.Prerelease ? Releases("kite.zip")(e, default) : throw new LookupException("404", HttpStatusCode.NotFound, "", false));
        Assert.True(c.Prerelease);
        Assert.True(new AppEntry(ScanLinks.Entry(c, "Kite", "k.exe", hasSetup: true).Json).Prerelease);
    }

    [Fact]
    public void A_ticked_app_without_a_link_is_never_added()
    {
        dir.Write("apps.json", "[]");
        AppList list = AppList.Load(dir.File("apps.json"), NullLog.Instance);
        ScanPick linked = Pick(CandidateKind.Linked, "https://github.com/o/kite");
        ScanPick site = Pick(CandidateKind.Website, "https://kite.example/");
        linked.Checked = site.Checked = true;
        Assert.Equal(1, ScanPicker.AddSelected([linked, site], list, NullLog.Instance));
        Assert.Equal("manual", Assert.Single(list.Entries).Source);
    }

    [Fact]
    public void Window_texts()
    {
        Assert.Equal("Nothing new that Wintainium recognizes. 1 installed app has a project page to check for updates: open it, and select the app if it's the right one.", ScanPicker.Summary([Pick(CandidateKind.Linked)]).Text);
        Assert.Equal("Found 1 app.", ScanPicker.Summary([Pick(CandidateKind.Known), Pick(CandidateKind.Unknown)]).Text);
        Assert.Equal("Not shown: 3 installed items from Microsoft or Steam, or that are drivers and runtimes.", ScanPicker.Footer(0, [], 3));
        Assert.Equal("Can track updates (3)", ScanPicker.TrackLabel(3));
        Assert.Equal("Can't track updates (12)", ScanPicker.CantTrackLabel(12));
    }

    [Theory]
    [InlineData("Audacity 4.0.2", "Audacity 4/bin/Audacity4.exe", "Audacity", "installer")]
    [InlineData("Audacity 3.7.9", "Audacity/Audacity.exe", "Audacity 3", "page")] // version 4 installs next to it, so its setup can't update it
    public void Both_Audacity_versions_are_recognized(string listed, string exe, string name, string method)
    {
        string catalog = "[" + string.Join(",", Catalog.LoadBuiltIn().Where(k => k.GetString("name").StartsWith("Audacity", StringComparison.Ordinal)).Select(k => k.ToJsonString())) + "]";
        ScanRow row = Assert.Single(Scan([App(listed, "Elsewhere/" + exe)], catalog).Rows, r => r.Kind == ScanKind.Known);
        Assert.Equal((name, dir.File("Elsewhere/" + exe), method), (row.Name, row.Path, row.Def!.GetStringList("update")[0]));
    }

    private static string Entry(string name, string exe, string repo) =>
        new JsonObject { ["name"] = name, ["exe"] = exe, ["source"] = "github", ["repo"] = repo }.ToJsonString();

    [Fact]
    public void The_other_Audacity_is_offered_while_one_is_tracked()
    {
        string catalog = new JsonArray([.. Catalog.LoadBuiltIn().Where(k => k.GetString("repo") == "audacity/audacity").Select(k => k.DeepClone())]).ToJsonString();
        InstalledProgram[] both = [App("Audacity 3.7.9", "P/Audacity/Audacity.exe", key: "3"), App("Audacity 4.0.2", "P/Audacity 4/bin/Audacity4.exe", key: "4")];
        string three = dir.File("P/Audacity/Audacity.exe"), four = dir.File("P/Audacity 4/bin/Audacity4.exe");
        string[] Offered(params string[] tracked) => [.. Scan(both, catalog, tracked).Candidates.Select(c => $"{c.Kind} {c.Name}")];

        Assert.Equal(["Known Audacity", "Known Audacity 3"], Offered());
        Assert.Equal(["Known Audacity"], Offered(Entry("Audacity 3", three, "audacity/audacity")));
        Assert.Equal(["Known Audacity 4"], Offered(Entry("Audacity", three, "Audacity/audacity"))); // what v0.6.0 called version 3
        Assert.Equal(["Known Audacity 3"], Offered(Entry("Audacity", four, "audacity/audacity")));
        Assert.Empty(Offered(Entry("Audacity 3", three, "audacity/audacity"), Entry("Audacity", four, "audacity/audacity")));
        // tracked in another folder, renamed, or with a program that can't be told: not offered again
        Assert.Equal(["Known Audacity 3"], Offered(Entry("Sound", dir.File("Mine/Audacity4.exe"), "audacity/audacity")));
        Assert.Empty(Offered(Entry("Sound", "", "audacity/audacity")));
        Assert.Empty(Offered(Entry("Sound", dir.File("Mine/other.exe"), "audacity/audacity")));
    }

    [Fact]
    public void A_recognized_app_is_not_offered_again_from_another_folder()
    {
        const string Known = """[{ "name": "Kite", "exe": ["%ProgramFiles%\\Nowhere\\kite.exe"], "installed": ["Kite"], "source": "github", "repo": "o/kite", "update": ["page"] }]""";
        InstalledProgram kite = App("Kite", "P/Kite/kite.exe", "https://github.com/o/kite");
        Assert.Empty(Scan([kite], Known, [Entry("Mine", dir.Write("Q/mine.exe", "x"), "o/kite")]).Candidates);
    }

    [Fact]
    public void Another_app_from_a_tracked_page_is_offered_but_not_selected()
    {
        const string Page = "https://github.com/o/kite";
        string mine = dir.Write("Q/kite-1.2.exe", "x");
        string[] tracked = [Entry("My Kite", mine, "o/kite")];
        InstalledProgram studio = App("Kite Studio", "P/Studio/studio.exe", Page);
        ScanCandidate c = Assert.Single(Scan([studio], tracked: tracked).Candidates);
        Assert.Equal((CandidateKind.Linked, "Kite Studio", false), (c.Kind, c.Name, c.Selected));
        // the same app: its file name without the version, or its name
        Assert.Empty(Scan([App("Kite", "P/Kite/kite-1.3.exe", Page)], tracked: tracked).Candidates);
        Assert.Empty(Scan([App("My Kite 1.3", "P/Kite/app.exe", Page)], tracked: tracked).Candidates);
        // no telling which one it is
        Assert.Empty(Scan([App("Kite Studio", links: Page)], tracked: tracked).Candidates);
        Assert.Empty(Scan([studio], tracked: [Entry("My Kite", "", "o/kite")]).Candidates);
        Assert.Empty(Scan([studio], tracked: [Entry("My Kite", dir.File("Q/gone.exe"), "o/kite")]).Candidates);

        marks.Mark(dir.Write("Apps/Kite Tools/tools.exe", "x"), Page + "/releases/download/v1/tools.exe");
        c = Assert.Single(Scan([], tracked: tracked).Candidates);
        Assert.Equal((CandidateKind.Found, "Kite Tools", false), (c.Kind, c.Name, c.Selected));
        Assert.True(Assert.Single(Scan([]).Candidates).Selected);
    }

    [Fact]
    public void Hiding_one_Audacity_never_touches_the_other()
    {
        string catalog = new JsonArray([.. Catalog.LoadBuiltIn().Where(k => k.GetString("repo") == "audacity/audacity").Select(k => k.DeepClone())]).ToJsonString();
        InstalledProgram a3 = App("Audacity 3.7.9", "P/Audacity/Audacity.exe", key: "3"), a4 = App("Audacity 4.0.2", "P/Audacity 4/bin/Audacity4.exe", key: "4");
        string[] Recognized(InstalledProgram[] apps, string hide, params string[] tracked) =>
            [.. Scan(apps, catalog, tracked, [hide]).Candidates.Where(c => c.Kind == CandidateKind.Known).Select(c => c.Name)];

        string three = Assert.Single(Scan([a3], catalog).Candidates).Key;
        Assert.Equal([three], Scan([a3, a4], catalog).Candidates.Where(c => c.Name == "Audacity 3").Select(c => c.Key));
        Assert.Equal(["Audacity"], Recognized([a3, a4], three));
        Assert.Empty(Recognized([a3, a4], three, Entry("Audacity", dir.File("P/Audacity 4/bin/Audacity4.exe"), "audacity/audacity")));
        Assert.Empty(Recognized([a3, a4], "audacity/audacity")); // hidden before each had its own key
    }

    [Theory]
    [InlineData("kite_1.2", "kite_1.3")]
    [InlineData("kite-v12", "kite-v13")]
    [InlineData("kite", "kite (1)")]
    [InlineData("kite-1.2-win64", "kite-1.3-win64")]
    [InlineData("kite1.2", "kite1.3")]
    [InlineData("kite", "kite-1.3")]
    [InlineData("kite_v1.2_x64", "kite_v1.3_x64")]
    [InlineData("kite", "kite-x64")]
    [InlineData("kite", "kite-windows-amd64 (2)")]
    public void Another_version_or_copy_of_a_tracked_program_is_not_offered(string tracked, string found)
    {
        string mine = dir.Write($"Q/{tracked}.exe", "x");
        marks.Mark(dir.Write($"Apps/Some folder/{found}.exe", "x"), "https://github.com/o/kite/releases/download/v1/kite.exe");
        Assert.Empty(Scan([], tracked: [Entry("Mine", mine, "o/kite")]).Candidates);
    }

    [Theory]
    [InlineData("Wintainium (1)")]
    [InlineData("Wintainium-test")]
    public void Another_copy_of_Wintainium_is_never_offered(string found)
    {
        string mine = dir.Write("Q/Wintainium.exe", "x");
        marks.Mark(dir.Write($"Apps/Some folder/{found}.exe", "x"), "https://github.com/Ay1man2/Wintainium/releases/download/v0.7.0/Wintainium.exe");
        Assert.Empty(Scan([], tracked: [Entry("Wintainium", mine, "Ay1man2/Wintainium")]).Candidates);
    }

    [Fact]
    public void A_hidden_second_app_stays_hidden_once_the_first_is_tracked()
    {
        const string Page = "https://github.com/o/kite";
        InstalledProgram[] apps = [App("Kite", "P/Kite/kite.exe", Page), App("Kite Studio", "P/Studio/studio.exe", Page)];
        string studio = Scan(apps).Candidates[1].Key;
        string[] tracked = [Entry("Kite", dir.File("P/Kite/kite.exe"), "o/kite")];
        Assert.Equal(studio, Assert.Single(Scan(apps, tracked: tracked).Candidates).Key);
        Assert.Empty(Scan(apps, tracked: tracked, ignore: [studio]).Candidates);

        // the other way round: Kite was hidden with the page's own key, then Studio was added
        tracked = [Entry("Kite Studio", dir.File("P/Studio/studio.exe"), "o/kite")];
        ScanResult hidden = Scan(apps, tracked: tracked, ignore: ["o/kite"]);
        Assert.Equal((0, 1), (hidden.Candidates.Count, hidden.Hidden));
        marks.Mark(dir.Write("Apps/Kite Tools/tools.exe", "x"), Page + "/releases/download/v1/tools.exe");
        Assert.Single(Scan([], tracked: tracked).Candidates);
        hidden = Scan([], tracked: tracked, ignore: ["o/kite"]);
        Assert.Equal((0, 1), (hidden.Candidates.Count, hidden.Hidden));
    }
}
