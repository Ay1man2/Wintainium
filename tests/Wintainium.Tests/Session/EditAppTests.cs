using System.Text.Json.Nodes;
using Wintainium.Core;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

public sealed class EditAppTests : IDisposable
{
    private static readonly ReleaseAsset[] TwoFiles =
    [
        new("a-1.2.0-linux.tar.gz", "https://example.org/a-1.2.0-linux.tar.gz"),
        new("a-1.2.0-win-x64.zip", "https://example.org/a-1.2.0-win-x64.zip"),
    ];

    private readonly TempDir dir = new();
    private readonly FakeHttp http = new();
    private readonly HttpClient client;
    private readonly MemoryLog log = new();
    private AppSession? session;

    public EditAppTests() => client = http.Client();

    public void Dispose()
    {
        session?.Dispose();
        client.Dispose();
        http.Dispose();
        dir.Dispose();
    }

    private static string Esc(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);

    /// <summary>The Edit window's work for the entry given as JSON; a second app, "Other", is in the list too.</summary>
    private EditApp Open(string entryJson, IReadOnlyList<ReleaseAsset>? assets = null, string tag = "v1.2.0", IEnumerable<string>? broad = null)
    {
        dir.Write("wintainium-apps.json", $"[ {entryJson}, {{ \"name\": \"Other\", \"exe\": \"o.exe\", \"source\": \"manual\" }} ]");
        dir.Write("wintainium-cache.json", """
            { "A": { "Tag": "v1.2.0", "Fetched": "2026-12-01T00:00:00Z" }, "Unused": { "Tag": "v9", "Fetched": "2026-12-01T00:00:00Z" } }
            """);
        session?.Dispose();
        session = AppSession.Open(dir.Path, log, new FakeProtector(), client);
        AppEntry e = session.List.Entries[0];
        var row = new AppRow
        {
            Entry = e,
            Status = Statuses.UpToDate,
            Installed = "1.0",
            Latest = tag,
            LatestTag = tag,
            Released = "",
            Methods = InPlace.Methods(e, assets ?? [], () => []),
            Page = "",
            Exe = e.ExpandedExe,
            Assets = assets ?? [],
        };
        return new EditApp(session, row, broad ?? []);
    }

    /// <summary>A GitHub app "A" with its program in Apps/A, plus extra fields.</summary>
    private EditApp OpenA(string more = "", IReadOnlyList<ReleaseAsset>? assets = null, IEnumerable<string>? broad = null) =>
        Open($$"""{ "name": "A", "custom": 1, "exe": "{{Esc(dir.Write("Apps/A/a.exe", "x"))}}", "source": "github", "repo": "o/a"{{more}} }""", assets, broad: broad);

    private JsonObject Saved() => JsonNode.Parse(File.ReadAllText(dir.File("wintainium-apps.json")))!.AsArray()[0]!.AsObject();

    private ReleaseCache SavedCache() => ReleaseCache.Load(dir.File("wintainium-cache.json"));

    [Fact]
    public void Only_changed_fields_are_written_and_the_order_stays()
    {
        EditApp edit = OpenA(""", "graceDays": "5", "update": ["download", "page"], "asset": "x$", "extra": { "b": [1] }""");
        Assert.True(edit.Save(edit.Start with { Methods = ["page", "download"] }));

        JsonObject saved = Saved();
        Assert.Equal(["name", "custom", "exe", "source", "repo", "graceDays", "update", "asset", "extra"], saved.Select(kv => kv.Key));
        Assert.Equal("""["page","download"]""", saved["update"]!.ToJsonString());
        Assert.Equal("\"5\"", saved["graceDays"]!.ToJsonString());
        Assert.Equal("""{"b":[1]}""", saved["extra"]!.ToJsonString());
        Assert.True(File.Exists(dir.File("wintainium-apps.json.bak")));
    }

