using System.Net;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>Get apps with apps that have their own setup (X-46), and .7z files on a PC without 7-Zip (X-49).</summary>
public sealed class GetAppsSetupTests : IDisposable
{
    private const string Base = "https://dl.example/rel/";
    private static readonly string[] Several = ["7-Zip", "Anvil", "Crow"];
    private static readonly string[] Steps = ["Setup 1 of 2, next is Crow", "", "Setup 2 of 2, the last one"];
    private readonly InstallRig rig;
    private readonly AppList list;
    private bool sevenZip;

    public GetAppsSetupTests()
    {
        rig = new InstallRig(new FakeHttp()
            .On(Base + "Crow12.exe", _ => Bytes()));
        rig.Dir.Write("apps.json", "[]");
        list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
    }

    public void Dispose() => rig.Dispose();

    private static HttpResponseMessage Bytes() => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) };

    /// <summary>Crow's version is in crow.dll, but crow-app.exe opens it, as with Playnite.</summary>
    private GetApps Get()
    {
        string At(string file) => rig.Dir.File(file).Replace("\\", "\\\\", StringComparison.Ordinal);
        string made = $$"""
            [
              { "name": "Crow", "exe": ["{{At("Programs/Crow/crow.dll")}}"], "launch": "{{At("Programs/Crow/crow-app.exe")}}", "source": "github", "repo": "o/crow",
                "update": ["inapp", "page"], "get": { "about": "Caws", "how": "setup", "asset": "^Crow\\d+\\.exe$" } },
              { "name": "7-Zip", "exe": ["{{At("Programs/7-Zip/7zFM.exe")}}"], "source": "github", "repo": "o/7z", "update": ["page"], "asset": "^7z\\d+-x64\\.exe$", "get": { "about": "Packs", "how": "setup" } },
              { "name": "Anvil", "exe": ["C:\\Anvil\\anvil.exe"], "source": "github", "repo": "o/anvil", "update": ["page"], "asset": "^anvil\\.7z$", "get": { "about": "Heavy", "how": "7z" } }
            ]
            """;
        return new GetApps(
            Catalog.Parse(made),
            log =>
            {
                InstallContext ctx = Logging(log);
                return new AddApp(ctx, new Updater(ctx, list), list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(Release("Crow12.exe")));
            },
            rig.Log,
            () => sevenZip);
    }

    private InstallContext Logging(ILog log) => new()
    {
        Http = rig.Ctx.Http,
        Log = log,
        Prompts = rig.Ctx.Prompts,
        Shell = rig.Ctx.Shell,
        Mark = rig.Ctx.Mark,
        Installed = rig.Installed,
        DownloadDir = rig.Ctx.DownloadDir,
        TempDir = rig.Ctx.TempDir,
        EmuDeckData = rig.Ctx.EmuDeckData,
        Delay = rig.Ctx.Delay,
    };

    private static ReleaseInfo Release(string file) => new() { Tag = "12", Assets = [new ReleaseAsset(file, Base + file)] };

    private static KnownApp App(GetApps get, string name) => get.Apps.Single(a => a.Name == name);

    private static string Show(GetApps get) => string.Join(", ", get.Rows().Select(r => $"{r.App.Name}:{r.State}:{r.Note}"));

    [Fact]
    public async Task A_setup_is_run_and_the_usual_program_is_offered()
    {
        rig.Shell.OnSetup = () =>
        {
            rig.Dir.Write("Programs/Crow/crow.dll", "x");
            rig.Dir.Write("Programs/Crow/crow-app.exe", "x");
        };
        FoundPrograms? found = null;
        rig.Prompts.Installed = q => (found = q.Find()).Programs[found.Likely!.Value];
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Crow"));

        Assert.Equal("", r.Problem);
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, "Crow12.exe")], rig.Shell.Setups); // its name doesn't say it's a setup
        Assert.Equal([rig.Dir.File("Programs/Crow/crow-app.exe")], found!.Programs);
        Assert.True(found.Sure); // nobody has to confirm it
        AppEntry e = Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);
        Assert.Equal((rig.Dir.File("Programs/Crow/crow.dll"), rig.Dir.File("Programs/Crow/crow-app.exe")), (e.Exe, e.Launch));
        Assert.Equal(["installer", "page"], e.Update);
        Assert.Equal(@"^Crow\d+\.exe$", e.Asset);
        Assert.False(Directory.Exists(rig.Dir.File("Apps")));
    }

    [Fact]
    public async Task A_setup_that_closes_before_it_is_done_is_waited_for()
    {
        string app = rig.Dir.File("Programs/Crow/crow-app.exe");
        var looks = new List<string?>();
        rig.Prompts.Installed = q =>
        {
            Assert.Empty(q.Find().Programs); // the setup closed, but nothing is there yet
            looks.Add(q.Arrival!.Look());
            rig.Dir.Write("Programs/Crow/crow.dll", "x");
            rig.Dir.Write("Programs/Crow/crow-app.exe", "");
            looks.Add(q.Arrival.Look());
            looks.Add(q.Arrival.Look()); // still empty
            File.WriteAllText(app, "x");
            looks.Add(q.Arrival.Look());
            File.WriteAllText(app, "xx");
            looks.Add(q.Arrival.Look()); // still growing
            looks.Add(q.Arrival.Look());
            return looks[^1];
        };
        GetApps get = Get();
        AppEntry e = (await get.InstallAsync(App(get, "Crow"))).Added!;
        Assert.Equal([null, null, null, null, null, app], looks);
        Assert.Equal(app, e.Launch);
    }

    [Fact]
    public async Task Another_program_can_be_picked_after_a_setup()
    {
        string mine = rig.Dir.Write("Elsewhere/crow.exe", "x");
        rig.Prompts.Installed = _ => mine;
        GetApps get = Get();
        AppEntry e = (await get.InstallAsync(App(get, "Crow"))).Added!;
        Assert.Equal((mine, ""), (e.Exe, e.Launch));
    }

    [Fact]
    public async Task A_setup_that_was_not_finished_adds_nothing()
    {
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Crow")); // the box is closed
        Assert.Null(r.Added);
        Assert.Equal("Skipped Crow. If its setup finished, Scan can add it.", r.Problem);
        Assert.Empty(list.Entries);
    }

    [Fact]
    public async Task Several_setups_say_which_one_it_is()
    {
        KnownApp[] apps = [.. Several.Select(n => App(Get(), n))];
        Assert.Equal(Steps, apps.Select(a => GetApps.SetupStep(apps, a)));
        Assert.Equal("", GetApps.SetupStep(apps[1..], apps[2])); // the only one

        string? shown = null;
        rig.Prompts.Installed = q =>
        {
            shown = q.Step;
            return null;
        };
        GetApps get = Get();
        await get.InstallAsync(App(get, "Crow"), step: "Setup 2 of 2, the last one");
        Assert.Equal("Setup 2 of 2, the last one", shown);
    }

    [Theory]
    [InlineData("", "A,B", false, "Nothing was installed", "Not installed: A, B. Press Try again, or close this window and get them later.")]
    [InlineData("", "A", true, "Cancelled, nothing was installed", "Not installed: A. Press Try again, or close this window and get it later.")]
    [InlineData("A", "", false, "Done, A is installed", "A is in your list now. You can close this window.")]
    [InlineData("A,B", "", false, "Done, 2 apps installed", "They're all in your list now. You can close this window.")]
    [InlineData("A,B,C", "D", false, "Done, 3 of 4 apps installed", "The installed apps are in your list now. Not installed: D. Press Try again, or close this window and get it later.")]
    [InlineData("A", "B,C", true, "Cancelled, 1 of 3 apps installed", "A is in your list now. Not installed: B, C. Press Try again, or close this window and get them later.")]
    public void Outcome_says_how_it_went_and_what_is_next(string added, string missed, bool cancelled, string title, string text) =>
        Assert.Equal((title, text), GetApps.Outcome(added.Split(',', StringSplitOptions.RemoveEmptyEntries), missed.Split(',', StringSplitOptions.RemoveEmptyEntries), cancelled));

    [Fact]
    public void Without_7_Zip_its_apps_can_still_be_selected()
    {
        Assert.Equal("7-Zip:Ready:Opens its own setup, Anvil:Ready:Installs 7-Zip too, Crow:Ready:Opens its own setup", Show(Get()));
        sevenZip = true;
        Assert.Equal("7-Zip:Ready:Opens its own setup, Anvil:Ready:, Crow:Ready:Opens its own setup", Show(Get()));
        sevenZip = false;
        list.Add(new AppEntry { Name = "7-Zip", Source = "github", Repo = "o/7z", Exe = "gone" }); // in the list, yet not found
        Assert.Contains("Anvil:Page:Needs 7-Zip to unpack", Show(Get()), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Nothing_is_downloaded_that_cannot_be_unpacked()
    {
        GetApps get = Get();
        GetResult r = await get.InstallAsync(App(get, "Anvil"));
        Assert.Equal("It needs 7-Zip to unpack, which isn't installed.", r.Problem);
        Assert.Empty(rig.Http.Requests);
    }
}
