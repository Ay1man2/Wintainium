using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

/// <summary>X-40: source tags, the user's own tags, and filtering the list by them.</summary>
public sealed class TagTests
{
    private static AppRow Row(string name, string source, string[] tags, string status = Statuses.UpToDate)
    {
        var e = new AppEntry { Name = name, Source = source };
        e.Tags = tags;
        return new AppRow { Entry = e, Status = status, Installed = "", Latest = "", Released = "", Methods = ["zip"], Page = "", Exe = "" };
    }

    private static readonly AppRow[] Rows =
    [
        Row("A", "github", ["Emulators", "Handheld"], Statuses.Update),
        Row("B", "github", ["emulators"]),
        Row("C", "gitlab", ["Emulators"]),
        Row("D", "github", []),
    ];

    private static string Shown(RowFilter f) => string.Concat(Rows.Where(f.Shows).Select(r => r.App));

    [Theory]
    [InlineData("""{ "source": "github", "repo": "o/a" }""", "GitHub", "github")]
    [InlineData("""{ "source": "GitHub", "repo": "o/a" }""", "GitHub", "github")]
    [InlineData("""{ "source": "gitlab", "api": "https://gitlab.com/api/v4/x" }""", "GitLab", "gitlab")]
    [InlineData("""{ "source": "itch", "url": "https://a.itch.io/b" }""", "itch.io", "itch")]
    [InlineData("""{ "source": "dolphin", "api": "https://dolphin-emu.org/x" }""", "Dolphin", "dolphin")]
    [InlineData("""{ "source": "gitea", "api": "https://codeberg.org/api/v1/x" }""", "Codeberg", "gitea")]
    [InlineData("""{ "source": "gitea", "api": "https://www.git.example.org/api/v1/x" }""", "git.example.org", "gitea")]
    [InlineData("""{ "source": "gitea" }""", "Forgejo", "gitea")]
    [InlineData("""{ "source": "manual", "url": "https://example.org" }""", "Website", "manual")]
    [InlineData("""{ "source": "manual" }""", "Manual", "manual")]
    [InlineData("{ }", "Manual", "manual")]
    public void Source_tag_comes_from_the_source(string json, string text, string kind)
    {
        AppTag tag = AppTags.SourceOf(new AppEntry(JsonNode.Parse(json)!.AsObject()));
        Assert.Equal((text, kind), (tag.Text, tag.Kind));
        Assert.True(tag.IsSource);
    }

    [Theory]
    [InlineData("https://github.com/example/paper-kite", "GitHub")]
    [InlineData("https://gitlab.com/example/paper-kite", "GitLab")]
    [InlineData("https://codeberg.org/example/paper-kite", "Codeberg")]
    [InlineData("https://example.itch.io/paper-kite", "itch.io")]
    public void Add_app_shows_the_source_tag_before_the_entry_exists(string link, string text) =>
        Assert.Equal(text, AddApp.ParseSource(link)!.SourceTag.Text);

    [Fact]
    public void Row_shows_the_source_first_then_own_tags()
    {
        AppRow r = Row("A", "github", ["Zeta", "Alpha"]);
        Assert.Equal(["GitHub", "Zeta", "Alpha"], r.Tags.Select(t => t.Text));
        Assert.Equal("GitHub, Zeta, Alpha", r.TagsText);
    }

    [Fact]
    public void Names_are_trimmed_and_the_same_in_any_case()
    {
        Assert.Equal(["My mods", "Tools"], AppTags.Clean([" My   mods ", "", "Tools", "TOOLS", " "]));
        Assert.Equal(["Emulators", "New one"], AppTags.Typed("emulators, New one ,,", ["Emulators"]));
        Assert.Equal(["Emulators", "Handheld"], AppTags.InUse(Rows.Select(r => r.Entry)));
    }

    [Fact]
    public void Every_picked_tag_must_match_and_one_source_replaces_another()
    {
        var f = new RowFilter();
        f.Tags.Toggle(AppTag.Own("EMULATORS"));
        Assert.Equal("ABC", Shown(f));
        f.Tags.Toggle(new AppTag("GitHub", "github"));
        Assert.Equal("AB", Shown(f));
        f.Tags.Toggle(new AppTag("GitLab", "gitlab"));
        Assert.Equal("C", Shown(f));
        f.Tags.Toggle(new AppTag("GitLab", "gitlab"));
        f.Tags.Toggle(AppTag.Own("Handheld"));
        Assert.Equal("A", Shown(f));
        f.Tags.Clear();
        Assert.Equal("ABCD", Shown(f));
    }

