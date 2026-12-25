using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>X-37: Modrinth as a source, from the link to the replaced file. Made-up project, faked network and folders.</summary>
public sealed class ModrinthTests : IDisposable
{
    private const string Api = "https://api.modrinth.com/v2/project/";
    private const string Link = "https://modrinth.com/mod/tidy-chests";
    private readonly InstallRig rig;
    private readonly AppList list;
    private readonly List<PrismInstance> instances = [];
    private readonly JsonArray versions;
    private string type = "mod";

    public ModrinthTests()
    {
        versions = [];
        Add("v6", "26.4-2.0", "neoforge", "26.4", "2026-12-10T12:00:57Z");
        Add("v5", "26.4-2.0", "fabric", "26.4", "2026-12-10T12:00:46Z", needs: "FAPI");
        Add("v4", "26.4-1.9", "fabric", "26.4", "2026-12-01T00:00:00Z");
        Add("v3", "26.3-2.1b", "fabric", "26.3", "2026-12-20T00:00:00Z", kind: "beta");
        Add("v2", "26.3-1.9", "fabric", "26.3", "2026-11-01T00:00:00Z");
        Add("v1", "1.20-1.0", "forge", "1.20", "2026-01-01T00:00:00Z", kind: "beta");
        var http = new FakeHttp();
        foreach (string id in new[] { "tidy-chests", "PROJ" })
        {
            http.On(Api + id, _ => FakeHttp.Json(new JsonObject
            {
                ["id"] = "PROJ", ["slug"] = "tidy-chests", ["title"] = "Tidy Chests", ["project_type"] = type,
                ["game_versions"] = new JsonArray("1.20", "26.3", "26.4"),
            }.ToJsonString()));
            http.On(Api + id + "/version?include_changelog=false", _ => FakeHttp.Json(versions.ToJsonString()));
        }

        http.OnJson("https://api.modrinth.com/v2/projects?ids=" + Uri.EscapeDataString("[\"FAPI\"]"), """[{"id":"FAPI","title":"Fabric API"}]""");
        rig = new InstallRig(http);
        foreach (string v in new[] { "v1", "v2", "v3", "v4", "v5", "v6" })
        {
            http.On(Url(v), _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(Bytes(v)) });
        }