    [Fact]
    public void Nothing_changed_writes_nothing()
    {
        EditApp edit = OpenA();
        string before = File.ReadAllText(dir.File("wintainium-apps.json"));
        Assert.False(edit.Save(edit.Start with { Name = " A " }));
        Assert.Equal(before, File.ReadAllText(dir.File("wintainium-apps.json")));
        Assert.False(File.Exists(dir.File("wintainium-apps.json.bak")));
    }

    [Fact]
    public void Renaming_moves_the_saved_lookup()
    {
        EditApp edit = OpenA();
        Assert.True(edit.Save(edit.Start with { Name = " Unused " }));

        Assert.Equal("Unused", Saved()["name"]!.GetValue<string>());
        ReleaseCache cache = SavedCache();
        Assert.Null(cache.Get("A"));
        Assert.Equal("v1.2.0", cache.Get("Unused")!.Release.Tag);
        Assert.Equal(1, cache.Count);
    }

    [Fact]
    public void Renaming_only_the_letter_case_keeps_the_saved_lookup()
    {
        EditApp edit = OpenA();
        Assert.True(edit.Save(edit.Start with { Name = "a" }));
        Assert.Equal("a", Saved()["name"]!.GetValue<string>());
        Assert.Equal("v1.2.0", SavedCache().Get("a")!.Release.Tag);
    }

    [Fact]
    public void Renaming_one_of_two_apps_with_the_same_name_leaves_the_lookup_to_the_other()
    {
        EditApp edit = OpenA();
        session!.List.Add(new AppEntry { Name = "a" });
        Assert.True(edit.Save(edit.Start with { Name = "Unused" }));
        Assert.Equal("v1.2.0", SavedCache().Get("A")!.Release.Tag);
        Assert.Null(SavedCache().Get("Unused"));
    }

    [Fact]
    public void Name_must_be_there_and_not_taken()
    {
        EditApp edit = OpenA();
        Assert.Equal("The app needs a name.", edit.Check(edit.Start with { Name = "  " }));
        Assert.Equal("Another app is already called OTHER.", edit.Check(edit.Start with { Name = "OTHER" }));
        Assert.False(edit.Save(edit.Start with { Name = "OTHER" }));
        Assert.Equal("A", Saved()["name"]!.GetValue<string>());
    }

    [Fact]
    public void Following_other_releases_is_saved_and_drops_the_saved_lookup()
    {
        EditApp edit = OpenA();
        Assert.Equal(Follow.Stable, edit.Start.Follow);
        Assert.True(edit.Save(edit.Start with { Follow = Follow.Prereleases }));
        Assert.True(Saved()["prerelease"]!.GetValue<bool>());
        Assert.False(Saved().ContainsKey("tag"));
        Assert.Null(SavedCache().Get("A"));
    }

    [Fact]
    public void Rolling_tag_is_saved_and_cleared()
    {
        EditApp edit = OpenA(""", "prerelease": true, "skipTag": "v2" """);
        Assert.Equal(Follow.Prereleases, edit.Start.Follow);
        Assert.Equal("Pick the rolling tag to follow, or another kind of release.", edit.Check(edit.Start with { Follow = Follow.Tag }));
        Assert.True(edit.Save(edit.Start with { Follow = Follow.Tag, Tag = "nightly" }));
        Assert.Equal("nightly", Saved()["tag"]!.GetValue<string>());
        Assert.False(Saved().ContainsKey("skipTag")); // it was one of the pre-releases

        EditApp again = OpenA(""", "prerelease": true, "tag": "nightly" """);
        Assert.Equal(Follow.Tag, again.Start.Follow);
        Assert.True(again.Save(again.Start with { Follow = Follow.Stable }));
        Assert.Equal(["name", "custom", "exe", "source", "repo"], Saved().Select(kv => kv.Key));
    }

