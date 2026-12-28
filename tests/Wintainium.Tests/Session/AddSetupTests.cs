using System.ComponentModel;
using System.Net;
using System.Text;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>Add app with a file that is a setup program (X-36): it is run, and the entry points at what it installed.</summary>
public sealed class AddSetupTests : IDisposable
{
    private const string Base = "https://dl.example/rel/";
    private const string SetupFile = "PrismLauncher-Windows-MSVC-Setup-12.0.0.exe";
    private readonly InstallRig rig;
    private readonly AppList list;

    public AddSetupTests()
    {
        rig = new InstallRig(new FakeHttp()
            .On(Base + SetupFile, _ => Bytes("setup"))
            .On(Base + "Prism-12.0.0.msi", _ => Bytes("msi"))
            .On(Base + "Prism-12.0.0-marked.exe", _ => Bytes("MZ... Nullsoft.NSIS.exehead ..."))
            .On(Base + "Prism-12.0.0-portable.exe", _ => Bytes("MZ... Nullsoft.NSIS.exehead ...")));
        rig.Dir.Write("apps.json", "[]");
        list = AppList.Load(rig.Dir.File("apps.json"), rig.Log);
    }

    public void Dispose() => rig.Dispose();

    private static HttpResponseMessage Bytes(string text) => new(HttpStatusCode.OK) { Content = new ByteArrayContent(Encoding.ASCII.GetBytes(text)) };

    private async Task<AppEntry?> AddAsync(string file, Action<AddPlan>? edit = null, CancellationToken cancel = default)
    {
        var latest = new ReleaseInfo { Tag = "12.0.0", Page = "https://github.com/o/r", Assets = [new ReleaseAsset(file, Base + file)], Notes = "" };
        var flow = new AddApp(rig.Ctx, new Updater(rig.Ctx, list), list, rig.Dir.File("Apps"), (_, _) => Task.FromResult<ReleaseInfo?>(latest));
        AddPlan plan = await flow.PlanAsync(AddApp.ParseSource("PrismLauncher/PrismLauncher")!, cancel: cancel);
        edit?.Invoke(plan);
        return await flow.CarryOutAsync(plan, cancel);
    }

    /// <summary>The setup installs Prism Launcher and lists it, as its real one does.</summary>
    private string InstallsPrism()
    {
        string exe = rig.Dir.File("Programs/PrismLauncher/prismlauncher.exe");
        rig.Shell.OnSetup = () =>
        {
            rig.Dir.Write("Programs/PrismLauncher/prismlauncher.exe", "x");
            rig.Dir.Write("Programs/PrismLauncher/uninstall.exe", "x");
            rig.Installed.Entries.Add(new InstalledProgram("HKCU/PrismLauncher", "Prism Launcher", $"\"{exe}\",0", "", "12"));
        };
        return exe;
    }

    /// <summary>Confirms the program that is selected at the start.</summary>
    private static string? TakeLikely(InstalledQuestion q)
    {
        FoundPrograms found = q.Find();
        Assert.False(found.Sure); // only a known app's usual place is
        return found.Likely is int i ? found.Programs[i] : null;
    }

    [Theory]
    [InlineData(SetupFile, @"^PrismLauncher-Windows-MSVC-Setup-.+\.exe$")]
    [InlineData("Prism-12.0.0.msi", @"^Prism-.+\.msi$")]
    public async Task A_setup_is_run_and_the_installed_app_is_tracked(string file, string asset)
    {
        string exe = InstallsPrism();
        rig.Prompts.Installed = TakeLikely;
        Assert.NotNull(await AddAsync(file));
        AppEntry saved = Assert.Single(AppList.Load(list.FilePath, rig.Log).Entries);
        Assert.Equal(exe, saved.Exe);
        Assert.Equal(["installer", "page"], saved.Update);
        Assert.Equal(asset, saved.Asset);
        Assert.Equal([Path.Combine(rig.Ctx.DownloadDir, file)], rig.Shell.Setups);
        Assert.False(Directory.Exists(rig.Dir.File("Apps"))); // the setup file isn't copied anywhere
    }

