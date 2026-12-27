using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Tests.Status;

/// <summary>X-41: one format for the Installed and Latest columns.</summary>
public sealed class VersionTextTests
{
    private static readonly DateTime Written = new(2026, 11, 24, 12, 0, 0);
    private static readonly DateTime Released = new(2026, 12, 26, 12, 0, 0);

    private static (VersionCell Installed, VersionCell Latest) Cells(string version, string latest, string status = Statuses.Update, string tag = "", DateTime? written = null) =>
        VersionText.Cells(new(version, tag, written ?? Written), new(latest, Released, false), status);

    [Theory]
    [InlineData("v0.1.6", "0.1.6")]
    [InlineData("10.68", "10.68")]
    [InlineData("2612", "2612")]
    [InlineData("V2", "2")]
    [InlineData("v.1.2", "1.2")]
    [InlineData("r1234", "1234")]
    [InlineData("build-1234", "1234")]
    [InlineData("release-1.2.3", "1.2.3")]
    [InlineData("Release1.2.3", "1.2.3")]
    [InlineData("n8.1", "8.1")]
    [InlineData("Paper-Kite-0.10.3", "0.10.3")]
    [InlineData("Kite2 v0.4", "0.4")]
    [InlineData("2127.1.1", "2127.1.1")]
    [InlineData("2024.11.1", "2024.11.1")]
    [InlineData("v2.56.1.windows.2", "2.56.1.2")]
    [InlineData("v2.52.0.windows.1", "2.52.0")]
    [InlineData("1.3.356+eaff2d3", "1.3.356")]
    [InlineData("v1.17-123-gabcdef1", "1.17-123")]
    [InlineData("2.9.181.0", "2.9.181")]
    [InlineData("1.2.0", "1.2.0")]
    [InlineData("1, 2, 3, 4", "1.2.3.4")]
    [InlineData("2.9.181-qt", "2.9.181")]
    [InlineData("1.2.3-win64", "1.2.3")]
    [InlineData("v2.0.0-rc1", "2.0.0-rc1")]
    [InlineData("v2.0.0-beta.3", "2.0.0-beta.3")]
    [InlineData("1.3.0-dev.abc1234", "1.3.0-dev")]
    [InlineData("1.2.3a", "1.2.3a")]
    [InlineData("1.2.3-2", "1.2.3-2")]
    [InlineData("v0.5.0-2026-12-20", "0.5.0")]
    [InlineData("1.21-0.5.3", "1.21-0.5.3")]
    [InlineData("2506a", "2506a")]
    [InlineData("v3-rc1", "3-rc1")]
    [InlineData("v12-beta2", "12-beta2")]
    [InlineData("app-v5", "5")]
    [InlineData("v2-win64", "2")]
    [InlineData("v3-rc1-windows-x64", "3-rc1")]
    [InlineData("MyApp1.2.3", "1.2.3")]
    [InlineData("MyApp1.2.3-2026-12-20", "1.2.3")]
    [InlineData("qt6-v1.2.3", "1.2.3")]
    [InlineData("1.2.3-prerelease", "1.2.3-prerelease")]
    [InlineData("1.2.3-pre-release.2", "1.2.3-pre-release.2")]
    [InlineData("1.2.3-SNAPSHOT", "1.2.3-SNAPSHOT")]
    public void Version_numbers(string name, string shown)
    {
        VersionCell c = Cells("0.0.1", name).Latest;
        Assert.Equal(shown, c.Text);
        Assert.False(c.Dim);
        Assert.Equal("Release name: " + name, c.Tip);
        Assert.Equal(shown, Cells(name, "v9999.9").Installed.Text);
    }

    [Theory]
    [InlineData("continuous", "Build 2026-12-26")]
    [InlineData("latest", "Build 2026-12-26")]
    [InlineData("9f27f98", "Build 2026-12-26")]
    [InlineData("1234e56", "Build 2026-12-26")]
    [InlineData("1234567a", "Build 2026-12-26")]
    [InlineData("b1234567", "Build 2026-12-26")]
    [InlineData("build-1234567a", "Build 2026-12-26")]
    [InlineData("app-v5-9f27f98", "Build 2026-12-26")]
    [InlineData("build-127867be7ace3eb40b2bd0123456789abcdef012", "Build 2026-12-26")]
    [InlineData("KiteLauncher4Qt-2026-12-20-9f27f98", "Build 2026-12-20")]
    [InlineData("nightly-20261220", "Build 2026-12-20")]
    [InlineData("20261220", "Build 2026-12-20")]
    public void No_version_number_shows_the_build_date(string name, string shown)
    {
        VersionCell c = Cells("0.0.1", name).Latest;
        Assert.Equal(shown, c.Text);
        Assert.True(c.Dim);
        Assert.Equal("Release name: " + name, c.Tip);
    }

    [Fact]
    public void Each_cell_is_decided_on_its_own()
    {
        (VersionCell installed, VersionCell latest) = Cells("", "v1.2.11");
        Assert.Equal(new VersionCell("Build 2026-11-24", true, "No version number inside. The program file is from 2026-11-24."), installed);
        Assert.Equal("1.2.11", latest.Text);

        (installed, latest) = Cells("0.2.1.4344", "continuous");
        Assert.Equal(new VersionCell("0.2.1.4344", false, "Installed version: 0.2.1.4344"), installed);
        Assert.True(latest.Dim);

        // a program that gives its name as its version
        Assert.Equal("Build 2026-11-24", Cells("kite", "0.10.5").Installed.Text);
        Assert.Equal("Build 2026-11-24", Cells("0.0.0.0", "0.10.5").Installed.Text);
    }

