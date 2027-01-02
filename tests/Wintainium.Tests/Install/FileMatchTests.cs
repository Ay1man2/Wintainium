using System.Net;
using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Core.VirusTotal;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>Finding a renamed file (X-55), remembering a picked one (X-56) and leaving files for other systems alone (X-57).</summary>
public sealed class FileMatchTests
{
    private const string Dl = "https://dl.example/";

    private static ReleaseAsset[] Files(params string[] names) => [.. names.Select(n => new ReleaseAsset(n, Dl + n))];

    private static AppEntry App(string rule = "", string name = "Tool", string more = "") =>
        new(JsonNode.Parse($$"""{ "name": "{{name}}", "source": "github", "repo": "o/{{name}}"{{more}} }""")!.AsObject()) { Asset = rule };

    private static FileMatch Find(string rule, params string[] names) => FileMatch.Find(App(rule), Files(names), Architecture.X64);

    // ---- X-55: renamed files ----

    [Theory(DisplayName = "X-65: without a rule, the file called like the app's program is suggested")]
    [InlineData(@"C:\MyTools\Rufus\rufus-4.15.exe", "rufus-4.16.exe")]
    [InlineData(@"C:\MyTools\Rufus\rufus-4.15p.exe", "rufus-4.16p.exe")]
    [InlineData(@"C:\MyTools\Rufus\something.exe", null)]
    public void The_file_named_like_the_program_is_suggested(string exe, string? suggested)
    {
        string[] release = ["rufus-4.16.exe", "rufus-4.16.exe.sig", "rufus-4.16_arm64.exe", "rufus-4.16_arm64.exe.sig", "rufus-4.16p.exe", "rufus-4.16p.exe.sig"];
        var app = new AppEntry { Name = "Rufus", Exe = exe, Update = ["download"] };
        FileMatch m = FileMatch.Find(app, [.. release.Select(n => new ReleaseAsset(n, "https://dl.example/" + n))], Architecture.X64);
        Assert.Equal(suggested, m.Suggested?.Name);
        Assert.Equal(["rufus-4.16.exe", "rufus-4.16_arm64.exe", "rufus-4.16p.exe"], m.Files.Select(a => a.Name));
    }

    [Theory(DisplayName = "X-65: the program's name only counts when an update takes its .exe")]
    [InlineData("zip", "", "yt-dlp_win.zip")]
    [InlineData("installer", "", "yt-dlp-win64-setup.exe")]
    [InlineData("replace", "", "yt-dlp.exe")]
    [InlineData("replace", "^yt-dlp", "yt-dlp.exe")]
    [InlineData("zip", "^yt-dlp", "yt-dlp_win.zip")]
    public void The_programs_name_counts_by_method(string method, string rule, string suggested)
    {
        string[] release = ["yt-dlp.exe", method == "installer" ? "yt-dlp-win64-setup.exe" : "yt-dlp_win.zip"];
        var app = new AppEntry { Name = "yt-dlp", Exe = @"C:\Tools\yt-dlp.exe", Update = [method] };
        if (rule.Length > 0)
        {
            app.Asset = rule;
        }

        Assert.Equal(suggested, FileMatch.Find(app, [.. release.Select(n => new ReleaseAsset(n, "https://dl.example/" + n))], Architecture.X64).Suggested?.Name);
    }

    [Theory(DisplayName = "X-55: a name that differs only in numbers and signs is the same file: '<now>'")]
    [InlineData("7z2605-x64.exe", "26.05", "7z2606-x64.exe", "7z2606.exe", "7z2606-arm64.exe", "7z2606-x64.msi")]
    [InlineData("Colorpicker-Setup-2.2.2.exe", "2.2.2", "Colorpicker.Setup.2.3.0.exe")]
    [InlineData("OpenShellSetup_4_4_196.exe", "v4.4.196", "OpenShellSetup_4_4_198.exe")]
    [InlineData("Kivixa-Setup-0.10.3.exe", "v0.10.3+100030", "Kivixa-Setup-0.10.4.exe")]
    [InlineData("GitExtensions-x64-7.2.0.92-501f831.msi", "v7.2", "GitExtensions-x64-7.2.1.7-0aea2d6df.msi")]
    [InlineData("ffmpeg-n8.1-7-ga3475e2554-win64-lgpl-8.1.zip", "autobuild-2026-09-30", "ffmpeg-n8.1-11-g75d37c499d-win64-lgpl-8.1.zip", "ffmpeg-n8.1-11-g75d37c499d-winarm64-lgpl-8.1.zip")]
    [InlineData("Modelio.Open.Source.5.3.1.-.64.exe", "v5.3.1", "Modelio-Open-Source-5.4.1_64.exe")]
    public void Same_name_apart_from_numbers(string before, string tag, string now, params string[] others)
    {
        FileMatch m = Find(AddApp.AssetPattern(before, tag), [.. others, now]);
        Assert.Equal(FoundBy.SameName, m.By);
        Assert.Equal(now, Assert.Single(m.Files).Name);
    }