    [Fact]
    public void Files_are_offered_best_first_and_saved_as_a_pattern()
    {
        EditApp edit = OpenA(assets: TwoFiles);
        IReadOnlyList<FileChoice> files = edit.Files(edit.Start, edit.Known(edit.Start));
        Assert.Equal([EditApp.AskForFile, "a-1.2.0-win-x64.zip", "a-1.2.0-linux.tar.gz"], files.Select(f => f.Label));
        Assert.Equal(AddApp.AssetPattern("a-1.2.0-win-x64.zip", "v1.2.0"), files[1].Asset);

        Assert.True(edit.Save(edit.Start with { Asset = files[1].Asset }));
        Assert.Equal(files[1].Asset, Saved()["asset"]!.GetValue<string>());
        Assert.Matches(files[1].Asset, "a-1.3.0-win-x64.zip");
    }

    [Theory]
    [InlineData("Foo-2.0.0.zip", "Foo-2.0.0-arm64.zip", "Foo-2.1.0.zip", "Foo-2.1.0-arm64.zip")]
    [InlineData("Foo-2.0.0b.zip", "Foo-2.0.0b-arm64.zip", "Foo-2.1.0b.zip", "Foo-2.1.0b-arm64.zip")]
    [InlineData("Foo-2.0.0-arm64.zip", "Foo-2.0.0.zip", "Foo-2.1.0-arm64.zip", "Foo-2.1.0.zip")]
    [InlineData("foo-nightly-20261224-win.zip", "foo-nightly-20261224-linux.zip", "foo-nightly-20270103-win.zip", "foo-nightly-20270103-linux.zip")]
    [InlineData("foo-2026-12-24-win.zip", "foo-2026-12-24-mac.zip", "foo-2027-01-03-win.zip", "foo-2027-01-03-mac.zip")]
    [InlineData("foo-a1b2c3d-win.zip", "foo-a1b2c3d-mac.zip", "foo-9f8e7d6-win.zip", "foo-9f8e7d6-mac.zip")]
    [InlineData("foo-x86_64.zip", "foo-arm64.zip", "foo-x86_64.zip", "foo-x86_32.zip")]
    public void A_picked_file_is_the_only_one_its_pattern_finds(string picked, string other, string next, string nextOther)
    {
        EditApp edit = OpenA(assets: [new(other, "https://example.org/1"), new(picked, "https://example.org/2")]);
        ReleaseInfo release = edit.Known(edit.Start)! with { Tag = picked.StartsWith("Foo", StringComparison.Ordinal) ? "v2.0.0" : "nightly" };
        EntryForm form = edit.Start with { Asset = edit.Files(edit.Start, release).Single(f => f.Label == picked).Asset };

        Assert.Equal(picked, edit.Files(form, release).Single(f => f.Asset == form.Asset).Label);
        Assert.Equal("", edit.FileNote(form, release));
        Assert.Matches("(?i)" + form.Asset, next);
        Assert.DoesNotMatch("(?i)" + form.Asset, nextOther);
    }

    [Fact]
    public void A_pattern_that_finds_one_file_is_shown_as_that_file()
    {
        EditApp edit = OpenA(""", "asset": "(?i)win.*\\.zip$" """, TwoFiles);
        IReadOnlyList<FileChoice> files = edit.Files(edit.Start, edit.Known(edit.Start));
        Assert.Equal("a-1.2.0-win-x64.zip", files.Single(f => f.Asset == edit.Start.Asset).Label);
        Assert.Equal(3, files.Count);
    }

    [Theory]
    [InlineData("^a-", "")] // the Linux one is never taken
    [InlineData("nothing", "The file has a new name in the latest release, so you will be asked which one it is.")]
    public void A_pattern_that_does_not_find_one_file_stays_on_offer(string pattern, string note)
    {
        EditApp edit = OpenA($", \"asset\": \"{pattern}\"", TwoFiles);
        ReleaseInfo? release = edit.Known(edit.Start);
        Assert.Contains(new FileChoice($"Files that match: {pattern}", pattern), edit.Files(edit.Start, release));
        Assert.Equal(note, edit.FileNote(edit.Start, release));

        // also after another file was picked, so the old rule can be taken back
        EntryForm other = edit.Start with { Asset = edit.Files(edit.Start, release)[^1].Asset };
        Assert.Contains(edit.Files(other, release), f => f.Asset == pattern);
    }