    [Fact]
    public void Tags_work_together_with_search_and_only_updates()
    {
        var f = new RowFilter();
        f.Tags.Toggle(AppTag.Own("Emulators"));
        f.Change("", onlyUpdates: true);
        Assert.Equal("A", Shown(f));
        f.Change("b", onlyUpdates: false);
        Assert.Equal("B", Shown(f));
    }

    [Fact]
    public void Offer_counts_apps_and_drops_picks_nobody_has()
    {
        var f = new TagFilter();
        f.Toggle(AppTag.Own("Gone"));
        Assert.Equal(["GitHub 3", "GitLab 1", "Emulators 3", "Handheld 1", "Unused 0"], f.Offer(Rows, ["emulators", "Unused"]).Select(c => $"{c.Tag} {c.Apps}"));
        Assert.Empty(f.Picked);
    }

    private static AppSession Open(TempDir dir, string settings = "{ }")
    {
        dir.Write("wintainium-apps.json", """[{ "name": "A", "source": "github", "repo": "o/a", "tags": ["Emulators", "Old"] }, { "name": "B", "source": "github", "repo": "o/b", "tags": ["emulators"], "extra": 1 }, { "name": "C", "source": "github", "repo": "o/c", "tags": ["Tools"] }]""");
        dir.Write("wintainium-settings.json", settings);
        return AppSession.Open(dir.Path, new MemoryLog(), new FakeProtector(), new HttpClient());
    }

