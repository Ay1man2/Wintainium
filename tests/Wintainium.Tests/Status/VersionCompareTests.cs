using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Tests.Status;

public class VersionCompareTests
{
    [Theory]
    [InlineData("v2.9.181", "2.9.181")]
    [InlineData("release-1.2", "1.2")]
    [InlineData("nightly", "")]
    [InlineData("2.0", "2.0")]
    public void Tag_number_drops_leading_letters(string tag, string number) =>
        Assert.Equal(number, VersionCompare.TagNumber(tag));

    [Theory]
    [InlineData("2.9.181", "3.0.0", true)]     // X-09: a real major jump
    [InlineData("2.9.181", "2.10.0", true)]    // X-09: minor change with x.y.z
    [InlineData("1.2.3", "2024.11.1", null)]   // date-style tags: the date decides
    [InlineData("1.4.0", "9.1.0", null)]       // majors far apart: the date decides
    [InlineData("1.4.0", "4.0.0", true)]       // three majors apart still counts
    [InlineData("1.0.0.0", "2.5.1", null)]     // placeholder version: the date decides
    [InlineData("2023.1.0", "2024.11.1", true)] // both date-style
    public void Different_schemes_compare_only_when_alike(string installed, string release, bool? older) =>
        Assert.Equal(older, VersionCompare.IsOlder(installed, release));

    [Theory]
    [InlineData("2.9.181", "2.9.181", true)]
    [InlineData("2.9.181.0", "2.9.181", true)]
    [InlineData("0.0.38-14567-abc", "0.0.38", true)]
    [InlineData("Build 2.9.181 (qt)", "2.9.181", true)]
    [InlineData("1.0", "1.0", true)]
    [InlineData("v2.7-1-g44e4c7b50", "2.7", true)] // Flycast
    [InlineData("1.0.0-rc.2+3002", "1.0.0-rc.2+3002", true)] // NeoStation
    [InlineData("12.1.0", "2.1", false)]
    [InlineData("1.2.1", "2.1", false)]
    [InlineData("2.9.1810", "2.9.181", false)]
    [InlineData("2.9.181.5", "2.9.181", false)]
    [InlineData("", "2.9.181", false)]
    [InlineData("2.9.181", "", false)]
    public void Same_release_needs_the_whole_number(string installed, string tag, bool same) =>
        Assert.Equal(same, VersionCompare.IsSameRelease(installed, tag));

    [Theory]
    [InlineData("2.9.179", "2.9.181", true)]
    [InlineData("2.9.190", "2.9.181", false)]
    [InlineData("1.9.5", "2.0.0", true)] // X-09: v0.3.0 gave null (date decided)
    [InlineData("2.9.181", "2.10.0", true)] // X-09
    [InlineData("2025.3.1", "1.4.0", null)]
    [InlineData("12.1.0", "2.1", null)]
    [InlineData("1.0.0.0", "2.5.1", null)] // placeholder versions still go by date
    [InlineData("abc", "1.0", null)]
    [InlineData("1.0", "nightly", null)]
    public void Older_by_number(string installed, string release, bool? older) =>
        Assert.Equal(older, VersionCompare.IsOlder(installed, release));

    [Theory] // X-39: Git for Windows counts its own builds after ".windows."
    [InlineData("2.56.1.windows.1", "v2.56.1.windows.2", false, true)]
    [InlineData("2.56.1.1", "v2.56.1.windows.2", false, true)]
    [InlineData("2.56.1", "v2.56.1.windows.2", false, true)]
    [InlineData("2.52.0.windows.1", "v2.56.1.windows.2", false, true)]
    [InlineData("2.56.1.windows.2", "v2.56.1.windows.2", true, false)]
    [InlineData("2.56.1.2", "v2.56.1.windows.2", true, false)]
    [InlineData("2.56.1", "v2.56.1.windows.1", true, false)]
    [InlineData("2.56.1.windows.3", "v2.56.1.windows.2", false, false)]
    public void Git_for_Windows_builds(string installed, string tag, bool same, bool older)
    {
        string number = VersionCompare.TagNumber(tag);
        Assert.Equal((same, (bool?)older), (VersionCompare.IsSameRelease(installed, number), VersionCompare.IsOlder(installed, number)));
    }