    [Theory(DisplayName = "X-55, X-57: Edit says what an update would do")]
    [InlineData("^a-", "2 files of the latest release match, so you will be asked which one.", "a-1.2.0-x64.zip", "a-1.2.0-x64-lite.zip")]
    [InlineData("^a_1\\.1_x64\\.zip$", "", "a-1.2.0-x64.zip", "a-1.2.0-arm64.zip")]
    [InlineData("^a-.+-x64\\.zip$", "The latest release has no file for this PC, so updates would open the release page.", "a-1.2.0-mac.zip")]
    public void Note_says_what_an_update_would_do(string pattern, string note, params string[] names)
    {
        EditApp edit = OpenA(assets: [.. names.Select(n => new ReleaseAsset(n, "https://example.org/" + n))]);
        Assert.Equal(note, edit.FileNote(edit.Start with { Asset = pattern }, edit.Known(edit.Start)));
    }

    [Theory(DisplayName = "X-55: Edit follows the whole entry, as an update does")]
    [InlineData(""", "installedTag": "v1" """, "", "textures-android.zip")] // a mod
    [InlineData(""", "downloadUrl": "https://dl.example/a.zip" """, "", "a-mac.dmg")] // the files aren't used
    [InlineData(""", "repo": "o/android-mirror" """, "", "android-mirror-1.0.zip")] // a system word in the repo's name
    [InlineData("", "The latest release has no file for this PC, so updates would open the release page.", "textures-android.zip")]
    public void Note_uses_the_whole_entry(string more, string note, string file)
    {
        string exe = Esc(dir.Write("Apps/A/a.exe", "x"));
        string repo = more.Contains("repo", StringComparison.Ordinal) ? "" : """, "repo": "o/a" """;
        EditApp edit = Open($$"""{ "name": "A", "exe": "{{exe}}", "source": "github"{{repo}}{{more}} }""", [new(file, "https://example.org/1")]);
        ReleaseInfo release = new() { Tag = "v2", Assets = [new(file, "https://example.org/1")] };
        Assert.Equal(note, edit.FileNote(edit.Start, release));
    }

    [Fact]
    public void Zip_install_with_a_file_that_is_no_archive_is_pointed_out()
    {
        EditApp edit = OpenA(""", "update": ["zip"], "asset": "linux" """, TwoFiles);
        Assert.Equal("Zip install needs a .zip or .7z file.", edit.FileNote(edit.Start, edit.Known(edit.Start)));
        Assert.Equal("", edit.FileNote(edit.Start with { Methods = ["download"] }, edit.Known(edit.Start)));
        Assert.Equal("", edit.FileNote(edit.Start with { Asset = "" }, edit.Known(edit.Start)));
    }

    [Fact]
    public async Task Files_of_the_followed_tag_are_looked_up_once()
    {
        http.OnJson("https://api.github.com/repos/o/a/releases/tags/nightly", """
            { "tag_name": "nightly", "assets": [ { "name": "n.zip", "browser_download_url": "https://github.com/o/a/n.zip" } ] }
            """);
        EditApp edit = OpenA(assets: TwoFiles);
        EntryForm tag = edit.Start with { Follow = Follow.Tag, Tag = "nightly" };
        Assert.Null(edit.Known(tag));
        (ReleaseInfo? found, string? problem) = await edit.LookUpAsync(tag);
        Assert.Null(problem);
        Assert.Equal([EditApp.AskForFile, "n.zip"], edit.Files(tag, found).Select(f => f.Label));

        int asked = http.Requests.Count;
        await edit.LookUpAsync(tag);
        await edit.LookUpAsync(edit.Start);
        Assert.Equal(asked, http.Requests.Count);
        Assert.False(session!.List.Entries[0].Json.ContainsKey("tag"));
    }

