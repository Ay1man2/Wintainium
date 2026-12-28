using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Tests.Status;

/// <summary>X-48: an update that only changes the ending, such as 1.0.0-rc.2 to rc.3 or to 1.0.0, isn't missed.</summary>
public sealed class TestVersionTests
{
    private static readonly DateTime Built = new(2026, 12, 1, 12, 0, 0, DateTimeKind.Utc);

    private static string StatusOf(string version, string tag, double? daysAfterBuild, DateTime? exeWhenSeen = null, int? graceDays = null)
    {
        var entry = new JsonObject { ["name"] = "Paper Kite", ["source"] = "github", ["repo"] = "example/paper-kite", ["exe"] = "/x/kite.exe" };
        if (graceDays is int g)
        {
            entry["graceDays"] = g;
        }

        var release = new ReleaseInfo { Tag = tag, Date = daysAfterBuild is double d ? Built.AddDays(d) : null, ExeWhenSeen = exeWhenSeen };
        return StatusEngine.BuildRow(new AppEntry(entry), new LookupResult { Release = release }, new ExeInfo(true, version, Built), 3, false).Status;
    }

    [Theory]
    [InlineData("1.0.0-rc.2", "v1.0.0-rc.3", 2.0)]
    [InlineData("1.0.0-beta.4", "v1.0.0-rc.1", 2.0)]
    [InlineData("1.0.0-rc.2", "v1.0.0", 4.0)]
    public void A_later_release_is_an_update(string version, string tag, double days) => Assert.Equal(Statuses.Update, StatusOf(version, tag, days));

    /// <summary>A program that still calls itself rc.2, or beta, in the release after it.</summary>
    [Theory]
    [InlineData("1.0.0-rc.2", "v1.0.0-rc.3", 0.01)]
    [InlineData("1.0.0-rc.2", "v1.0.0-rc.3", 0.9)]
    [InlineData("1.0.0-rc.2", "v1.0.0", 0.01)]
    [InlineData("1.0.0-beta", "v1.0.0", 2.9)]
    [InlineData("1.0.0-rc.2", "v1.0.0", -5.0)]
    public void A_program_built_for_the_release_is_up_to_date(string version, string tag, double days) =>
        Assert.Equal(Statuses.UpToDate, StatusOf(version, tag, days));

    [Theory]
    [InlineData("1.0.0-rc.3", "v1.0.0-rc.3")]
    [InlineData("1.0.0-rc.3", "v1.0.0-rc.2")]
    [InlineData("1.0.0", "v1.0.0-rc.3")]
    [InlineData("2.9.181-qt", "v2.9.181")]
    [InlineData("1.0.0-dev", "v1.0.0")]
    public void Nothing_else_becomes_an_update(string version, string tag) => Assert.Equal(Statuses.UpToDate, StatusOf(version, tag, 100));

    [Fact]
    public void Grace_days_and_sources_without_dates()
    {
        Assert.Equal(Statuses.UpToDate, StatusOf("1.0.0-rc.2", "v1.0.0", 10, graceDays: 30));
        Assert.Equal(Statuses.Update, StatusOf("1.0.0-rc.2", "v1.0.0-rc.3", 10, graceDays: 30));
        Assert.Equal(Statuses.UpToDate, StatusOf("1.0.0-rc.2", "v1.0.0", null));
        Assert.Equal(Statuses.Update, StatusOf("1.0.0-rc.2", "v1.0.0", 0, exeWhenSeen: Built));
        Assert.Equal(Statuses.UpToDate, StatusOf("1.0.0-rc.2", "v1.0.0", 0, exeWhenSeen: Built.AddDays(-9)));
    }
}
