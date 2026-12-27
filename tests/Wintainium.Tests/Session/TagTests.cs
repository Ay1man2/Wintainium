using System.Text.Json.Nodes;
using Wintainium.Core.Data;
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
        Assert.Equal(["GitHub 3", "GitLab 1", "Emulators 3", "Handheld 1"], f.Offer(Rows).Select(c => $"{c.Tag} {c.Apps}"));
        Assert.Empty(f.Picked);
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