    [Fact]
    public async Task Failed_lookups_say_why()
    {
        EditApp edit = OpenA();
        (ReleaseInfo? release, string? problem) = await edit.LookUpAsync(edit.Start);
        Assert.Null(release);
        Assert.False(string.IsNullOrEmpty(problem));
        (IReadOnlyList<string> tags, string? why) = await edit.TagsAsync();
        Assert.Empty(tags);
        Assert.False(string.IsNullOrEmpty(why));
    }

    [Fact]
    public async Task Tags_come_from_the_releases_without_drafts()
    {
        http.OnJson("https://api.github.com/repos/o/a/releases?per_page=100", """
            [ { "tag_name": "v2" }, { "tag_name": "v3", "draft": true }, { "tag_name": "nightly" }, { } ]
            """);
        EditApp edit = OpenA();
        Assert.Equal(["v2", "nightly"], (await edit.TagsAsync()).Tags);
    }

    [Fact]
    public void Grace_days_are_saved_as_a_number_and_default_removes_them()
    {
        EditApp edit = OpenA(""", "graceDays": 4""");
        IReadOnlyList<GraceChoice> days = edit.GraceDays(edit.Start);
        Assert.Equal(new GraceChoice("Default (3 days)", null), days[0]);
        Assert.Equal([1, 2, 3, 4, 5], days.Skip(1).Take(5).Select(d => d.Days!.Value));
        Assert.True(edit.Save(edit.Start with { GraceDays = 14 }));
        Assert.Equal("14", Saved()["graceDays"]!.ToJsonString());

        EditApp again = OpenA(""", "graceDays": 4""");
        Assert.True(again.Save(again.Start with { GraceDays = null }));
        Assert.False(Saved().ContainsKey("graceDays"));
    }

    [Fact]
    public void Methods_in_use_come_first_then_the_ones_the_app_could_use()
    {
        EditApp edit = OpenA(""", "update": ["page", "mystery", "download"]""");
        IReadOnlyList<MethodChoice> all = edit.Methods();
        Assert.Equal(["page", "mystery", "download", "zip", "installer", "replace", "inapp"], all.Select(m => m.Method));
        Assert.Equal([true, false, false, false, false, false, false], all.Select(m => m.First));
        Assert.Equal("mystery", all[1].Label);
        Assert.Equal("Pick a way to update.", edit.Check(edit.Start with { Methods = [] }));
    }

    [Fact]
    public void Replace_is_offered_for_an_exe_with_release_files()
    {
        Assert.Contains(OpenA().Methods(), m => m is { Method: "replace", Label: "replace file" });
        Assert.DoesNotContain(OpenA(""", "installedTag": "v1" """).Methods(), m => m.Method == "replace");
        Assert.DoesNotContain(Open("""{ "name": "J", "exe": "j.jar", "source": "github", "repo": "o/j" }""").Methods(), m => m.Method == "replace");
        Assert.DoesNotContain(Open("""{ "name": "I", "exe": "i.exe", "source": "itch", "url": "https://x.itch.io/i" }""").Methods(), m => m.Method == "replace");
    }

    [Theory]
    [InlineData("download", "replace", null, false)]
    [InlineData("download", "replace", true, true)]
    [InlineData("zip", "download", null, false)] // chosen here, so the next update leaves it
    [InlineData("download", "zip", null, null)]
    public void Choosing_how_a_single_exe_updates_settles_its_name(string from, string to, bool? tick, bool? saved)
    {
        EditApp edit = OpenA($$""", "update": ["{{from}}"]""", broad: []);
        Assert.Null(edit.Start.RenameFile);
        Assert.True(edit.Save(edit.Start with { Methods = [to], RenameFile = tick }));
        AppEntry e = session!.List.Entries[0];
        Assert.Equal([to], e.Update);
        Assert.Equal(saved, e.RenameFile);
    }