    [Fact]
    public async Task Nothing_is_added_when_no_program_is_picked()
    {
        string exe = InstallsPrism();
        Assert.Null(await AddAsync(SetupFile));
        Assert.Empty(list.Entries);
        Assert.True(File.Exists(exe)); // what the setup installed stays
        Assert.Contains(rig.Log.Lines, l => l.Text.StartsWith("  Not adding PrismLauncher.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Saying_no_to_windows_question_adds_nothing()
    {
        rig.Shell.StartFails = new Win32Exception(1223);
        Assert.Null(await AddAsync(SetupFile));
        Assert.Empty(rig.Prompts.Asked);
        Assert.Contains("  Cancelled.", rig.Log.AllText, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(rig.Ctx.DownloadDir));
    }

    [Fact]
    public async Task The_setup_file_itself_is_never_the_app()
    {
        string? why = null;
        rig.Prompts.Installed = q =>
        {
            why = q.Check(Path.Combine(rig.Ctx.DownloadDir, SetupFile));
            return Path.Combine(rig.Ctx.DownloadDir, SetupFile);
        };
        Assert.Null(await AddAsync(SetupFile));
        Assert.Equal("That is the setup file. Pick the app it installed.", why);
    }

    [Fact]
    public async Task A_full_install_folder_does_not_matter_to_a_setup()
    {
        rig.Dir.Write("Apps/PrismLauncher/old.txt", "x");
        InstallsPrism();
        rig.Prompts.Installed = TakeLikely;
        Assert.NotNull(await AddAsync(SetupFile));
        Assert.Equal(["Installed: PrismLauncher"], rig.Prompts.Asked);
    }

    [Fact]
    public async Task The_person_can_say_it_is_the_app_itself()
    {
        await AddAsync(SetupFile, p => p.RunSetup = false);
        Assert.Empty(rig.Shell.Setups);
        Assert.Equal(rig.Dir.File("Apps/PrismLauncher/" + SetupFile), Assert.Single(list.Entries).Exe);
    }

    [Theory]
    [InlineData(0, 1)]
    [InlineData(1, 0)]
    [InlineData(null, 0)]
    public async Task A_file_that_only_looks_like_a_setup_inside_is_asked_about(int? answer, int setups)
    {
        InstallsPrism();
        rig.Prompts.Installed = TakeLikely;
        rig.Prompts.Choices.Enqueue(answer);
        AppEntry? added = await AddAsync("Prism-12.0.0-marked.exe");
        Assert.StartsWith("Prism-12.0.0-marked.exe looks like a setup program.", rig.Prompts.Asked[0], StringComparison.Ordinal);
        Assert.Equal(setups, rig.Shell.Setups.Count);
        Assert.Equal(answer is not null, added is not null);
        Assert.Equal(answer is null ? 0 : 1, Directory.GetFiles(rig.Ctx.DownloadDir).Length);
    }

    [Fact]
    public async Task A_portable_exe_is_not_asked_about()
    {
        await AddAsync("Prism-12.0.0-portable.exe");
        Assert.Empty(rig.Prompts.Asked);
        Assert.Equal(["download", "page"], Assert.Single(list.Entries).Update);
    }

    [Theory]
    [InlineData(SetupFile, true)]
    [InlineData("MyAppSetup.exe", true)]
    [InlineData("app_installer_x64.EXE", true)]
    [InlineData("app.msi", true)]
    [InlineData("app-x64.exe", null)]
    [InlineData("app-setup-portable.exe", false)]
    [InlineData("app-no-install.exe", false)]
    [InlineData("app-setup.zip", false)]
    [InlineData("", false)]
    public void The_name_says_whether_it_is_a_setup(string name, bool? setup) => Assert.Equal(setup, SetupFiles.ByName(name));

    [Fact]
    public async Task Another_file_forgets_the_answer_about_the_first()
    {
        await AddAsync(SetupFile, p =>
        {
            p.RunSetup = false;
            Assert.False(p.IsSetup);
            p.File = p.Release.Files[0];
            Assert.True(p.IsSetup);
            p.RunSetup = false;
            p.Take(new AddRelease(true, new ReleaseInfo { Tag = "13", Assets = [new ReleaseAsset("Prism-Setup-13.exe", Base + "x")] }, ""));
            Assert.True(p.IsSetup);
            p.AlreadyInstalled = true;
        });
    }

    // ---- finding what was installed ----

    private string Exe(string path) => rig.Dir.Write(path, "x");

    private static FoundPrograms Find(InstalledProgram[] before, InstalledProgram[] after, params string[] broad) =>
        InstalledFinder.Find(before, after, ["PrismLauncher"], broad);

    /// <summary>What the setup of Prism Launcher 12.0.0 writes, with the Visual C++ runtime it can install along the way.</summary>
    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void The_entries_of_the_real_prism_setup_lead_to_its_program(bool withIcon)
    {
        string exe = Exe("Programs/PrismLauncher/prismlauncher.exe");
        Exe("Programs/PrismLauncher/prismlauncher_filelink.exe");
        Exe("Programs/PrismLauncher/prismlauncher_updater.exe");
        Exe("Programs/PrismLauncher/uninstall.exe");
        string runtime = Exe("Package Cache/{8bdfe669}/VC_redist.x64.exe");
        var other = new InstalledProgram("o", "Other", Exe("O/other.exe"), "", "");
        FoundPrograms found = Find(
            [other],
            [
                new("vc", "Microsoft Visual C++ v14 Redistributable (x64)", runtime + ",0", "", "14.50"),
                other,
                new("p", "Prism Launcher", withIcon ? exe : "", rig.Dir.File("Programs/PrismLauncher"), "12.0.0"),
                new("Prism Launcher.lnk", "Prism Launcher", withIcon ? exe : "", "", "1"),
            ],
            rig.Dir.File("Programs"));
        Assert.Equal(exe, found.Programs[found.Likely!.Value]);
        Assert.DoesNotContain(runtime, found.Programs);
        Assert.DoesNotContain(other.Program, found.Programs);
        Assert.Equal(withIcon ? 1 : 2, found.Programs.Count); // without an icon, the folder's file link helper is listed too
    }

    [Fact]
    public void An_app_that_was_there_already_is_found_by_its_name()
    {
        InstalledProgram[] same = [new("k", "Prism Launcher 12.0.0", Exe("P/prismlauncher.exe"), "", ""), new("o", "Other", Exe("O/other.exe"), "", "")];
        FoundPrograms found = Find(same, same);
        Assert.Equal([rig.Dir.File("P/prismlauncher.exe")], found.Programs);
        Assert.Equal(0, found.Likely);
    }

    [Fact]
    public void A_plus_in_the_name_is_written_out_in_the_link()
    {
        string exe = Exe("Programs/Notepad++/notepad++.exe");
        FoundPrograms found = InstalledFinder.Find([], [new("k", "Notepad++ (64-bit x64)", exe, "", "1")], ["notepad-plus-plus"], []);
        Assert.Equal([exe], found.Programs);
        Assert.Equal(0, found.Likely);
    }

    [Fact]
    public void What_the_setup_changed_comes_before_an_older_copy()
    {
        var old = new InstalledProgram("a", "Prism Launcher", Exe("Old/prismlauncher.exe"), "", "");
        var link = new InstalledProgram("b", "Prism Launcher", Exe("New/prismlauncher.exe"), "", "1");
        FoundPrograms found = Find([old, link], [old, link with { Stamp = "2" }]);
        Assert.Equal([rig.Dir.File("New/prismlauncher.exe"), rig.Dir.File("Old/prismlauncher.exe")], found.Programs);
        Assert.Equal(0, found.Likely);
    }

    [Fact]
    public void Another_program_that_changed_is_listed_but_not_selected()
    {
        FoundPrograms found = Find([], [new InstalledProgram("b", "Browser", Exe("B/browser.exe"), "", "1")]);
        Assert.Single(found.Programs);
        Assert.Null(found.Likely);
    }

    [Fact]
    public void The_folder_is_searched_when_the_entry_names_no_app()
    {
        Exe("P/app.exe");
        string helper = Exe("P/unins000.exe");
        FoundPrograms found = Find([], [new InstalledProgram("k", "Prism Launcher", helper, rig.Dir.File("P"), "")]);
        Assert.Equal([rig.Dir.File("P/app.exe")], found.Programs);
        Assert.Equal(0, found.Likely);
        Assert.Empty(Find([], [new InstalledProgram("k", "Prism Launcher", helper, rig.Dir.File("P"), "")], rig.Dir.File("P")).Programs);
    }

    [Theory]
    [InlineData("\"/a b/x.exe\",0", "/a b/x.exe")]
    [InlineData("/a/x.exe,-101", "/a/x.exe")]
    [InlineData("/a/x.exe", "/a/x.exe")]
    [InlineData(null, "")]
    public void The_icon_number_and_quotes_are_dropped(string? icon, string exe) => Assert.Equal(exe, InstalledFinder.ProgramIn(icon));
}
