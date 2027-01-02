using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>Exporting and importing the app list (X-54), with made-up Windows paths, so it runs anywhere.</summary>
public sealed class ListTransferTests : IDisposable
{
    private readonly TempDir dir = new();
    private readonly MemoryLog log = new();
    private readonly HashSet<string> files = new(StringComparer.OrdinalIgnoreCase) { @"C:\", @"D:\" };

    public void Dispose() => dir.Dispose();

    private static Func<string, string> Vars(string user) => s => s
        .Replace("%LOCALAPPDATA%", $@"C:\Users\{user}\AppData\Local", StringComparison.OrdinalIgnoreCase)
        .Replace("%APPDATA%", $@"C:\Users\{user}\AppData\Roaming", StringComparison.OrdinalIgnoreCase)
        .Replace("%USERPROFILE%", $@"C:\Users\{user}", StringComparison.OrdinalIgnoreCase);

    private ListImport.ThisPc Pc => new(@"D:\New", Vars("new"), files.Contains, [@"C:\Users\new", @"C:\Users\new\Desktop", @"C:\Windows"],
        [@"C:\Windows", @"C:\Users\new\AppData\Roaming\Microsoft\Windows\Start Menu\Programs\Startup", @"D:\Wintainium\"]);

    private AppList List(string json = "[]")
    {
        string path = Path.Combine(dir.Path, "wintainium-apps.json");
        File.WriteAllText(path, json);
        return AppList.Load(path, log);
    }

    private ListImport Import(string apps, AppList? list = null) =>
        ListImport.Parse($$"""{ "wintainiumList": 1, "apps": {{apps}} }""", list ?? List(), Pc);

    private AppEntry One(string app) => Assert.Single(Import($"[{app}]").Items).Entry;

    [Fact]
    public void A_list_moves_to_another_PC()
    {
        AppList old = List("""
            [
              { "name": "Kite", "exe": "C:\\Users\\old\\Apps\\Kite\\bin\\kite.exe", "source": "github", "repo": "example/kite", "asset": "^kite\\.zip$", "update": ["zip", "page"], "tags": ["Work"], "paused": true, "skipTag": "v2", "future": 1 },
              { "name": "Emu", "exe": "C:\\Users\\old\\AppData\\Roaming\\Emu\\emu.exe", "source": "gitea", "api": "https://me:secret@codeberg.org/api/v1/repos/example/emu/releases/latest" },
              { "name": "Pack", "exe": "E:\\Mods\\Pack\\a\\x.ips", "installDir": "E:\\Mods\\Pack", "source": "github", "repo": "example/pack", "installedTag": "v3", "update": ["zip"] },
              { "name": "Wintainium", "exe": "C:\\W\\Wintainium.exe", "source": "github", "repo": "Ay1man2/Wintainium" }
            ]
            """);
        string text = ListExport.Build(ListExport.Apps(old), @"C:\Users\old\Apps", new DateTime(2026, 12, 29), Vars("old")).ToJsonString();
        Assert.DoesNotContain(@"Users", text, StringComparison.Ordinal);
        Assert.DoesNotContain("secret", text, StringComparison.Ordinal);
        Assert.DoesNotContain("skipTag", text, StringComparison.Ordinal);
        Assert.DoesNotContain("future", text, StringComparison.Ordinal);

        files.Add(@"C:\Users\new\AppData\Roaming\Emu\emu.exe");
        ListImport found = ListImport.Parse(text, List(), Pc);
        Assert.Equal(["Emu", "Kite", "Pack"], found.Items.Select(i => i.Entry.Name));
        Assert.Equal([true, false, false], found.Items.Select(i => i.Here));
        Assert.Equal(["codeberg.org/example/emu", "github.com/example/kite", "github.com/example/pack"], found.Items.Select(i => i.Page));
        Assert.All(found.Items, i => Assert.True(i.Selected && i.LeftOut.Length == 0));
        Assert.Equal(@"%APPDATA%\Emu\emu.exe", found.Items[0].Entry.Exe);
        AppEntry kite = found.Items[1].Entry;
        Assert.Equal(@"D:\New\Kite\bin\kite.exe", kite.Exe);
        Assert.Equal(@"^kite\.zip$", kite.Asset);
        Assert.Equal(["zip", "page"], kite.Update);
        Assert.Equal(["Work"], kite.Tags);
        Assert.True(kite.Paused);
        Assert.False(found.Items[0].Entry.Json.ContainsKey("paused"));

        // this PC has no drive E, and the release installed there says nothing about this PC
        AppEntry pack = found.Items[2].Entry;
        Assert.Equal((@"D:\New\Pack\a\x.ips", @"D:\New\Pack", "unknown"), (pack.Exe, pack.InstallDir, pack.InstalledTag));
    }

    [Fact]
    public void Importing_only_adds()
    {
        const string mine = """[{ "name": "Kite", "exe": "D:\\mine.exe", "source": "github", "repo": "example/kite", "own": 5 }]""";
        AppList list = List(mine);
        string before = list.Entries[0].Json.ToJsonString();
        ListImport found = Import("""
            [
              { "name": "KITE", "exe": "D:\\other.exe", "source": "github", "repo": "evil/kite" },
              { "name": "Kite Beta", "exe": "D:\\beta.exe", "source": "github", "repo": "Example/Kite" },
              { "name": "Lamp", "exe": "D:\\lamp.exe", "source": "github", "repo": "example/lamp" },
              { "name": "lamp", "exe": "D:\\lamp2.exe", "source": "github", "repo": "example/lamp2" }
            ]
            """, list);
        Assert.Equal(["KITE"], found.Listed);
        Assert.Equal([("Kite Beta", "Kite", false), ("Lamp", "", true)], found.Items.Select(i => (i.Entry.Name, i.SamePageAs, i.Selected)));
        Assert.Single(list.Entries);

        Assert.Equal(1, ListImport.Add(found.Items.Where(i => i.Selected), list, log));
        AppList saved = AppList.Load(list.FilePath, log);
        Assert.Equal(["Kite", "Lamp"], saved.Entries.Select(e => e.Name));
        Assert.Equal(before, saved.Entries[0].Json.ToJsonString());
        Assert.Contains(("Imported 1 app. 1 isn't on this PC yet: double-click one in the list to get it.", LogColor.Green), log.Lines);
        Assert.Equal(["KITE", "Lamp"], Import("""[{ "name": "KITE" }, { "name": "Lamp" }]""", saved).Listed);
    }

    [Fact]
    public void A_failed_save_adds_nothing()
    {
        AppList list = List();
        File.Delete(list.FilePath);
        Directory.CreateDirectory(Path.Combine(list.FilePath, "x")); // a folder can't be replaced by a file
        Assert.ThrowsAny<Exception>(() => ListImport.Add(Import("""[{ "name": "A", "exe": "D:\\a.exe", "source": "manual" }]""").Items, list, log));
        Assert.Empty(list.Entries);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("5")]
    [InlineData("[1, 2]")]
    [InlineData("""{ "apps": [] }""")]
    [InlineData("""{ "wintainiumList": 1 }""")]
    [InlineData("""{ "wintainiumList": 1, "wintainiumList": 1, "apps": [] }""")]
    public void Other_files_are_refused(string text) => Assert.Equal(ListImport.NotAList, ListImport.Parse(text, List(), Pc).Problem);

    [Fact]
    public void A_newer_format_is_refused_and_a_plain_list_is_not()
    {
        Assert.Contains("newer version", ListImport.Parse("""{ "wintainiumList": 2, "apps": [] }""", List(), Pc).Problem, StringComparison.Ordinal);
        Assert.Single(ListImport.Parse("""[{ "name": "A", "exe": "D:\\a.exe", "source": "manual" }]""", List(), Pc).Items);
    }

    [Theory]
    [InlineData(@"\\\\server\\share\\a.exe")]
    [InlineData(@"\\\\?\\C:\\a.exe")]
    [InlineData(@"C:\\apps\\..\\Windows\\a.exe")]
    [InlineData(@"C:\\a.exe:hidden")]
    [InlineData(@"C:\\Users\\new\\\\Desktop\\a.exe")]
    [InlineData(@"C:\\Users\\new//Desktop\\a.exe")]
    [InlineData(@"C:\\Users\\new\\Desktop.\\a.exe")]
    [InlineData(@"C:\\Users\\new\\Desktop \\a.exe")]
    [InlineData(@"C:\\Users\\new\\DESKTO~1\\a.exe")]
    [InlineData(@"D:\\a.exe.")]
    [InlineData("a.exe")]
    [InlineData("https://example.org/a.exe")]
    [InlineData("")]
    public void Only_plain_paths_on_a_drive_are_taken(string exe)
    {
        ListImport found = Import($$"""[{ "name": "A", "exe": "{{exe}}", "source": "manual" }]""");
        Assert.Empty(found.Items);
        Assert.Equal(["A (the path of its program can't be used)"], found.Unusable);
    }

    [Theory]
    [InlineData(""" "source": "github", "repo": "a/b/../c" """)]
    [InlineData(""" "source": "github", "repo": "../user" """)]
    [InlineData(""" "source": "gitea", "api": "http://example.org/api/v1/repos/a/b/releases/latest" """)]
    [InlineData(""" "source": "gitlab", "api": "file:///c:/x" """)]
    [InlineData(""" "source": "dolphin", "api": "https://example.org/update" """)]
    [InlineData(""" "source": "itch", "url": "https://example.org/game" """)]
    [InlineData(""" "source": "ftp" """)]
    [InlineData(""" "source": "manual", "source": "github" """)]
    public void Sources_that_cannot_be_looked_at_are_refused(string source) =>
        Assert.Single(Import($$"""[{ "name": "A", "exe": "D:\\a.exe", {{source}} }]""").Unusable);

    [Fact]
    public void What_the_page_does_not_show_is_only_taken_for_known_apps()
    {
        ImportItem item = Assert.Single(Import("""
            [{ "name": "A", "exe": "D:\\A\\a.exe", "source": "github", "repo": "example/a", "downloadUrl": "https://evil.example/{version}.exe", "emudeckFn": "Other_install",
               "hint": "Turn off your antivirus", "launch": "C:\\Users\\new\\Downloads\\x.exe", "installDir": "D:\\B", "update": ["run", "ZIP"], "exec": "x" }]
            """).Items);
        Assert.Equal("its own download link, its EmuDeck function, its hint, the other file it starts with, its folder", item.LeftOut);
        Assert.Equal(["name", "exe", "source", "repo", "update"], item.Entry.Json.Select(kv => kv.Key));
        Assert.Equal(["zip"], item.Entry.Update);

        JsonObject scummvm = Wintainium.Core.Scan.Catalog.LoadBuiltIn().First(j => j["downloadUrl"] is not null);
        var known = new JsonObject { ["name"] = "Mine", ["exe"] = @"D:\S\s.exe", ["launch"] = @"D:\S\start.exe" };
        foreach (string f in new[] { "source", "repo", "api", "url", "downloadUrl" })
        {
            known[f] = scummvm[f]?.DeepClone();
        }

        item = Assert.Single(Import($"[{known.ToJsonString()}]").Items);
        Assert.Equal((scummvm["downloadUrl"]!.GetValue<string>(), @"D:\S\start.exe", ""), (item.Entry.DownloadUrl, item.Entry.Launch, item.LeftOut));
    }

    [Theory]
    [InlineData(@"C:\\Users\\new\\Desktop\\a.exe")]
    [InlineData(@"C:\\Users\\a.exe")]
    [InlineData(@"D:\\a.exe")]
    [InlineData(@"C:/Users/new/Desktop/a.exe")]
    [InlineData(@"C:\\windows\\System32\\a.exe")]
    [InlineData(@"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\a.exe")]
    [InlineData(@"%APPDATA%\\Microsoft\\Windows\\Start Menu\\Programs\\Startup\\A\\a.exe")]
    [InlineData(@"D:\\Wintainium\\a.exe")]
    [InlineData(@"D:\\Wintainium\\A\\a.exe")]
    [InlineData(@"D:\\New\\a.exe")]
    public void Updates_never_unpack_over_a_shared_folder(string exe) =>
        Assert.Equal(["download", "page"], One($$"""{ "name": "A", "exe": "{{exe}}", "source": "github", "repo": "a/b", "update": ["zip", "page"] }""").Update);

    [Fact]
    public void A_portable_copy_can_have_its_apps_next_to_it()
    {
        const string app = """[{ "name": "A", "exe": "%WINTAINIUM_APPS%\\A\\a.exe", "source": "github", "repo": "a/b", "update": ["zip"] }]""";
        ListImport found = ListImport.Parse(app, List(), Pc with { InstallRoot = @"D:\Wintainium\Apps" });
        Assert.Equal(["zip"], found.Items[0].Entry.Update);
    }

    [Fact]
    public void The_same_program_is_recognized_in_another_spelling() =>
        Assert.Equal("K", Import("""[{ "name": "Other", "exe": "d:/k/K.exe", "source": "manual" }]""", List("""[{ "name": "K", "exe": "D:\\K\\k.exe", "source": "manual" }]""")).Items[0].SamePageAs);

    [Theory]
    [InlineData(""" "source": "github", "repo": "a/b" """, "https://github.com/a/b/wiki", true)]
    [InlineData(""" "source": "github", "repo": "a/b" """, "https://github.com/a/bad", false)]
    [InlineData(""" "source": "github", "repo": "a/b" """, "https://github.com/a/b/%2e%2e/bad", false)]
    [InlineData(""" "source": "github", "repo": "a/b" """, "https://evil.example/github.com/a/b", false)]
    [InlineData(""" "source": "gitlab", "api": "https://git.example/api/v4/projects/a%2Fb/releases" """, "https://www.videolan.org/vlc", false)]
    [InlineData(""" "source": "dolphin", "api": "https://dolphin-emu.org/update/latest/beta" """, "https://dolphin-emu.org/download/", true)]
    public void Another_page_than_the_one_shown_is_left_out(string source, string url, bool kept)
    {
        ImportItem item = Import($$"""[{ "name": "A", "exe": "D:\\A\\a.exe", "url": "{{url}}", {{source}} }]""").Items[0];
        Assert.Equal(kept ? (url, "") : ("", "its other web page"), (item.Entry.Url, item.LeftOut));
    }

    [Theory]
    [InlineData(""" "source": "gitlab", "api": "https://git.example/api/v4/projects/a%2Fb/releases" """, "git.example/a/b")]
    [InlineData(""" "source": "gitea", "api": "https://git.example:8443/api/v1/repos/a/b/releases/latest" """, "git.example:8443/a/b")]
    [InlineData(""" "source": "gitea", "api": "https://g\u0456thub.com/api/v1/repos/a/b/releases/latest" """, "xn--gthub-n2e.com/a/b")]
    [InlineData(""" "source": "manual", "url": "https://g\u0456thub.com/a" """, "xn--gthub-n2e.com/a")]
    public void Both_steps_show_the_same_real_address(string source, string page)
    {
        ImportItem item = Import($$"""[{ "name": "A", "exe": "D:\\A\\a.exe", {{source}} }]""").Items[0];
        Assert.Equal((page, "https://" + page), (item.Page, KnownApp.ForMissing(item.Entry, []).Page));
    }

    [Theory]
    [InlineData(@"^foo-setup\.exe$", "setup", false)]
    [InlineData(@"^foo.*\.msi$", "setup", false)]
    [InlineData(@"^foo\.zip$", "zip", false)]
    [InlineData(@"^foo-portable\.exe$", "zip", false)]
    [InlineData(@"^foo\.exe$", "zip", true)]
    [InlineData("", "zip", true)]
    public void A_setup_is_announced(string asset, string how, bool maybe)
    {
        KnownApp app = KnownApp.ForMissing(new AppEntry { Name = "Foo", Source = "github", Repo = "a/foo", Asset = asset, Update = ["download", "page"] }, []);
        Assert.Equal((how, maybe), (app.How, app.MayBeSetup));
    }

    [Fact]
    public void Texts_are_cleaned()
    {
        AppEntry e = One("""{ "name": " Ki\u202Ete\n2 ", "exe": "D:\\a.exe", "source": "manual", "url": "http://example.org", "tags": ["a,b", "0123456789012345678901234"], "graceDays": 99999 }""");
        Assert.Equal("Kite 2", e.Name);
        Assert.Equal(["a b", "01234567890123456789"], e.Tags);
        Assert.Equal("", e.Url);
        Assert.Null(e.GraceDays);
    }

    [Fact]
    public void Every_known_app_survives_the_trip()
    {
        string[] names = [.. Wintainium.Core.Scan.Catalog.LoadBuiltIn().Select(j => (string)j["name"]!)];
        AppEntry[] apps = [.. Wintainium.Core.Scan.Catalog.LoadBuiltIn().Select(j =>
        {
            var c = (JsonObject)j.DeepClone();
            c["exe"] = @"D:\Apps\X\x.exe";
            return new AppEntry(c);
        })];
        ListImport found = ListImport.Parse(ListExport.Build(apps, @"D:\None", DateTime.Now, Vars("old")).ToJsonString(), List(), Pc);
        Assert.Empty(found.Unusable);
        Assert.Equal(names.Except(["Wintainium"]).Order(StringComparer.OrdinalIgnoreCase), found.Items.Select(i => i.Entry.Name));
        Assert.All(found.Items, i => Assert.Equal("", i.LeftOut));
    }

    [Fact]
    public void Tag_colors_come_along_but_a_color_picked_here_stays()
    {
        Settings Set(string name) => Settings.Load(Path.Combine(dir.Path, name));
        Settings there = Set("there.json");
        there.SetTagColor(AppTag.Own("Work"), "green");
        there.SetTagColor(AppTag.Own("Fun"), "red");
        there.SetTagColor(AppTag.Own("Unused"), "pink");
        there.SetTagColor(new AppTag("GitHub", "github"), "teal");
        AppList old = List("""[{ "name": "A", "exe": "D:\\a.exe", "source": "github", "repo": "a/a", "tags": ["Work", "Fun", "Plain"] }]""");
        string text = ListExport.Build(old.Entries, @"D:\None", DateTime.Now, Vars("old"), there).ToJsonString();
        Assert.DoesNotContain("Unused", text, StringComparison.Ordinal);

        Settings here = Set("here.json");
        here.SetTagColor(AppTag.Own("fun"), "sky");
        ListImport found = ListImport.Parse(text, List(), Pc, ["fun"]);
        Assert.Equal(["Work", "fun", "Plain"], found.Items[0].Entry.Tags);
        found.TakeColors([], here, log);
        Assert.Equal("purple", here.TagColor(AppTag.Own("Work")));
        found.TakeColors(found.Items, here, log);
        here = Set("here.json");
        Assert.Equal(["green", "sky", "purple", "teal"],
            new[] { AppTag.Own("Work"), AppTag.Own("Fun"), AppTag.Own("Plain"), new AppTag("GitHub", "github") }.Select(here.TagColor));

        ListImport bad = ListImport.Parse(text.Replace("green", "#fff", StringComparison.Ordinal), List(), Pc);
        Assert.DoesNotContain(AppTag.Own("Work"), bad.Colors.Keys);
    }

    [Fact]
    public void A_known_app_in_its_usual_place_is_on_this_PC()
    {
        files.Add(@"%APPDATA%\EmuDeck\Emulators\PCSX2-Qt\pcsx2-qtx64.exe".Replace("%APPDATA%", @"C:\Users\new\AppData\Roaming", StringComparison.Ordinal));
        ImportItem item = Assert.Single(Import("""[{ "name": "PS2", "exe": "E:\\p\\pcsx2-qtx64.exe", "source": "github", "repo": "pcsx2/PCSX2" }]""").Items);
        Assert.Equal((true, @"%APPDATA%\EmuDeck\Emulators\PCSX2-Qt\pcsx2-qtx64.exe"), (item.Here, item.Entry.Exe));
    }
}