    [Theory]
    [InlineData(null, "download", false)] // download can be kept before the first update
    [InlineData(true, "replace", true)]
    public void An_app_that_will_be_replaced_shows_it_and_can_stay_on_download(bool? tick, string method, bool rename)
    {
        EditApp edit = OpenA(""", "update": ["download", "page"]""", [new ReleaseAsset("a-1.3.exe", "https://x/a-1.3.exe")], broad: []);
        Assert.Equal(["replace", "page"], edit.Start.Methods);
        Assert.True(edit.Save(edit.Start with { Methods = [method, "page"], RenameFile = tick }));
        AppEntry e = session!.List.Entries[0];
        Assert.Equal([method, "page"], e.Update);
        Assert.Equal(rename, e.RenameFile);
    }

    [Theory]
    [InlineData("download", false)]
    [InlineData("page", null)]
    public void Clicking_download_keeps_it_also_when_it_was_selected(string clicked, bool? saved)
    {
        EditApp edit = OpenA(""", "update": ["download", "page"]""", [new ReleaseAsset("other13.exe", "https://x/other13.exe")], broad: []);
        Assert.Equal("download", edit.Start.Methods[0]); // the next update would ask
        Assert.Equal(saved is not null, edit.Save(EditApp.KeepDownload(edit.Start, clicked)));
        Assert.Equal(["download", "page"], session!.List.Entries[0].Update);
        Assert.Equal(saved, session.List.Entries[0].RenameFile);
    }

    [Fact]
    public void Another_change_leaves_the_question_about_the_name_open()
    {
        EditApp edit = OpenA(""", "update": ["download", "page"]""", [new ReleaseAsset("a-1.3.exe", "https://x/a-1.3.exe")], broad: []);
        Assert.True(edit.Save(edit.Start with { GraceDays = 9 }));
        Assert.Equal(["download", "page"], session!.List.Entries[0].Update);
        Assert.Null(session.List.Entries[0].RenameFile);
    }

    [Fact]
    public void The_rename_tick_alone_is_saved()
    {
        EditApp edit = OpenA(""", "update": ["replace"], "renameFile": true""");
        Assert.True(edit.Start is { Replaces: true, RenameFile: true });
        Assert.True(edit.Save(edit.Start with { RenameFile = false }));
        Assert.False(session!.List.Entries[0].RenameFile);
    }

    [Theory]
    [InlineData("zip,page,download", "zip", "zip,page,download")]
    [InlineData("zip,page,download", "download", "download,zip,page")]
    [InlineData("zip,page", "installer", "installer,page")]
    [InlineData("download", "zip", "zip")]
    [InlineData("", "page", "page")]
    public void The_picked_method_goes_first_and_the_others_stay_offered(string offered, string pick, string expected) =>
        Assert.Equal(Split(expected), EditApp.PutFirst(Split(offered), pick));

    [Theory]
    [InlineData("zip,page,download", "download,page", "zip,page,download")]
    [InlineData("zip,page", "installer,page", "zip,page,installer")]
    [InlineData("zip,page", "", "zip")]
    public void The_other_methods_on_offer_keep_their_order(string methods, string others, string expected) =>
        Assert.Equal(Split(expected), EditApp.Offer(Split(methods), Split(others)));

    private static string[] Split(string methods) => methods.Split(',', StringSplitOptions.RemoveEmptyEntries);

    [Fact]
    public void Emudeck_is_offered_with_its_function_and_manual_apps_have_little_to_edit()
    {
        EditApp deck = OpenA(""", "emudeckFn": "PCSX2QT_install" """);
        Assert.Contains(deck.Methods(), m => m.Method == "emudeck" && !m.First);

        EditApp manual = Open("""{ "name": "M", "exe": "m.exe", "source": "manual" }""");
        Assert.Equal(["page", "inapp"], manual.Methods().Select(m => m.Method));
        Assert.False(manual.HasFiles);
        Assert.False(manual.HasReleaseKinds);
        Assert.False(manual.HasGraceDays);
    }

