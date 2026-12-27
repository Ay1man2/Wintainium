using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;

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
    public void Nothing_is_offered_when_all_apps_have_the_same_one_tag()
    {
        var f = new TagFilter();
        f.Toggle(new AppTag("GitHub", "github"));
        Assert.Empty(f.Offer([Rows[3]]));
        Assert.Empty(f.Picked);
        Assert.Empty(f.Offer([]));
    }

    [Fact]
    public void An_own_tag_named_like_a_source_is_another_tag()
    {
        AppRow r = Row("A", "gitlab", ["GitHub"]);
        var f = new TagFilter();
        f.Toggle(new AppTag("GitHub", "github"));
        Assert.False(f.Shows(r));
    }
}