    [Theory] // X-48
    [InlineData("1.0.0-rc.2", "v1.0.0-rc.3", true)]
    [InlineData("1.0.0-rc.9", "1.0.0-rc.10", true)]
    [InlineData("1.0.0-rc.2+5f3a2b1", "1.0.0-rc.3", true)]
    [InlineData("1.0-beta2", "1.0.0-rc1", true)]
    [InlineData("1.0.0-beta", "1.0.0-rc1", true)]
    [InlineData("1.0.0 Beta 3", "1.0.0-beta4", true)]
    [InlineData("v1.0.0-rc.2", "Paper-Kite-v1.0.0", true)]
    [InlineData("1.0.0-beta", "1.0", true)]
    [InlineData("1.0.0-rc.3", "1.0.0-rc.3", false)]
    [InlineData("1.0.0-rc.3", "1.0.0-rc.2", false)]
    [InlineData("1.0.0-rc.1", "1.0.0-beta.4", false)]
    [InlineData("1.0.0-rc.2+3002", "v1.0.0-rc.3+3003", true)]
    [InlineData("1.0.0-rc.2+3002", "v1.0.0+3010", true)]
    [InlineData("1.0.0-rc.2+3002", "v1.0.0-rc.2+3002", false)]
    [InlineData("v2.7-1-g44e4c7b50", "v2.7", false)]
    // the program doesn't say which test version it is, or that it is one
    [InlineData("1.0.0", "1.0.0-rc.3", false)]
    [InlineData("1.0.0.0", "1.0.0-rc.3", false)]
    [InlineData("1.0.0-beta", "1.0.0-beta.4", false)]
    [InlineData("1.0.0-preview.2", "1.0.0-beta.4", false)]
    // other endings say nothing about the order
    [InlineData("2.9.181-qt", "2.9.181", false)]
    [InlineData("1.3.0-dev", "1.3.0", false)]
    [InlineData("1.2.3-nightly.4", "1.2.3", false)]
    [InlineData("1.0.0-rcfoo", "1.0.0", false)]
    [InlineData("1.0.0-rc.2", "1.0.0-win64", false)]
    // other numbers are IsOlder's
    [InlineData("1.0.0-rc.2", "1.0.1", false)]
    [InlineData("1.0.1-rc.2", "1.0.0", false)]
    [InlineData("", "1.0.0", false)]
    public void Test_version_of_the_same_number(string installed, string tag, bool older) =>
        Assert.Equal(older, VersionCompare.IsOlderTestVersion(installed, VersionCompare.TagNumber(tag)));

    [Theory]
    [InlineData("1.9.5", "2.0.0")]
    [InlineData("2.9.181", "2.10.0")]
    public void V030_fell_back_to_the_date_for_scheme_changes(string installed, string release) =>
        Assert.Null(VersionCompare.IsOlderV030(installed, release));

    [Fact]
    public void Numbers_set_from_code_are_read_like_numbers_from_a_file()
    {
        var fromCode = new JsonObject { ["graceDays"] = 30, ["zero"] = 0, ["half"] = 2.5 };
        var fromFile = JsonNode.Parse("""{ "graceDays": 30, "zero": 0, "half": 2.5 }""")!.AsObject();
        foreach (JsonObject o in new[] { fromCode, fromFile })
        {
            Assert.Equal(30, o.GetPositiveInt("graceDays"));
            Assert.Null(o.GetPositiveInt("zero"));
            Assert.Equal(2, o.GetPositiveInt("half"));
            Assert.Equal("30", o.GetString("graceDays"));
        }
    }

    [Theory]
    [InlineData("brave/brave-browser", "159.1.101.68", "v1.101.68", Statuses.UpToDate)]
    [InlineData("Brave/Brave-Browser", "159.1.101.68", "v1.101.70", Statuses.Update)]
    [InlineData("brave/brave-browser", "159.1.101.68", "v1.102.3", Statuses.Update)]
    [InlineData("brave/brave-browser", "1.101.68", "v1.101.68", Statuses.UpToDate)]
    public void Brave_is_compared_without_Chromiums_number(string repo, string installed, string tag, string status)
    {
        // built long before it was published, which used to count as an update
        var built = new DateTime(2026, 12, 1, 0, 0, 0, DateTimeKind.Utc);
        var app = new AppEntry { Name = "Brave", Source = "github", Repo = repo, Exe = "brave.exe" };
        var lookup = new LookupResult { Release = new ReleaseInfo { Tag = tag, Date = built.AddDays(5) } };
        Assert.Equal(status, StatusEngine.BuildRow(app, lookup, new ExeInfo(true, installed, built), 3, goldSelf: false).Status);
        Assert.Equal("159.1.101.68", VersionCompare.AsReleased("159.1.101.68", "o/other"));
    }
}