    [Fact]
    public void Wintainium_itself_keeps_its_program_and_folder()
    {
        EditApp self = Open($$"""{ "name": "Wintainium", "exe": "w.exe", "source": "github", "repo": "{{AppInfo.Repo}}", "update": ["download"] }""");
        Assert.NotNull(self.NoExe);
        Assert.NotNull(self.NoFolder);
        Assert.Equal(self.NoFolder, self.WithFolder(self.Start, dir.Path).Problem);
        Assert.Equal(["download", "installer", "page"], self.Methods().Select(m => m.Method));
    }

    [Fact]
    public void A_fixed_download_link_leaves_no_file_to_choose()
    {
        Assert.False(OpenA(""", "downloadUrl": "https://example.org/{version}.zip" """).HasFiles);
    }

    [Fact]
    public void Another_program_takes_the_folder_along()
    {
        string other = dir.Write("Elsewhere/a.exe", "x");
        EditApp edit = OpenA($", \"installDir\": \"{Esc(dir.File("Apps"))}\", \"launch\": \"start.bat\"");
        Assert.Equal(dir.File("Apps"), edit.Start.Folder);

        string inside = dir.Write("Apps/B/b.exe", "x");
        Assert.Equal(dir.File("Apps"), edit.WithExe(edit.Start, inside).Form.Folder);

        (EntryForm form, string? problem) = edit.WithExe(edit.Start, other);
        Assert.Null(problem);
        Assert.Equal(dir.File("Elsewhere"), form.Folder);
        Assert.True(edit.Save(form));
        Assert.Equal(other, Saved()["exe"]!.GetValue<string>());
        Assert.False(Saved().ContainsKey("installDir"));
        Assert.Contains(log.Lines, l => l.Text.Contains("Launch still starts start.bat", StringComparison.Ordinal));
    }

    [Fact]
    public void A_file_that_is_no_program_is_refused()
    {
        EditApp edit = OpenA();
        (EntryForm form, string? problem) = edit.WithExe(edit.Start, dir.Write("Apps/A/readme.txt", "x"));
        Assert.Equal("Pick a program file (.exe).", problem);
        Assert.Equal(edit.Start, form);
    }

    [Fact]
    public void A_moved_app_is_found_in_its_new_folder()
    {
        string moved = dir.Write("New/bin/a.exe", "x");
        string old = dir.Write("Apps/A/bin/a.exe", "x");
        EditApp edit = Open($$"""{ "name": "A", "exe": "{{Esc(old)}}", "installDir": "{{Esc(dir.File("Apps/A"))}}", "source": "github", "repo": "o/a", "update": ["zip"] }""");
        (EntryForm form, string? problem) = edit.WithFolder(edit.Start, dir.File("New"));
        Assert.Null(problem);
        Assert.Equal(moved, form.Exe);
        Assert.Equal(dir.File("New"), form.InstallDir);
        Assert.Null(edit.Check(form));
    }

    [Fact]
    public void A_moved_mod_keeps_its_folder_and_tracked_file()
    {
        string old = dir.Write("Mods/M/patches/p.ips", "x");
        string moved = dir.Write("New/M/patches/p.ips", "x");
        EditApp edit = Open($$"""{ "name": "M", "exe": "{{Esc(old)}}", "installDir": "{{Esc(dir.File("Mods/M"))}}", "installedTag": "v1", "source": "github", "repo": "o/m", "update": ["zip"] }""");
        Assert.NotNull(edit.NoExe);
        Assert.False(edit.HasGraceDays);
        Directory.CreateDirectory(dir.File("Empty"));
        Assert.EndsWith("is not in that folder. Pick the folder the mod is in now.", edit.WithFolder(edit.Start, dir.File("Empty")).Problem, StringComparison.Ordinal);
        Assert.True(edit.Save(edit.WithFolder(edit.Start, dir.File("New/M")).Form));
        Assert.Equal(moved, Saved()["exe"]!.GetValue<string>());
        Assert.Equal(dir.File("New/M"), Saved()["installDir"]!.GetValue<string>());
        Assert.Equal("v1", Saved()["installedTag"]!.GetValue<string>());
    }