        rig.Dir.Write("apps.json", "[]");
        list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
    }

    public void Dispose() => rig.Dispose();

    private static byte[] Bytes(string id) => Encoding.UTF8.GetBytes("jar " + id);

    private static string Url(string id) => $"https://cdn.modrinth.com/data/PROJ/versions/{id}/{id}.jar";

    private void Add(string id, string number, string loader, string game, string date, string kind = "release", string? needs = null) => versions.Add((JsonNode)new JsonObject
    {
        ["id"] = id,
        ["version_number"] = number,
        ["version_type"] = kind,
        ["loaders"] = new JsonArray(loader),
        ["game_versions"] = new JsonArray(game),
        ["date_published"] = date,
        ["changelog"] = "Notes of " + id,
        ["files"] = new JsonArray(
            new JsonObject { ["filename"] = id + "-sources.jar", ["url"] = "https://cdn.modrinth.com/x", ["primary"] = false },
            new JsonObject
            {
                ["filename"] = id + ".jar", ["url"] = Url(id), ["primary"] = true,
                ["hashes"] = new JsonObject { ["sha512"] = Convert.ToHexStringLower(SHA512.HashData(Bytes(id))) },
            }),
        ["dependencies"] = needs is null ? [] : new JsonArray(new JsonObject { ["project_id"] = needs, ["dependency_type"] = "required" }),
    });

    private AddApp Flow() => new(
        rig.Ctx, new Updater(rig.Ctx, list), list, rig.Dir.File("Apps"), (_, _) => throw new InvalidOperationException("not for Modrinth"),
        (api, c) => new ReleaseSources(rig.Client, "secret").GetModrinthAsync(api, c), () => instances);

    private Task<AddPlan> PlanAsync(string link = Link) => Flow().PlanAsync(AddApp.ParseSource(link)!);

    private PrismInstance Prism(string name, string game, string loader)
    {
        string uid = loader switch { "fabric" => "net.fabricmc.fabric-loader", "quilt" => "org.quiltmc.quilt-loader", "neoforge" => "net.neoforged", _ => "net.minecraftforge" };
        rig.Dir.Write($"Prism/instances/{name}/mmc-pack.json", $$"""{"components":[{"uid":"net.minecraft","version":"{{game}}"},{"uid":"{{uid}}","version":"1"}],"formatVersion":1}""");
        rig.Dir.Write($"Prism/instances/{name}/instance.cfg", $"[General]\nname=My {name}\n");
        PrismInstance i = PrismInstances.Of(rig.Dir.File($"Prism/instances/{name}/minecraft/mods"))!;
        instances.Add(i);
        return i;
    }

    private static string Mods(PrismInstance i) => Path.Combine(i.GameFolder, "mods");

    private async Task<AppEntry> InstalledAsync(PrismInstance? into = null)
    {
        into ??= Prism("One", "26.4", "fabric");
        AddPlan plan = await PlanAsync();
        plan.Mod!.Use(into);
        plan.ModChanged(false);
        return (await Flow().CarryOutAsync(plan))!;
    }

    private AppRow Row(AppEntry e, string version) => StatusEngine.BuildRow(
        e, new LookupResult { Release = Modrinth.ReadVersions(versions, "https://modrinth.com/mod/tidy-chests").First(v => v.Id == version).Release },
        new FileExeProbe().Probe(ModFile.OnDisk(e)), 1, false);

    // ---- links ----

    [Theory]
    [InlineData("https://modrinth.com/mod/tidy-chests", "mod", "")]
    [InlineData("https://modrinth.com/mod/tidy-chests/versions?g=26.4&l=fabric", "mod", "")]
    [InlineData("https://www.modrinth.com/mod/tidy-chests/version/26.4-2.0", "mod", "26.4-2.0")]
    [InlineData("https://modrinth.com/shader/tidy-chests/gallery#top", "shader", "")]
    [InlineData("https://modrinth.com/resourcepack/tidy-chests/", "resourcepack", "")]
    public void Links_are_recognised(string link, string kind, string version) => Assert.Equal(
        new AddSource("modrinth", "", $"https://modrinth.com/{kind}/tidy-chests", Api + "tidy-chests", "tidy-chests") { Version = version }, AddApp.ParseSource(link));

    [Theory]
    [InlineData("https://modrinth.com/user/someone")]
    [InlineData("https://modrinth.com/discover/mods")]
    [InlineData("https://www.curseforge.com/minecraft/mc-mods/tidy")]
    [InlineData("https://legacy.curseforge.com/minecraft/mc-mods/tidy")]
    public void Other_pages_there_are_not_taken_for_Forgejo(string link) => Assert.Null(AddApp.ParseSource(link));

    [Fact]
    public void CurseForge_gets_its_own_explanation()
    {
        Assert.Contains("approved programs", AddApp.WhyNotFollowed("https://www.curseforge.com/minecraft/mc-mods/tidy"), StringComparison.Ordinal);
        Assert.Null(AddApp.WhyNotFollowed("https://example.org/curseforge.com"));
        Assert.Null(AddApp.WhyNotFollowed("https://notcurseforge.com/a/b"));
    }

    // ---- which version ----

    [Fact]
    public async Task Only_versions_for_the_entry_are_asked_and_the_token_is_not_sent()
    {
        string url = Api + "PROJ/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%2226.3%22%5D";
        rig.Http.On(url, _ => FakeHttp.Json(new JsonArray(versions[3]!.DeepClone(), versions[4]!.DeepClone()).ToJsonString()));
        var e = new AppEntry { Name = "Tidy", Source = "modrinth", Api = Api + "PROJ", Url = Link, GameVersion = "26.3", Loader = "fabric" };
        var from = new ReleaseSources(rig.Client, "secret");
        ReleaseInfo r = (await from.GetLatestAsync(e))!;
        Assert.Equal("26.3-1.9", r.Tag); // a newer beta doesn't count
        Assert.Equal(Link + "/version/v2", r.Page);
        Assert.Equal("Notes of v2", r.Notes);
        ReleaseAsset file = Assert.Single(r.Assets); // not the sources
        Assert.Equal("v2.jar", file.Name);
        Assert.StartsWith("sha512:", file.Digest, StringComparison.Ordinal);
        e.Prerelease = true;
        Assert.Equal("26.3-2.1b", (await from.GetLatestAsync(e))!.Tag);
        Assert.All(rig.Http.Requests, q =>
        {
            Assert.Null(q.Headers.Authorization);
            Assert.Contains("github.com/Ay1man2/Wintainium", q.Headers.UserAgent.ToString(), StringComparison.Ordinal);
        });
    }

    [Fact]
    public async Task No_version_for_that_Minecraft_says_so()
    {
        rig.Http.OnJson(Api + "PROJ/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%2227.1%22%5D", "[]");
        var e = new AppEntry { Name = "Tidy", Source = "modrinth", Api = Api + "PROJ", GameVersion = "27.1", Loader = "fabric" };
        LookupException ex = await Assert.ThrowsAsync<LookupException>(() => new ReleaseSources(rig.Client).GetLatestAsync(e));
        Assert.Contains("Minecraft 27.1, Fabric", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void Minecraft_versions_are_sorted_by_number() => Assert.Equal(
        ["26.4", "1.21.10", "1.21.9", "1.21", "1.9", "26w03a", "1.21-pre1"],
        Modrinth.NewestFirst(["1.21", "1.21-pre1", "1.21.10", "1.21.9", "1.9", "26.4", "26w03a"]));

    [Fact]
    public async Task A_loader_is_never_guessed()
    {
        // both files have this version number
        AddPlan plan = await PlanAsync(Link + "/version/26.4-2.0");
        Assert.Equal(("26.4", ""), (plan.Mod!.GameVersion, plan.Mod.Loader));
        Assert.Equal("Choose the mod loader your game uses.", plan.Missing());
        plan.Mod.SetLoader("fabric");
        plan.ModChanged(false);
        Assert.Equal("v5.jar", plan.File!.Name);
        Assert.Equal("Tidy Chests", plan.AppName);
        Assert.Equal("Fabric API", plan.Mod.Needs(false));
        Assert.Contains("Choose where it goes", plan.Missing(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_only_fitting_instance_answers_everything()
    {
        Prism("Old", "1.19", "fabric");
        Prism("Vanilla", "26.4", "forge");
        PrismInstance fits = Prism("Quilted", "26.4", "quilt"); // Quilt runs Fabric mods
        AddPlan plan = await PlanAsync();
        Assert.Equal(("26.4", "fabric", Mods(fits)), (plan.Mod!.GameVersion, plan.Mod.Loader, plan.Folder));
        Assert.Equal("My Quilted", plan.Mod.Instance!.Name);
        Assert.Null(plan.Missing());
        Assert.False(plan.FolderInUse);
    }

    [Fact]
    public async Task Several_fitting_instances_are_asked_about()
    {
        Prism("A", "26.3", "fabric");
        PrismInstance two = Prism("B", "26.4", "fabric");
        AddPlan plan = await PlanAsync();
        Assert.Equal("26.4", plan.Mod!.GameVersion);
        Assert.Equal("Choose which Prism instance it is for.", plan.Missing());
        plan.Mod.Use(two);
        plan.ModChanged(false);
        Assert.Null(plan.Missing());

        // a file for another Minecraft version doesn't go into that instance
        plan.Mod.SetGameVersion("26.3");
        plan.ModChanged(false);
        Assert.Equal("", plan.Folder);
        Assert.Contains("Choose where it goes", plan.Missing(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_beta_is_used_when_there_is_nothing_else()
    {
        AddPlan plan = await PlanAsync();
        plan.Mod!.SetGameVersion("1.20");
        plan.ModChanged(false);
        Assert.Equal(("forge", "1.20-1.0"), (plan.Mod.Loader, plan.Release.Latest!.Tag));
    }

    [Fact]
    public async Task A_modpack_belongs_in_a_launcher()
    {
        type = "modpack";
        AddPlan plan = await PlanAsync();
        Assert.Contains("is a modpack", plan.Missing(), StringComparison.Ordinal);
        plan.AlreadyInstalled = true;
        Assert.Contains("is a modpack", plan.Missing(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_resource_pack_needs_no_loader()
    {
        type = "resourcepack";
        PrismInstance i = Prism("One", "26.4", "forge");
        AddPlan plan = await PlanAsync();
        Assert.Equal(("", Path.Combine(i.GameFolder, "resourcepacks")), (plan.Mod!.Loader, plan.Folder));
        Assert.Null(plan.Missing());
    }

    // ---- adding ----

    [Fact]
    public async Task The_file_is_checked_and_put_next_to_the_others()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        string other = rig.Dir.Write("Prism/instances/One/minecraft/mods/other.jar", "other");
        await InstalledAsync(i);
        AppEntry e = Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);
        Assert.Equal(Path.Combine(Mods(i), "v5.jar"), e.Exe);
        Assert.Equal(("Tidy Chests", "modrinth", Api + "PROJ", Link), (e.Name, e.Source, e.Api, e.Url));
        Assert.Equal(("26.4", "fabric", "26.4-2.0"), (e.GameVersion, e.Loader, e.InstalledTag));
        Assert.Equal(["file", "page"], e.Update);
        Assert.Equal("jar v5", File.ReadAllText(e.Exe));
        Assert.Equal("other", File.ReadAllText(other));
        Assert.Contains("SHA-512 matches the one Modrinth lists", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Contains("Fabric API", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Equal(Statuses.UpToDate, Row(e, "v5").Status);
    }

    [Fact]
    public async Task A_damaged_download_is_refused()
    {
        ((JsonObject)versions[1]!["files"]![1]!["hashes"]!)["sha512"] = new string('0', 128);
        PrismInstance i = Prism("One", "26.4", "fabric");
        AddPlan plan = await PlanAsync();
        Assert.Null(await Flow().CarryOutAsync(plan));
        Assert.Contains("SHA-512 does NOT match", rig.Log.AllText, StringComparison.Ordinal);
        Assert.False(Directory.Exists(Mods(i)));
        Assert.Empty(list.Entries);
    }

    [Theory]
    [InlineData("evil.exe")]
    [InlineData("evil.bat")]
    [InlineData("evil.jar.lnk")]
    public async Task Only_mods_and_packs_go_into_a_game_folder(string name)
    {
        versions[1]!["files"]![1]!["filename"] = name;
        PrismInstance i = Prism("One", "26.4", "fabric");
        Assert.Null(await Flow().CarryOutAsync(await PlanAsync()));
        Assert.False(Directory.Exists(Mods(i)));
    }

    [Fact]
    public async Task An_older_copy_in_the_folder_is_tracked_not_doubled()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        rig.Dir.Write("Prism/instances/One/minecraft/mods/renamed.jar", "jar v4");
        AppEntry e = await InstalledAsync(i);
        Assert.Equal("26.4-1.9", e.InstalledTag);
        Assert.Equal("renamed.jar", Path.GetFileName(e.Exe));
        Assert.Single(Directory.GetFiles(Mods(i)));
        Assert.Equal(Statuses.Update, Row(e, "v5").Status);
    }

    [Fact]
    public async Task The_same_mod_in_two_instances_gets_two_names()
    {
        await InstalledAsync(Prism("One", "26.4", "fabric"));
        await InstalledAsync(Prism("Two", "26.3", "fabric"));
        await InstalledAsync(Prism("Three", "26.3", "fabric"));
        Assert.Equal(["Tidy Chests", "Tidy Chests (26.3, Fabric)", "Tidy Chests (26.3, Fabric, 2)"], list.Entries.Select(e => e.Name));
    }

    [Fact]
    public async Task Cancel_takes_the_file_away_again()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        using var cancel = new CancellationTokenSource();
        AddPlan plan = await PlanAsync();
        rig.Mark.OnMark = _ => cancel.Cancel();
        Assert.Null(await Flow().CarryOutAsync(plan, cancel.Token));
        Assert.False(Directory.Exists(Mods(i)));
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task A_file_you_have_says_what_it_is()
    {
        string jar = rig.Dir.Write("game/mods/mine.jar.disabled", "jar v2");
        AddPlan plan = await PlanAsync();
        plan.AlreadyInstalled = true;
        plan.InstalledPath = jar;
        Assert.Null(plan.Missing());
        AppEntry e = (await Flow().CarryOutAsync(plan))!;
        Assert.Equal(("26.3", "fabric", "26.3-1.9"), (e.GameVersion, e.Loader, e.InstalledTag));
        Assert.EndsWith("mine.jar", e.Exe, StringComparison.Ordinal);
        Assert.Equal(Statuses.UpToDate, Row(e, "v2").Status); // switched off isn't missing
    }

    [Fact]
    public async Task An_unknown_file_needs_the_loader()
    {
        AddPlan plan = await PlanAsync();
        plan.AlreadyInstalled = true;
        plan.InstalledPath = rig.Dir.Write("game/mods/mine.jar", "built at home");
        Assert.Null(await Flow().CarryOutAsync(plan));
        plan.Mod!.SetLoader("fabric");
        plan.ModChanged(false);
        AppEntry e = (await Flow().CarryOutAsync(plan))!;
        Assert.Equal("unknown", e.InstalledTag);
        Assert.Equal(Statuses.Update, Row(e, "v5").Status);
    }

    // ---- updating ----

    [Theory]
    [InlineData("")]
    [InlineData(ModFile.OffSuffix)]
    public async Task An_update_swaps_the_file_and_keeps_the_old_one(string off)
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        rig.Dir.Write("Prism/instances/One/minecraft/mods/old.jar" + off, "jar v4");
        rig.Dir.Write("Prism/instances/One/minecraft/mods/other.jar", "other");
        AppEntry e = await InstalledAsync(i);
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(e, "v5"));
        Assert.Equal(["other.jar", "v5.jar" + off], Directory.GetFiles(Mods(i)).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        Assert.Equal("jar v4", File.ReadAllText(Path.Combine(i.GameFolder, "mods.backup", "Tidy Chests", "old.jar" + off)));
        AppEntry saved = Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);
        Assert.Equal((Path.Combine(Mods(i), "v5.jar"), "26.4-2.0"), (saved.Exe, saved.InstalledTag));
        Assert.Equal(Statuses.UpToDate, Row(saved, "v5").Status);
        Assert.Empty(rig.Prompts.Asked);
    }

    [Fact]
    public async Task A_new_file_with_the_same_name_works_too()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        rig.Dir.Write("Prism/instances/One/minecraft/mods/v5.jar", "jar v4");
        AppEntry e = await InstalledAsync(i);
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(e, "v5"));
        Assert.Equal("jar v5", File.ReadAllText(e.Exe));
        Assert.Single(Directory.GetFiles(Mods(i)));
    }

    [Fact]
    public async Task A_file_that_is_gone_or_doubled_changes_nothing()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        string old = rig.Dir.Write("Prism/instances/One/minecraft/mods/old.jar", "jar v4");
        AppEntry e = await InstalledAsync(i);
        string twin = rig.Dir.Write("Prism/instances/One/minecraft/mods/v5.jar.disabled", "twin");
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(e, "v5"));
        Assert.Equal("26.4-1.9", e.InstalledTag);
        Assert.Equal(2, Directory.GetFiles(Mods(i)).Length);
        File.Delete(twin);
        File.Delete(old);
        await new Updater(rig.Ctx, list).UpdateNowAsync(Row(e, "v5"));
        Assert.Equal("26.4-1.9", e.InstalledTag);
        Assert.Empty(Directory.GetFiles(Mods(i)));
    }

    [WindowsFact(DisplayName = "X-37: a mod the running game holds open is left alone")]
    public async Task A_mod_in_use_is_left_alone()
    {
        PrismInstance i = Prism("One", "26.4", "fabric");
        string old = rig.Dir.Write("Prism/instances/One/minecraft/mods/old.jar", "jar v4");
        AppEntry e = await InstalledAsync(i);
        using (new FileStream(old, FileMode.Open, FileAccess.Read, FileShare.Read))
        {
            await new Updater(rig.Ctx, list).UpdateNowAsync(Row(e, "v5"));
        }

        Assert.Equal(old, Assert.Single(Directory.GetFiles(Mods(i))));
        Assert.Equal("26.4-1.9", e.InstalledTag);
        Assert.Contains("Close the game", rig.Log.AllText, StringComparison.Ordinal);
    }

    // ---- replaced by Prism or by hand ----

    /// <summary>A session whose list has the mod installed from "v4" in an instance, after which the file is taken away.</summary>
    private async Task<(AppSession Session, PrismInstance Instance)> GoneAsync(string game = "26.4")
    {
        PrismInstance i = Prism("One", game, "fabric");
        string old = rig.Dir.Write("Prism/instances/One/minecraft/mods/old.jar", "jar v4");
        await InstalledAsync(i);
        File.Delete(old);
        AppSession session = AppSession.Open(rig.Dir.Path, rig.Log, new FakeProtector(), rig.Client);
        rig.Dir.Write(Path.GetFileName(session.Data.AppsFile), File.ReadAllText(list.FilePath));
        session.Settings.Save("setupDone", true);
        rig.Http.On(Api + "PROJ/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%2226.4%22%5D", _ => FakeHttp.Json(new JsonArray(versions[1]!.DeepClone(), versions[2]!.DeepClone()).ToJsonString()));
        rig.Http.On(Api + "PROJ/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%2226.3%22%5D", _ => FakeHttp.Json(new JsonArray(versions[4]!.DeepClone()).ToJsonString()));
        return (session, i);
    }

    [Theory]
    [InlineData("")]
    [InlineData(ModFile.OffSuffix)]
    public async Task A_mod_updated_by_Prism_is_followed(string off)
    {
        (AppSession session, _) = await GoneAsync();
        using AppSession s = session;
        rig.Dir.Write("Prism/instances/One/minecraft/mods/any-name.jar" + off, "jar v5");
        rig.Dir.Write("Prism/instances/One/minecraft/mods/other.jar", "other");
        AppRow row = Assert.Single(await s.RefreshAsync(force: false));
        Assert.Equal((Statuses.UpToDate, "26.4-2.0"), (row.Status, row.Installed));
        Assert.Equal("any-name.jar", Path.GetFileName(row.Exe));
        AppEntry saved = Assert.Single(AppList.Load(s.Data.AppsFile, rig.Log).Entries);
        Assert.Equal(("any-name.jar", "26.4-2.0"), (Path.GetFileName(saved.Exe), saved.InstalledTag));
        Assert.Contains("replaced outside Wintainium", rig.Log.AllText, StringComparison.Ordinal);

        // the next check has nothing left to follow
        int asked = rig.Http.CountFor(Api + "PROJ/version?include_changelog");
        await s.RefreshAsync(force: false);
        Assert.Equal(asked, rig.Http.CountFor(Api + "PROJ/version?include_changelog"));
    }

    [Fact]
    public async Task A_followed_row_changes_on_screen_too()
    {
        (AppSession session, _) = await GoneAsync();
        using AppSession s = session;
        rig.Dir.Write("Prism/instances/One/minecraft/mods/v5.jar", "jar v5");
        var screen = new Screen();
        AppRow row = Assert.Single(await s.RefreshAsync(force: false, display: screen));
        Assert.Same(Assert.Single(screen.Rows), row);
        Assert.Equal((Statuses.UpToDate, "v5.jar", false), (row.Status, Path.GetFileName(row.Exe), row.Checking));
    }

    [Fact]
    public async Task A_followed_mod_moves_to_the_instances_new_Minecraft_version()
    {
        (AppSession session, _) = await GoneAsync();
        using AppSession s = session;
        Prism("One", "26.3", "fabric"); // the same instance, changed in Prism
        rig.Dir.Write("Prism/instances/One/minecraft/mods/v2.jar", "jar v2");
        AppRow row = Assert.Single(await s.RefreshAsync(force: false));
        Assert.Equal(("26.3", "26.3-1.9", Statuses.UpToDate), (row.Entry.GameVersion, row.LatestTag, row.Status));
    }

    [Fact]
    public async Task Only_the_same_mod_is_followed()
    {
        (AppSession session, PrismInstance i) = await GoneAsync();
        using AppSession s = session;
        rig.Dir.Write("Prism/instances/One/minecraft/mods/tidy-chests-9.9.jar", "a lookalike");
        AppRow row = Assert.Single(await s.RefreshAsync(force: false));
        Assert.Equal("file not found", row.Status);
        Assert.Equal("old.jar", Path.GetFileName(row.Exe));
        Assert.Contains($"its file old.jar is gone, and no other version of it is in {Mods(i)}", rig.Log.AllText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_another_entry_follows_is_left_to_it()
    {
        (AppSession session, _) = await GoneAsync();
        using AppSession s = session;
        string taken = rig.Dir.Write("Prism/instances/One/minecraft/mods/v5.jar", "jar v5");
        AppList l = AppList.Load(s.Data.AppsFile, rig.Log);
        l.Add(new AppEntry { Name = "Mine", Exe = taken, Source = "manual" });
        l.Save();
        IReadOnlyList<AppRow> rows = await s.RefreshAsync(force: false);
        Assert.Equal(Statuses.FileNotFound, rows.Single(r => r.App != "Mine").Status);
    }

    [Fact]
    public async Task Without_Modrinth_nothing_is_claimed()
    {
        (AppSession session, _) = await GoneAsync();
        session.Dispose();
        rig.Dir.Write("Prism/instances/One/minecraft/mods/v5.jar", "jar v5");
        AppEntry e = list.Entries[0];
        var follower = new ModFollower((_, _) => throw new LookupException("no answer"), list, ReleaseCache.Load(rig.Dir.File("none.json")), rig.Log);
        Assert.False(await follower.FollowAsync(e));
        Assert.Equal("26.4-1.9", e.InstalledTag);
        Assert.Contains("couldn't be asked", rig.Log.AllText, StringComparison.Ordinal);
    }

    private sealed class Screen : IRowsDisplay
    {
        public IReadOnlyList<AppRow> Rows { get; private set; } = [];

        public void Show(IReadOnlyList<AppRow> rows) => Rows = rows;

        public void Update(AppRow shown, AppRow fresh) => shown.Take(fresh);
    }

    // ---- Prism's folders and Edit ----

    [Fact]
    public void Instances_are_found_in_every_Prism()
    {
        Prism("One", "26.4", "fabric");
        Prism("Two", "1.20", "forge");
        rig.Dir.Write("Prism/instances/_MMC_TEMP/x.txt", "x");
        rig.Dir.Write("Prism/instances/Broken/mmc-pack.json", "{");
        rig.Dir.Write("data/PrismLauncher/prismlauncher.cfg", "[General]\nInstanceDir=elsewhere\n");
        rig.Dir.Write("data/PrismLauncher/elsewhere/Third/mmc-pack.json", """{"components":[{"uid":"net.minecraft","version":"26.3"}]}""");
        rig.Dir.Write("data/PrismLauncher/elsewhere/Third/.minecraft/options.txt", "");
        IReadOnlyList<PrismInstance> found = PrismInstances.Find([new AppEntry { Name = "Prism", Exe = rig.Dir.File("Prism/prismlauncher.exe") }], rig.Dir.File("data"));
        Assert.Equal([("My One", "26.4", "fabric"), ("My Two", "1.20", "forge"), ("Third", "26.3", "")], found.Select(i => (i.Name, i.GameVersion, i.Loader)));
        Assert.EndsWith(".minecraft", found[2].GameFolder, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Edit_moves_an_entry_to_another_Minecraft_version()
    {
        await InstalledAsync();
        using AppSession session = AppSession.Open(rig.Dir.Path, rig.Log, new FakeProtector(), rig.Client);
        rig.Dir.Write(Path.GetFileName(session.Data.AppsFile), File.ReadAllText(list.FilePath));
        session.Settings.Save("setupDone", true);
        rig.Http.On(Api + "PROJ/version?loaders=%5B%22fabric%22%5D&game_versions=%5B%2226.4%22%5D", _ => FakeHttp.Json(new JsonArray(versions[1]!.DeepClone()).ToJsonString()));
        AppRow row = Assert.Single(await session.RefreshAsync(force: true));
        Assert.Equal(Statuses.UpToDate, row.Status);
        var edit = new EditApp(session, row);
        Assert.True(edit.HasGame);
        Assert.False(edit.HasFiles);
        Assert.Equal(["file", "page"], edit.Methods().Select(m => m.Method));
        ModrinthProject p = (await edit.ProjectAsync()).Project!;
        Assert.Equal("forge", EditApp.WithGameVersion(edit.Start, p, "1.20").Loader);
        Assert.True(edit.Save(EditApp.WithGameVersion(edit.Start, p, "26.3")));
        Assert.Equal(("26.3", "fabric"), (session.List.Entries[0].GameVersion, session.List.Entries[0].Loader));
        Assert.Null(session.Cache.Get("Tidy Chests"));
    }
}
