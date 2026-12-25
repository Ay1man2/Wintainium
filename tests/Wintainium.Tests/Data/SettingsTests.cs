using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Data;

public class SettingsTests
{
    [Fact(DisplayName = "install folder from settings file")]
    public void Install_folder_from_settings_file()
    {
        using var dir = new TempDir();
        string path = dir.Write(DataFolder.SettingsFileName, """{ "installRoot": "D:\\MyApps", "downloadDir": "D:\\MyDownloads", "setupDone": true }""");
        Assert.Equal(@"D:\MyApps", Settings.Load(path).InstallRoot);
    }

    [Fact(DisplayName = "download folder from settings file")]
    public void Download_folder_from_settings_file()
    {
        using var dir = new TempDir();
        string path = dir.Write(DataFolder.SettingsFileName, """{ "installRoot": "D:\\MyApps", "downloadDir": "D:\\MyDownloads", "setupDone": true }""");
        Settings s = Settings.Load(path);
        Assert.Equal(@"D:\MyDownloads", s.DownloadDir);
        Assert.True(s.SetupDone);
    }

    [Fact]
    public void Missing_or_unreadable_settings_count_as_empty()
    {
        using var dir = new TempDir();
        foreach (Settings s in new[] { Settings.Load(dir.File("none.json")), Settings.Load(dir.Write("bad.json", "{ nope")) })
        {
            Assert.Null(s.InstallRoot);
            Assert.Null(s.DownloadDir);
            Assert.False(s.SetupDone);
            Assert.True(s.GoldSelf);
            Assert.Empty(s.ScanIgnore);
            Assert.Equal(3, s.GraceDays);
            Assert.Equal(60, s.CacheMinutes);
        }
    }

    [WindowsFact]
    public void Access_denied_settings_and_cache_count_as_empty()
    {
        if (!OperatingSystem.IsWindows())
        {
            return;
        }

        using var dir = new TempDir();
        string settings = dir.Write("s.json", """{ "setupDone": true }""");
        string cache = dir.Write("c.json", """{ "X": { "Tag": "v1" } }""");
        using (new DeniedFile(settings))
        using (new DeniedFile(cache))
        {
            Assert.False(Settings.Load(settings).SetupDone);
            Assert.Equal(0, ReleaseCache.Load(cache).Count);
        }
    }

    [Theory]
    [InlineData("0")]
    [InlineData("-5")]
    [InlineData("0.4")]
    [InlineData("1e30")]
    public void Grace_and_cache_minutes_below_one_or_too_big_use_the_default(string value)
    {
        using var dir = new TempDir();
        Settings s = Settings.Load(dir.Write("s.json", $$"""{ "graceDays": {{value}}, "cacheMinutes": {{value}} }"""));
        Assert.Equal(Settings.DefaultGraceDays, s.GraceDays);
        Assert.Equal(Settings.DefaultCacheMinutes, s.CacheMinutes);
    }

    [Theory]
    [InlineData("false", false)]
    [InlineData("\"false\"", false)]
    [InlineData("0", false)]
    [InlineData("true", true)]
    [InlineData("1", true)]
    [InlineData("null", true)]
    [InlineData("\"yes\"", true)]
    public void Gold_is_on_unless_turned_off(string value, bool gold)
    {
        using var dir = new TempDir();
        Assert.Equal(gold, Settings.Load(dir.Write("s.json", $$"""{ "goldSelf": {{value}} }""")).GoldSelf);
    }

    [Theory]
    [InlineData("{}", "Montserrat")]
    [InlineData("""{ "font": "Montserrat" }""", "Montserrat")]
    [InlineData("""{ "font": "Segoe UI" }""", "Segoe UI")]
    [InlineData("""{ "font": "segoe ui" }""", "Segoe UI")]
    [InlineData("""{ "font": "Comic Sans MS" }""", "Montserrat")]
    [InlineData("""{ "font": "" }""", "Montserrat")]
    [InlineData("""{ "font": null }""", "Montserrat")]
    [InlineData("""{ "font": 5 }""", "Montserrat")]
    [InlineData("""{ "font": ["Segoe UI", "Arial"] }""", "Montserrat")]
    [InlineData("""{ "font": { "name": "Segoe UI" } }""", "Montserrat")]
    [InlineData("""{ "font": "Montserrat", "font": "Segoe UI" }""", "Montserrat")]
    [InlineData("""{ "graceDays": 3, "graceDays": 4, "font": "Segoe UI" }""", "Montserrat")]
    [InlineData("""{ "font": "\ud800" }""", "Montserrat")]
    [InlineData("{ nope", "Montserrat")]
    public void Font_is_Montserrat_unless_Segoe_UI_was_picked(string json, string font)
    {
        using var dir = new TempDir();
        Assert.Equal(font, Settings.Load(dir.Write("s.json", json)).Font);
    }

    [Fact]
    public void Picking_a_font_keeps_the_other_fields_and_their_order()
    {
        using var dir = new TempDir();
        string path = dir.Write("s.json", """{ "somethingNew": [1, 2], "installRoot": "D:\\Apps", "setupDone": true }""");
        Settings.Load(path).Save("font", Settings.OriginalFont);
        Assert.Equal(["somethingNew", "installRoot", "setupDone", "font"], Fields());

        Settings.Load(path).Save("font", Settings.DefaultFont);
        Assert.Equal(["somethingNew", "installRoot", "setupDone", "font"], Fields());
        Assert.Equal(Settings.DefaultFont, Settings.Load(path).Font);

        IEnumerable<string> Fields() => JsonNode.Parse(File.ReadAllText(path))!.AsObject().Select(f => f.Key);
    }

    [Fact]
    public void Saving_keeps_other_keys_and_reloads()
    {
        using var dir = new TempDir();
        string path = dir.Write("s.json", """{ "installRoot": "D:\\Apps", "somethingNew": [1, 2] }""");
        Settings s = Settings.Load(path);
        s.Save("scanIgnore", new JsonArray("owner/repo", "https://x.itch.io/y"));
        s.Save("goldSelf", false);

        Settings again = Settings.Load(path);
        Assert.Equal(@"D:\Apps", again.InstallRoot);
        Assert.Equal(["owner/repo", "https://x.itch.io/y"], again.ScanIgnore);
        Assert.False(again.GoldSelf);
        Assert.NotNull(again["somethingNew"]);
    }

    [Fact]
    public void Grace_days_and_cache_minutes_can_be_set()
    {
        using var dir = new TempDir();
        Settings s = Settings.Load(dir.Write("s.json", """{ "graceDays": 7, "cacheMinutes": 15 }"""));
        Assert.Equal(7, s.GraceDays);
        Assert.Equal(15, s.CacheMinutes);
    }
}