    [Fact]
    public void Up_to_date_reads_the_same_in_both()
    {
        (VersionCell installed, VersionCell latest) = Cells("2.6.0.0", "v2.6", Statuses.UpToDate);
        Assert.Equal("2.6", installed.Text);
        Assert.Equal("2.6", latest.Text);
        Assert.Equal("Installed version: 2.6.0.0", installed.Tip);

        // built a day before the release came out
        (installed, _) = Cells("", "latest", Statuses.UpToDate, written: Released.AddDays(-1));
        Assert.Equal("Build 2026-12-26", installed.Text);
        Assert.Contains("2026-12-25", installed.Tip, StringComparison.Ordinal);

        // but nothing is made up: a newer file keeps its date, and a date doesn't become a version
        Assert.Equal("Build 2026-12-27", Cells("", "latest", Statuses.UpToDate, written: Released.AddDays(1)).Installed.Text);
        Assert.Equal("Build 2026-12-25", Cells("", "v2.6", Statuses.UpToDate, written: Released.AddDays(-1)).Installed.Text);
        Assert.Equal("2.7", Cells("2.7", "v2.6", Statuses.UpToDate).Installed.Text);
    }

    [Fact]
    public void An_update_never_shows_the_same_text_twice()
    {
        (VersionCell installed, VersionCell latest) = Cells("", "v1.2.3-qt2", tag: "v1.2.3");
        Assert.Equal("1.2.3", installed.Text);
        Assert.Equal("1.2.3-qt2", latest.Text);

        // the full numbers are the same too: the original names
        (installed, latest) = Cells("", "v2-win64", tag: "v2");
        Assert.Equal(("v2", "v2-win64"), (installed.Text, latest.Text));
        (installed, latest) = Cells("", "1.2.3", tag: "v1.2.3");
        Assert.Equal(("v1.2.3", "1.2.3"), (installed.Text, latest.Text));

        (installed, latest) = Cells("", "20261226-9f27f98", tag: "20261226-1111aaa");
        Assert.Equal("20261226-1111aaa", installed.Text);
        Assert.Equal("20261226-9f27f98", latest.Text);
        Assert.True(latest.Dim);
    }

    [Theory]
    [InlineData("nightly-2026-12-20", "2026-12-26", "2026-12-20", 3)]
    [InlineData("nightly", "2026-12-20", "2026-12-20", 0)]
    [InlineData("nightly-2026-12-20", null, "2026-12-20", 3)]
    public void An_update_from_a_program_without_a_version_keeps_its_date(string tag, string? released, string written, int grace)
    {
        static DateTime At(string day, int hour) => DateTime.Parse(day, System.Globalization.CultureInfo.InvariantCulture).AddHours(hour).ToUniversalTime();
        var app = new AppEntry(new JsonObject { ["name"] = "Paper Kite", ["source"] = "github", ["repo"] = "example/paper-kite", ["exe"] = "/x/kite.exe" });
        DateTime file = At(written, 9);
        var release = new ReleaseInfo { Tag = tag, Date = released is null ? null : At(released, 12), ExeWhenSeen = released is null ? file : null };
        AppRow row = StatusEngine.BuildRow(app, new LookupResult { Release = release }, new ExeInfo(true, "", file), grace, false);
        Assert.Equal(Statuses.Update, row.Status);
        Assert.Equal(("Build 2026-12-20", true), (row.InstalledCell.Text, row.InstalledCell.Dim));
        Assert.Equal((tag, true), (row.LatestCell.Text, row.LatestCell.Dim));
    }

    [Fact]
    public void Recorded_releases()
    {
        Assert.Equal("1.2.0", Cells("", "v1.3.0", tag: "v1.2.0").Installed.Text);
        Assert.Equal("Build 2026-12-26", Cells("", "9f27f98", Statuses.UpToDate, tag: "9f27f98").Installed.Text);
        // the file's date says nothing about a mod, and "nightly" may be an earlier nightly
        Assert.Equal(new VersionCell("nightly", true, "Installed release: nightly"), Cells("", "nightly", Statuses.UpToDate, tag: "nightly").Installed);
        Assert.Equal("unknown", Cells("", "v1.3.0", tag: "unknown").Installed.Text);
    }

    [Fact]
    public void Cached_and_missing_parts()
    {
        VersionCell c = VersionText.Cells(new("1.0", "", Written), new("v1.1", null, true), Statuses.Update).Latest;
        Assert.Equal("1.1 (cached)", c.Text);
        Assert.StartsWith("Release name: v1.1", c.Tip, StringComparison.Ordinal);
        // no release date: the name is all there is
        Assert.Equal("continuous", VersionText.Cells(new("1.0", "", Written), new("continuous", null, false), Statuses.UpToDate).Latest.Text);
        Assert.Equal((VersionCell.Empty, VersionCell.Empty), VersionText.Cells(new("", "", null), null, Statuses.ExeNotFound));
    }

    [Fact]
    public void Rows_keep_the_original_text_for_everything_else()
    {
        var app = new AppEntry(new JsonObject { ["name"] = "Copper Lantern", ["source"] = "github", ["repo"] = "example/copper-lantern", ["exe"] = "/x/lantern.exe" });
        var lookup = new LookupResult { Release = new ReleaseInfo { Tag = "v2.56.1.windows.2", Date = Released.ToUniversalTime(), Page = "", Assets = [] } };
        AppRow row = StatusEngine.BuildRow(app, lookup, new ExeInfo(true, "2.52.0.windows.1", Written.ToUniversalTime()), 3, false);
        Assert.Equal(("2.52.0.windows.1", "v2.56.1.windows.2", "v2.56.1.windows.2"), (row.Installed, row.Latest, row.LatestTag));
        Assert.Equal(("2.52.0", "2.56.1.2"), (row.InstalledCell.Text, row.LatestCell.Text));
        Assert.Equal(Statuses.Update, row.Status);
    }
}