    [Fact]
    public void A_folder_without_the_program_or_a_wide_one_is_refused()
    {
        EditApp edit = OpenA(broad: [dir.File("Apps")]);
        Directory.CreateDirectory(dir.File("Empty"));
        Assert.Contains("Pick the program first", edit.WithFolder(edit.Start, dir.File("Empty")).Problem, StringComparison.Ordinal);
        Assert.Contains("holds much more than one app", edit.WithFolder(edit.Start, dir.File("Apps")).Problem, StringComparison.Ordinal);
        Assert.StartsWith("Folder not found", edit.WithFolder(edit.Start, dir.File("Nope")).Problem, StringComparison.Ordinal);
        Assert.Equal("No folder was picked.", edit.WithFolder(edit.Start, "").Problem);
    }

    [Fact]
    public void The_program_s_own_folder_needs_no_install_folder()
    {
        EditApp edit = OpenA($", \"installDir\": \"{Esc(dir.File("Apps"))}\"");
        (EntryForm form, _) = edit.WithFolder(edit.Start, dir.File("Apps/A"));
        Assert.Equal("", form.InstallDir);
        Assert.True(edit.Save(form));
        Assert.False(Saved().ContainsKey("installDir"));
    }

    [Fact]
    public void Turning_zip_install_on_checks_the_folder_but_a_rename_does_not()
    {
        EditApp edit = OpenA(""", "update": ["download"]""", broad: [dir.File("Apps/A")]);
        Assert.Contains("holds much more than one app", edit.Check(edit.Start with { Methods = ["zip"] }), StringComparison.Ordinal);

        EditApp zip = OpenA(""", "update": ["page", "zip"]""", broad: [dir.File("Apps/A")]);
        Assert.Null(zip.Check(zip.Start with { Name = "B" }));
        Assert.Null(zip.Check(zip.Start with { Methods = ["page", "zip", "download"] }));
        Assert.NotNull(zip.Check(zip.Start with { Methods = ["zip", "page"] }));
    }

    [Fact]
    public void Tags_are_saved_and_the_field_goes_with_the_last_one()
    {
        EditApp edit = OpenA(""", "tags": "Old", "extra": 1""");
        Assert.Equal(["Old"], edit.Start.Tags);
        Assert.Equal(["Old"], edit.KnownTags);
        Assert.True(edit.Save(edit.Start with { Tags = ["Old", "Emulators"] }));
        Assert.Equal(["name", "custom", "exe", "source", "repo", "tags", "extra"], Saved().Select(kv => kv.Key));
        Assert.Equal("""["Old","Emulators"]""", Saved()["tags"]!.ToJsonString());
        Assert.Equal("v1.2.0", SavedCache().Get("A")!.Release.Tag);

        edit = OpenA(""", "tags": ["Old", "Emulators"], "extra": 1""");
        Assert.True(edit.Save(edit.Start with { Tags = [] }));
        Assert.False(Saved().ContainsKey("tags"));
    }

    [Fact]
    public void A_failed_save_puts_the_entry_back()
    {
        EditApp edit = OpenA(""", "update": ["download"]""");
        string before = session!.List.Entries[0].Json.ToJsonString();

        // a folder in the list's place can't be replaced by a file
        File.Delete(dir.File("wintainium-apps.json"));
        Directory.CreateDirectory(dir.File("wintainium-apps.json/x"));
        Exception ex = Assert.ThrowsAny<Exception>(() => edit.Save(edit.Start with { Name = "B", Methods = ["page"] }));
        Assert.True(ex is IOException or UnauthorizedAccessException);
        Assert.Equal(before, session.List.Entries[0].Json.ToJsonString());
        Assert.Equal("v1.2.0", session.Cache.Get("A")!.Release.Tag);
    }
}