    [Fact]
    public void A_tag_stays_to_pick_from_when_no_app_has_it()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, """{ "tags": ["Kept"], "mine": 1 }""");
        s.KeepTags();
        s.List.Entries[2].Tags = [];
        Assert.Equal(["Emulators", "Kept", "Old", "Tools"], s.OwnTags);
        Settings saved = Settings.Load(dir.File("wintainium-settings.json"));
        Assert.Equal(["Emulators", "Kept", "Old", "Tools"], saved.Tags);
        Assert.Equal("1", saved["mine"]!.ToJsonString());
    }

    [Fact]
    public void New_tags_are_saved_without_an_app_and_known_ones_keep_their_spelling()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, """{ "mine": 1 }""");
        string list = File.ReadAllText(dir.File("wintainium-apps.json"));
        Assert.Equal(["Night Shift", "Tools", "Arcade"], s.CreateTags(" Night  Shift, TOOLS,Arcade, arcade"));
        Assert.Equal(["Arcade", "Emulators", "Night Shift", "Old", "Tools"], s.OwnTags);
        Settings saved = Settings.Load(dir.File("wintainium-settings.json"));
        Assert.Equal(["Arcade", "Emulators", "Night Shift", "Old", "Tools"], saved.Tags);
        Assert.Equal("1", saved["mine"]!.ToJsonString());
        Assert.Equal(list, File.ReadAllText(dir.File("wintainium-apps.json")));
    }

    [Fact]
    public void A_new_tag_or_color_that_was_not_saved_can_be_tried_again()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir);
        string file = dir.File("wintainium-settings.json");
        AppTag tag = AppTag.Own("Arcade");
        File.Delete(file);
        Directory.CreateDirectory(Path.Combine(file, "x")); // a folder in its place: nothing can be written
        Assert.ThrowsAny<Exception>(() => s.CreateTags("Arcade"));
        Assert.DoesNotContain("Arcade", s.OwnTags);
        Assert.ThrowsAny<Exception>(() => s.Settings.SetTagColor(tag, "green"));
        Assert.Equal("purple", s.Settings.TagColor(tag));

        Directory.Delete(file, recursive: true);
        Assert.Equal(["Arcade"], s.CreateTags("Arcade"));
        s.Settings.SetTagColor(tag, "green");
        Settings saved = Settings.Load(file);
        Assert.Contains("Arcade", saved.Tags);
        Assert.Equal("green", saved.TagColor(tag));
    }

    [Fact]
    public void A_new_tag_is_not_written_over_settings_that_cannot_be_read()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, "[1]");
        Assert.Throws<IOException>(() => s.CreateTags("Arcade"));
        Assert.Equal("[1]", File.ReadAllText(dir.File("wintainium-settings.json")));
        Assert.Equal(["Tools"], s.CreateTags("tools")); // nothing to save
    }

    [Theory]
    [InlineData("""{ "setupDone": true, "installRoot": """)]
    [InlineData("[1]")]
    public void Settings_that_cannot_be_read_are_not_written_over(string broken)
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, broken);
        s.KeepTags();
        Assert.Equal(broken, File.ReadAllText(dir.File("wintainium-settings.json")));
        Assert.Equal(["Emulators", "Old", "Tools"], s.OwnTags);
    }

    [Fact]
    public void Missing_settings_are_made_to_keep_tags()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir);
        File.Delete(dir.File("wintainium-settings.json"));
        s.KeepTags();
        Assert.Equal(["Emulators", "Old", "Tools"], Settings.Load(dir.File("wintainium-settings.json")).Tags);
    }

    [Fact]
    public void A_failed_save_keeps_the_tags_where_they_were()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, """{ "tags": ["Old"] }""");
        string[] before = [.. s.List.Entries.Select(e => e.Json.ToJsonString())];
        File.Delete(dir.File("wintainium-apps.json"));
        Directory.CreateDirectory(dir.File("wintainium-apps.json/x")); // a folder in its place: nothing can be written
        var prompts = new FakePrompts();
        prompts.Confirms.Enqueue(true);
        Assert.ThrowsAny<Exception>(() => DeleteTag.Run(s, AppTag.Own("Emulators"), prompts));
        Assert.Equal(before, s.List.Entries.Select(e => e.Json.ToJsonString()));
        Assert.Equal(["Old"], s.Settings.Tags);
    }

    [Fact]
    public void A_deleted_tag_is_gone_from_every_app_and_its_color_too()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir, """{ "tags": ["Emulators", "Kept", "Old", "Tools"], "tagColors": { "Emulators": "green", "Tools": "red" } }""");
        var prompts = new FakePrompts();
        prompts.Confirms.Enqueue(true);
        Assert.True(DeleteTag.Run(s, AppTag.Own("EMULATORS"), prompts));
        Assert.Equal("2 apps have this tag. The apps stay in your list and only lose the tag. This can't be undone.\nDelete the tag \"EMULATORS\"?", prompts.Asked.Single());
        Assert.Empty(prompts.YesDefaults);
        AppList list = AppList.Load(dir.File("wintainium-apps.json"), new MemoryLog());
        Assert.Equal(["Old", "", "Tools"], list.Entries.Select(e => string.Join(',', e.Tags)));
        Assert.Equal(["A", "B", "C"], list.Entries.Select(e => e.Name));
        Settings saved = Settings.Load(dir.File("wintainium-settings.json"));
        Assert.Equal(["Kept", "Old", "Tools"], saved.Tags);
        Assert.Equal("""{"Tools":"red"}""", saved["tagColors"]!.ToJsonString());
    }

    [Fact]
    public void Tags_stay_after_No_and_a_source_is_never_deleted()
    {
        using var dir = new TempDir();
        using AppSession s = Open(dir);
        string before = File.ReadAllText(dir.File("wintainium-apps.json"));
        var prompts = new FakePrompts();
        prompts.Confirms.Enqueue(false);
        Assert.False(DeleteTag.Run(s, AppTag.Own("Tools"), prompts));
        Assert.Equal("1 app has this tag. The app stays in your list and only loses the tag. This can't be undone.\nDelete the tag \"Tools\"?", prompts.Asked.Single());
        Assert.False(DeleteTag.Run(s, new AppTag("GitHub", "github"), prompts));
        Assert.Single(prompts.Asked);
        Assert.Equal(before, File.ReadAllText(dir.File("wintainium-apps.json")));
    }

    [Fact]
    public void Colors_are_saved_by_tag_and_the_default_one_is_not_written()
    {
        using var dir = new TempDir();
        string file = dir.Write("s.json", """{ "setupDone": true, "mine": 1 }""");
        Settings s = Settings.Load(file);
        Assert.Equal("purple", s.TagColor(AppTag.Own("Emulators")));
        s.SetTagColor(AppTag.Own("Emulators"), "green");
        s.SetTagColor(AppTag.Own("Tools"), "red");
        s.SetTagColor(AppTag.Own("EMULATORS"), "blue");
        s = Settings.Load(file);
        Assert.Equal(("blue", "red", "purple"), (s.TagColor(AppTag.Own("emulators")), s.TagColor(AppTag.Own("Tools")), s.TagColor(AppTag.Own("Other"))));
        Assert.Equal("""{"Emulators":"blue","Tools":"red"}""", s["tagColors"]!.ToJsonString());
        s.SetTagColor(AppTag.Own("Emulators"), "purple");
        s.SetTagColor(AppTag.Own("Tools"), "purple");
        s = Settings.Load(file);
        Assert.Null(s["tagColors"]);
        Assert.Equal("1", s["mine"]!.ToJsonString());
    }

    [Fact]
    public void A_source_starts_with_its_own_color_and_can_have_another()
    {
        using var dir = new TempDir();
        string file = dir.File("s.json");
        AppTag gitHub = new("GitHub", "github");
        Settings s = Settings.Load(file);
        Assert.Equal("blue", s.TagColor(gitHub));
        Assert.Equal("orange", s.TagColor(new AppTag("GitLab", "gitlab")));
        Assert.Equal("pink", s.TagColor(new AppTag("itch.io", "itch")));
        Assert.Equal("sky", s.TagColor(new AppTag("Dolphin", "dolphin")));
        Assert.Equal("gray", s.TagColor(new AppTag("Website", "manual")));
        s.SetTagColor(gitHub, "green");
        s.SetTagColor(new AppTag("Codeberg", "gitea"), "red");
        s = Settings.Load(file);
        Assert.Equal(("green", "red", "teal"), (s.TagColor(gitHub), s.TagColor(new AppTag("Codeberg", "gitea")), s.TagColor(new AppTag("git.example.org", "gitea"))));
        Assert.Equal("purple", s.TagColor(AppTag.Own("GitHub")));
        s.SetTagColor(gitHub, "blue");
        Assert.Equal("""{"Codeberg":"red"}""", s["sourceColors"]!.ToJsonString());
    }

    [Theory]
    [InlineData("5")]
    [InlineData("[1]")]
    [InlineData("""{ "Emulators": "no such color" }""")]
    [InlineData("""{ "Emulators": {} }""")]
    [InlineData("""{ "Emulators": "red", "Emulators": "blue" }""")]
    public void A_broken_color_is_the_default_one(string colors)
    {
        using var dir = new TempDir();
        Assert.Equal("purple", Settings.Load(dir.Write("s.json", $"{{ \"tagColors\": {colors} }}")).TagColor(AppTag.Own("Emulators")));
    }

    [Fact]
    public void A_color_replaces_a_list_with_a_tag_in_it_twice()
    {
        using var dir = new TempDir();
        string file = dir.Write("s.json", """{ "tagColors": { "Emulators": "red", "Emulators": "blue" }, "mine": 1 }""");
        Settings.Load(file).SetTagColor(AppTag.Own("Emulators"), "green");
        Settings s = Settings.Load(file);
        Assert.Equal("green", s.TagColor(AppTag.Own("Emulators")));
        Assert.Equal("1", s["mine"]!.ToJsonString());
    }

    [Fact]
    public async Task A_check_can_read_the_settings_while_colors_are_saved()
    {
        using var dir = new TempDir();
        string others = string.Concat(Enumerable.Range(0, 2000).Select(i => $"\"k{i}\": 1, ")); // a long look for the keys below
        Settings s = Settings.Load(dir.Write("s.json", $"{{ {others} \"GoldSelf\": false, \"GraceDays\": 9 }}"));
        using var stop = new CancellationTokenSource();
        Task[] checks = [.. Enumerable.Range(0, 2).Select(_ => Task.Run(() =>
        {
            while (!stop.IsCancellationRequested)
            {
                Assert.Equal((9, false), (s.GraceDays, s.GoldSelf));
            }
        }))];
        for (int i = 0; i < 100; i++)
        {
            s.SetTagColor(AppTag.Own("Emulators"), i % 2 == 0 ? "green" : "purple");
        }

        await stop.CancelAsync();
        await Task.WhenAll(checks);
    }

    [Theory]
    [InlineData("Emulators, Handheld games", "Emulators, Handheld games")]
    [InlineData("12345678901234567890", "12345678901234567890")]
    [InlineData("123456789012345678901", "12345678901234567890")]
    [InlineData("a,  1234567890123456789012 ,b", "a,  12345678901234567890,b")]
    [InlineData("1234567890123456789\U0001F3AE", "1234567890123456789")]
    public void Each_typed_name_has_its_own_limit(string typed, string kept) => Assert.Equal(kept, AppTags.Limit(typed));

    [Fact]
    public void An_own_tag_named_like_a_source_is_another_tag()
    {
        AppRow r = Row("A", "gitlab", ["GitHub"]);
        var f = new TagFilter();
        f.Toggle(new AppTag("GitHub", "github"));
        Assert.False(f.Shows(r));
    }
}