    [Theory(DisplayName = "X-55: a really new name is asked about, with the best file suggested")]
    [InlineData("KeePassXC-2.7.12-Win64.msi", "2.7.12", "KeePassXC-2.8.0-x64.msi", "KeePassXC-2.8.0-ARM64.msi", "KeePassXC-2.8.0-x64.msi")]
    [InlineData("Setup.exe", "6.4.1", "XIVLauncher-win-Setup.exe", "XIVLauncher-win-Setup.exe")]
    [InlineData("tool-1.0.zip", "1.0", "Tool_x64.zip", "Tool_x64-setup.exe", "Tool_x64.zip")] // an archive stays an archive
    [InlineData("tool-1.0.zip", "1.0", null, "Tool_x64-setup.exe")] // another kind is offered, not suggested
    [InlineData("mod-1-16x10.zip", "1", null, "mod-2-21x9.zip", "mod-2-32x9.zip")] // screen shapes are no version
    [InlineData("tool-1.0-win32.zip", "1.0", "tool-2.0-win64.zip", "tool-2.0-win64.zip")] // neither is 32 or 64
    public void New_name_is_asked_about(string before, string tag, string? suggested, params string[] now)
    {
        FileMatch m = Find(AddApp.AssetPattern(before, tag), now);
        Assert.Equal(FoundBy.Guess, m.By);
        Assert.Equal(suggested, m.Suggested?.Name);
        Assert.Equal(now.Where(n => !n.Contains("ARM64", StringComparison.Ordinal)).Order(StringComparer.Ordinal), m.Files.Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(suggested ?? m.Files[0].Name, m.Files[0].Name);
    }

    [Fact(DisplayName = "X-55: two files that both have the old name apart from numbers are a question")]
    public void Two_same_names_are_a_question() =>
        Assert.Equal(FoundBy.Guess, Find(@"^app-1\.0-a\.zip$", "app-2.0-a.zip", "app-3.0-a.zip").By);

    [Theory(DisplayName = "X-55: the name behind a rule: '<rule>'")]
    [InlineData(@"^KeePassXC-.+-Win64\.msi$", "KeePassXC-...-Win64.msi")]
    [InlineData(@"^app\ x-[0-9a-f-]+\+\d[\w.]*-[\d.]+\.zip$", "app x-...+...-....zip")]
    [InlineData(@"(?i)^a\d+\.exe$", "a....exe")]
    [InlineData(@"(?i)win64\.7z$", null)]
    [InlineData(@"\.(exe|msi)$", null)]
    [InlineData(@"^a(-b)?\.zip$", null)]
    [InlineData(@"^\w\.zip$", null)]
    [InlineData("^$", null)]
    [InlineData("", null)]
    public void Name_of_a_rule(string rule, string? name) => Assert.Equal(name, FileRules.NameOf(rule, "..."));

    [Fact(DisplayName = "X-55: the question names the app and says what the file was called")]
    public void Question_for_a_new_name()
    {
        var prompts = new FakePrompts();
        var log = new MemoryLog();
        prompts.Choices.Enqueue(0);
        PickedFile got = AssetPicker.Pick(Row(App(@"^Tool-.+-Win64\.msi$"), "Tool-2.0-setup.msi"), prompts, log);
        Assert.Equal("The file for Tool has a new name. Which one is it?: Tool-2.0-setup.msi  (suggested)", Assert.Single(prompts.Asked));
        Assert.Contains("Until now: Tool-...-Win64.msi", log.AllText, StringComparison.Ordinal);
        Assert.Equal(@"^Tool-.+-setup\.msi$", got.NewRule);
    }

    [Fact(DisplayName = "X-55: VirusTotal looks up the renamed file too")]
    public void VirusTotal_follows_the_new_name()
    {
        AppRow row = Row(App(@"^Tool_1_0\.zip$"), "Tool-2.0.zip", "Tool-2.0-lite.zip");
        row.Take(With(row, [.. row.Assets.Select(a => a with { Digest = "sha256:" + new string('a', 64) })]));
        Assert.Equal("Tool-2.0.zip", Assert.Single(ReportFiles.Of(row)).Name);
    }

    // ---- X-57: files for other systems ----

    [Theory(DisplayName = "X-57: for another system: '<name>'")]
    [InlineData("App-2-mac.dmg", true)]
    [InlineData("App-2.0-mac.zip", true)]
    [InlineData("app-linux64.zip", true)]
    [InlineData("app-osx-x64.zip", true)]
    [InlineData("app-1.0.AppImage", true)]
    [InlineData("App.Setup.0.16.3-arm64.exe", true)]
    [InlineData("BraveSetupArm64.exe", true)]
    [InlineData("ffmpeg-winarm64.zip", true)]
    [InlineData("7z2606-arm.exe", true)]
    [InlineData("App-win32-arm64-2.0.zip", true)]
    [InlineData("App-2.0-arm64-win32.zip", true)]
    [InlineData("App-win32-armv7l-2.0.zip", true)]
    [InlineData("App-win32-x64-2.0.zip", false)]
    [InlineData("App-win32-2.0.zip", false)]
    [InlineData("App-win32-ia32-2.0.zip", false)]
    [InlineData("tool_x64_x86_arm64.exe", false)]
    [InlineData("gcc-arm-none-eabi.zip", false)]
    [InlineData("app-win-mac.zip", false)]
    [InlineData("android-tools-setup.exe", false)]
    [InlineData("app-1.0.zip", false)]
    [InlineData("app-1.0.jar", false)]
    [InlineData("darwinia-1.0.zip", false)]
    [InlineData("macro-tool.zip", false)]
    public void For_another_system(string name, bool other) => Assert.Equal(other, FileSystems.IsForAnother(name, Architecture.X64));

    [Fact(DisplayName = "X-57: ARM files fit an ARM PC, and an app's own name doesn't count")]
    public void Own_name_and_own_pc()
    {
        Assert.False(FileSystems.IsForAnother("app-arm64.exe", Architecture.Arm64));
        Assert.True(FileSystems.IsForAnother("app-mac.zip", Architecture.Arm64));
        Assert.False(FileSystems.IsForAnother("Android-Mirror-1.0.zip", Architecture.X64, "Android Mirror"));
        Assert.True(FileSystems.IsForAnother("Android-Mirror-1.0-linux.zip", Architecture.X64, "Android Mirror"));
    }

    [Theory(DisplayName = "X-57: a file for another system is never taken by itself")]
    [InlineData("", "App-2-mac.dmg")]
    [InlineData("^App-.+\\.zip$", "App-2.0-mac.zip")]
    [InlineData("^App-.+\\.exe$", "App-2.0-arm64.exe", "App-2.0-arm64.exe.sha256")]
    [InlineData("^gone$", "App-2.0-linux.zip", "App-2.0.dmg")]
    public void Not_taken(string rule, params string[] names) => Assert.Empty(Find(rule, names).Files);

    [Fact(DisplayName = "X-57: next to a Windows file, the rule finds that one without asking")]
    public void Windows_file_next_to_others() =>
        Assert.Equal("App-2.0.zip", Assert.Single(Find(@"^App-.+\.zip$", "App-2.0-mac.zip", "App-2.0.zip", "App-2.0-arm64.zip").Files).Name);

    [Theory(DisplayName = "X-57: App-win32-arm64 isn't taken on an x64 PC")]
    [InlineData("")]
    [InlineData(@"^App-win32-.+\.zip$")]
    public void Win32_arm64_is_not_taken(string rule)
    {
        Assert.Empty(Find(rule, "App-win32-arm64-2.0.zip").Files);
        Assert.Single(FileMatch.Find(App(rule), Files("App-win32-arm64-2.0.zip"), Architecture.Arm64).Files);
    }

    [Theory(DisplayName = "X-57: sources or symbols left alone by the filter aren't taken")]
    [InlineData("App-2.0-mac.zip", "App-2.0-src.zip")]
    [InlineData("App-2.0-arm64.zip", "App-2.0-symbols.zip")]
    [InlineData("App-2.0-mac.zip", "App-source-code-2.0.zip")]
    [InlineData("App-2.0-mac.zip", "App-2.0-pdb-x64.zip")]
    public void Spare_archives_are_not_taken(params string[] names)
    {
        Assert.Empty(Find(@"^App-.+\.zip$", names).Files);

        // with the program next to them it is offered, and they aren't
        FileMatch m = Find(@"^App-.+\.zip$", [.. names, "App-setup.exe"]);
        Assert.Equal(FoundBy.Guess, m.By);
        Assert.Equal("App-setup.exe", Assert.Single(m.Files).Name);
    }

    [Fact(DisplayName = "X-57: neither is a checksum, and a debug build is asked about")]
    public void Other_spare_files_are_not_taken()
    {
        Assert.Empty(Find("^App-", "App-2.0-mac.zip", "App-2.0-mac.zip.sha256").Files);
        Assert.Equal(FoundBy.Guess, Find("^App-", "App-2.0-arm64.exe", "App-2.0-debug.exe").By);
    }

    [Theory(DisplayName = "X-57: a rule for sources, and an app named so, still get them")]
    [InlineData("App", @"^App-.+-src\.zip$", "App-2.0-src.zip")]
    [InlineData("Engine Source", @"^Engine-Source-.+\.zip$", "Engine-Source-2.0.zip")]
    [InlineData("Android Mirror", @"^Android-Mirror-.+\.zip$", "Android-Mirror-2.0.zip")]
    [InlineData("Modelio", @"^Modelio.+\.zip$", "Modelio.Open.Source.5.4.1.zip")]
    public void Meant_sources_are_kept(string name, string rule, string file)
    {
        AppEntry app = App(rule, name);
        ReleaseAsset[] files = Files(file, file.Replace(".zip", "-mac.zip", StringComparison.Ordinal).Replace("-src-mac", "-mac", StringComparison.Ordinal));
        FileMatch m = FileMatch.Find(app, files, Architecture.X64);
        Assert.Equal(FoundBy.Rule, m.By);
        Assert.Equal(file, Assert.Single(m.Files).Name);
        Assert.False(FileSystems.NothingForThisPc(app, files, Architecture.X64));
    }

    [Fact(DisplayName = "X-57: a rule that asks for such a file, and a mod, still get it")]
    public void Meant_files_are_kept()
    {
        Assert.Equal("App-2.0-mac.zip", Assert.Single(Find(@"^App-.+-mac\.zip$", "App-2.0-mac.zip").Files).Name);
        Assert.Equal("App-2.0-arm64.exe", Assert.Single(Find(@"^App-.+-arm64\.exe$", "App-2.0-arm64.exe").Files).Name);
        AppEntry mod = App(more: """, "installedTag": "v1" """);
        Assert.Single(FileMatch.Find(mod, Files("textures-android.zip"), Architecture.X64).Files);
    }

    [Theory(DisplayName = "X-57: 'no Windows file' only when all programs are for other systems")]
    [InlineData(true, "App.dmg")]
    [InlineData(true, "App-mac.zip", "App.AppImage", "SHA256SUMS", "app-1.0.tar.gz", "latest-mac.yml")]
    [InlineData(true, "App-2.0.dmg", "App-2.0-src.zip", "App-2.0-symbols.7z")]
    [InlineData(true, "App-win32-arm64-2.0.zip")]
    [InlineData(false, "App-2.0.dmg", "App-2.0-debug.exe")]
    [InlineData(false, "App-2.0-src.zip")]
    [InlineData(false)] // the download may be elsewhere
    [InlineData(false, "SHA256SUMS", "app-1.0.tar.gz")]
    [InlineData(false, "App.dmg", "App-1.0.zip")]
    [InlineData(false, "App.dmg", "App.jar")]
    [InlineData(false, "App.dmg", "App-setup.exe")]
    public void Nothing_for_this_pc(bool nothing, params string[] names) =>
        Assert.Equal(nothing, FileSystems.NothingForThisPc(App(), Files(names), Architecture.X64));

    [Theory(DisplayName = "X-57: a newer release without a Windows file isn't an UPDATE")]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a" }""", "2.0", Statuses.NoWindowsFile)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a", "update": ["inapp"] }""", "2.0", Statuses.NoWindowsFile)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a", "update": ["emudeck", "page"] }""", "2.0", Statuses.NoWindowsFile)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a" }""", "1.0", Statuses.UpToDate)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a", "skipTag": "v2.0" }""", "2.0", Statuses.Skipped)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a", "downloadUrl": "https://dl.example/{version}.zip" }""", "2.0", Statuses.Update)]
    [InlineData("""{ "name": "A", "source": "github", "repo": "o/a", "installedTag": "v1.0" }""", "2.0", Statuses.Update)]
    public void Status_without_a_windows_file(string entry, string tag, string status)
    {
        var app = new AppEntry(JsonNode.Parse(entry)!.AsObject());
        var release = new ReleaseInfo { Tag = "v" + tag, Date = DateTime.UtcNow, Assets = Files("A-mac.dmg") };
        AppRow row = StatusEngine.BuildRow(app, new LookupResult { Release = release }, new ExeInfo(true, "1.0", DateTime.UtcNow.AddDays(-60)), 3, goldSelf: true);
        Assert.Equal(status, row.Status);
    }

    [Fact(DisplayName = "X-57: such a row counts as nothing to do")]
    public void Row_without_a_windows_file()
    {
        AppRow row = Row(App(), "App.dmg");
        row = With(row, row.Assets, Statuses.NoWindowsFile);
        Assert.False(RowViews.IsVisible(row, "", onlyUpdates: true));
        (string text, StatusSummary.Tone tone) = StatusSummary.For([row], new DateTime(2026, 12, 29, 9, 5, 0));
        Assert.Equal("1 without a Windows file  -  1 apps  -  checked 09:05", text);
        Assert.Equal(StatusSummary.Tone.Good, tone);
        var prompts = new FakePrompts();
        Assert.False(RowActions.ConfirmUpdate(row, prompts));
        Assert.Equal("The latest release of Tool has no Windows file. Run its update anyway?", Assert.Single(prompts.Asked));
    }

    // ---- X-56: the answer is remembered ----

    [Theory(DisplayName = "X-56: a picked file is remembered once the update worked")]
    [InlineData("download", true, true)]
    [InlineData("installer", true, true)]
    [InlineData("installer", false, false)] // the setup was cancelled
    public async Task Picked_file_is_remembered(string method, bool yes, bool saved)
    {
        using var rig = new InstallRig(Http());
        (AppList list, AppRow row) = Listed(rig, "");
        rig.Prompts.Choices.Enqueue(1);
        rig.Prompts.Setup = _ => yes ? SetupAnswer.Updated : SetupAnswer.NotUpdated;
        await new Updater(rig.Ctx, list).InvokeMethodAsync(row, method, yes: false);
        string rule = AppList.Load(rig.Dir.File("wintainium-apps.json"), rig.Log).Find("Tool")!.Asset;
        Assert.Equal(saved ? @"^Tool-.+-setup\.exe$" : "", rule);
        Assert.Equal(saved, rig.Log.AllText.Contains("right-click it and choose Edit", StringComparison.Ordinal));
        if (saved)
        {
            // the next release is found without asking
            Assert.Equal("Tool-3.0-setup.exe", Assert.Single(Find(rule, "Tool-3.0-setup.exe", "Tool-3.0-portable.exe").Files).Name);
        }
    }

    [Fact(DisplayName = "X-56: nothing is saved when nobody was asked, or the question was cancelled")]
    public async Task Nothing_to_remember()
    {
        using var rig = new InstallRig(Http());
        (AppList list, AppRow row) = Listed(rig, "setup");
        string before = File.ReadAllText(rig.Dir.File("wintainium-apps.json"));
        Assert.Equal(UpdateResult.Done, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "download", yes: false));
        Assert.Empty(rig.Prompts.Asked);
        (list, row) = Listed(rig, "");
        before = File.ReadAllText(rig.Dir.File("wintainium-apps.json"));
        rig.Prompts.Choices.Enqueue(null);
        Assert.Equal(UpdateResult.NotDone, await new Updater(rig.Ctx, list).InvokeMethodAsync(row, "download", yes: false));
        Assert.Equal(before, File.ReadAllText(rig.Dir.File("wintainium-apps.json")));
    }

    private static FakeHttp Http() =>
        new FakeHttp().On(Dl + "Tool-2.0-setup.exe", _ => new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2, 3]) });

    private static (AppList List, AppRow Row) Listed(InstallRig rig, string rule)
    {
        rig.Dir.Write("wintainium-apps.json", $$"""[ { "name": "Tool", "exe": "", "source": "github", "repo": "o/tool", "asset": "{{rule}}" } ]""");
        AppList list = AppList.Load(rig.Dir.File("wintainium-apps.json"), rig.Log);
        return (list, Row(list.Find("Tool")!, "Tool-2.0-portable.exe", "Tool-2.0-setup.exe"));
    }

    private static AppRow Row(AppEntry app, params string[] names) => new()
    {
        Entry = app,
        Status = Statuses.Update,
        Installed = "1.0",
        Latest = "v2.0",
        LatestTag = "v2.0",
        Released = "2026-12-01",
        Methods = ["download", "page"],
        Page = "https://gh/tool",
        Exe = "",
        Assets = Files(names),
    };

    private static AppRow With(AppRow r, IReadOnlyList<ReleaseAsset> assets, string status = Statuses.Update) => new()
    {
        Entry = r.Entry, Status = status, Installed = r.Installed, Latest = r.Latest, LatestTag = r.LatestTag,
        Released = r.Released, Methods = r.Methods, Page = r.Page, Exe = r.Exe, Assets = assets,
    };
}
