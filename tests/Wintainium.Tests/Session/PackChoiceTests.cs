using System.Text.Json.Nodes;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;

namespace Wintainium.Tests.Session;

/// <summary>Packs in Get apps (X-46).</summary>
public class PackChoiceTests
{
    private static readonly AppPack Birds = new("Birds", ["Kite", "Wren", "Owl", "Swan"]);
    private static readonly AppPack Night = new("Night", ["owl", "Bat"]);
    private static readonly AppPack Done = new("Done", ["Swan"]);
    private static readonly AppPack Heavy = new("Heavy", ["Anvil", "Ant"]);
    private static readonly string[] Names = ["Kite", "Wren", "Owl", "Swan", "Bat", "Ant", "Anvil", "7-Zip"];

    private readonly PackChoice choice = new([Birds, Night, Done, Heavy],
    [
        Row("Kite", mb: 11), Row("Wren", how: "setup", mb: 5), Row("Owl", mb: 980), Row("Swan", GetState.Listed), Row("Bat", how: "setup"), Row("Ant"),
        Row("Anvil", how: "7z", needs: true), Row("7-Zip", how: "setup", mb: 2),
    ]);

    private static GetRow Row(string name, GetState state = GetState.Ready, string how = "zip", int mb = 0, bool needs = false)
    {
        string json = $$"""{ "name": "{{name}}", "source": "github", "repo": "o/x", "get": { "about": "a", "how": "{{how}}", "mb": {{mb}} } }""";
        return new GetRow(KnownApp.From(JsonNode.Parse(json)!.AsObject())!, state, "") { NeedsSevenZip = needs };
    }

    private string Selected => string.Join(",", Names.Where(choice.IsSelected));

    [Fact]
    public void A_pack_selects_only_what_is_left_to_install()
    {
        Assert.Equal(new PackView(false, true, "4 apps, you have 1", "1 with its own setup"), choice.View(Birds));
        choice.SelectPack(Birds, true);
        Assert.Equal("Kite,Wren,Owl", Selected);
        Assert.Equal(3, choice.Count);
        Assert.Equal(new PackView(true, true, "3 of 3 selected", "1 with its own setup"), choice.View(Birds));
        Assert.False(choice.View(Night).Selected); // sharing an app doesn't select it
    }

    [Fact]
    public void Apps_of_a_pack_can_be_left_out()
    {
        choice.SelectPack(Night, true);
        choice.Select("Bat", false);
        Assert.Equal((true, "1 of 2 selected"), (choice.View(Night).Selected, choice.View(Night).State));
        choice.Select("Owl", false);
        Assert.Equal(new PackView(false, true, "2 apps", "1 with its own setup"), choice.View(Night));
        Assert.Equal(0, choice.Count);
    }

    [Fact]
    public void Deselecting_a_pack_keeps_other_choices()
    {
        choice.Select("Ant", true);
        choice.SelectPack(Birds, true);
        choice.SelectPack(Night, true);
        choice.SelectPack(Birds, false);
        Assert.Equal("Owl,Bat,Ant", Selected); // Owl is in Night too
        Assert.True(choice.ComesFirst("Owl") && !choice.ComesFirst("Kite") && !choice.ComesFirst("Ant"));
        choice.SelectPack(Night, false);
        Assert.Equal("Ant", Selected);
    }

    [Fact]
    public void What_cannot_be_installed_is_never_selected()
    {
        choice.Select("Swan", true);
        choice.Select("No such app", true);
        choice.SelectPack(Done, true);
        Assert.Equal(0, choice.Count);
        Assert.Equal(new PackView(false, false, "You have them all", ""), choice.View(Done));
    }

    [Fact]
    public void Installed_apps_leave_the_choice()
    {
        choice.SelectPack(Night, true);
        choice.Installed("Owl");
        Assert.Equal("1 of 1 selected", choice.View(Night).State);
        choice.Installed("Bat");
        Assert.Equal(new PackView(false, false, "You have them all", ""), choice.View(Night));
        Assert.Equal("4 apps, you have 2", choice.View(Birds).State);
    }

    [Fact]
    public void Setups_run_last()
    {
        choice.SelectPack(Birds, true);
        choice.Select("7-Zip", true);
        Assert.Equal(["Kite", "Owl", "Wren", "7-Zip"], choice.ToInstall());
    }

    [Fact]
    public void Seven_zip_comes_along_and_first_when_an_app_needs_it()
    {
        choice.SelectPack(Heavy, true);
        choice.Select("Wren", true);
        Assert.Equal("Wren,Ant,Anvil,7-Zip", Selected);
        Assert.True(choice.ComesFirst("7-Zip"));
        Assert.Equal(["7-Zip", "Ant", "Anvil", "Wren"], choice.ToInstall());

        choice.Select("7-Zip", false); // Anvil can't do without it
        Assert.Equal("Wren,Ant", Selected);

        choice.Select("Anvil", true);
        choice.Select("Anvil", false); // nor does it stay by itself
        Assert.Equal("Wren,Ant", Selected);

        choice.Select("Anvil", true);
        choice.Installed("7-Zip");
        Assert.False(choice.NeedsSevenZip("Anvil"));
        Assert.Equal(["Ant", "Anvil", "Wren"], choice.ToInstall());
    }

    [Theory]
    [InlineData("", "Installs the latest release into F")]
    [InlineData("Kite", "Downloads about 20 MB into F")]
    [InlineData("Wren", "Downloads about 5 MB. 1 app opens its own setup.")]
    [InlineData("Kite,Owl", "Downloads about 1 GB into F")]
    [InlineData("Kite,Wren,Bat", "Downloads more than 20 MB into F. 2 apps open their own setup.")]
    [InlineData("Ant", "Downloads into F")]
    public void Summary_says_what_install_does(string apps, string text)
    {
        foreach (string app in apps.Split(',', StringSplitOptions.RemoveEmptyEntries))
        {
            choice.Select(app, true);
        }

        Assert.Equal(text, choice.Summary("F"));
    }

    [Fact]
    public void Built_in_packs_name_apps_that_can_be_installed()
    {
        string[] known = [.. Catalog.LoadBuiltIn().Select(KnownApp.From).OfType<KnownApp>().Where(a => a.How is "zip" or "7z" or "setup").Select(a => a.Name)];
        IReadOnlyList<AppPack> packs = Catalog.LoadPacks();
        Assert.Equal(["Emulation pack", "PC gaming pack", "Content creation pack", "Essentials pack", "Developer pack"], packs.Select(p => p.Name));
        Assert.All(packs, p =>
        {
            Assert.Equal(p.Apps.Distinct(StringComparer.OrdinalIgnoreCase).Count(), p.Apps.Count);
            Assert.Empty(p.Apps.Except(known));
        });
        Assert.Contains(GetApps.SevenZipName, known);
    }
}
