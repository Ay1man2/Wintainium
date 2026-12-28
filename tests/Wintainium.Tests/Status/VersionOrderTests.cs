using Wintainium.Core.Status;

namespace Wintainium.Tests.Status;

/// <summary>X-42: the Installed and Latest columns sort by version number.</summary>
public sealed class VersionOrderTests
{
    private static VersionCell Number(string text) => new(text, false, "");

    private static VersionCell Dim(string text) => new(text, true, "");

    [Fact]
    public void Numbers_sort_by_value()
    {
        string[] order =
        [
            "0.0.406", "0.2.1.4344", "2.6-alpha", "2.6-beta.2", "2.6-beta.10", "2.6-rc1", "2.6", "2.6-2", "2.6.3", "2.18.9 (cached)", "2.18.10",
            "2.56.1", "2.56.1.2", "3-rc1", "3", "3.0.1", "10.66", "2612", "2800.4305.2302.701", "99999999999999999999.1",
        ];
        VersionCell[] cells = [.. order.Select(Number)];
        Assert.Equal(order, cells.Reverse().Order().Select(c => c.Text));
        for (int i = 0; i < cells.Length; i++)
        {
            for (int k = 0; k < cells.Length; k++)
            {
                Assert.Equal(i.CompareTo(k), Math.Sign(cells[i].CompareTo(cells[k])));
            }
        }
    }

    [Theory]
    [InlineData("2.6", "2.6.0")]
    [InlineData("2.6", "2.6 (cached)")]
    [InlineData("v1.2.3", "1.2.3")]
    [InlineData("1.02", "1.2")]
    [InlineData("app-v5", "5")]
    public void Same_version(string a, string b) => Assert.Equal(0, VersionOrder.Compare(a, b));

    [Fact]
    public void Numbers_then_builds_then_empty_cells()
    {
        VersionCell[] cells = [VersionCell.Empty, Dim("nightly"), Dim("Build 2026-12-26"), Number("10.1"), Dim("Build 2025-02-07"), Number("9.8")];
        Assert.Equal(["9.8", "10.1", "Build 2025-02-07", "Build 2026-12-26", "nightly", ""], cells.Order().Select(c => c.Text));
        Assert.Equal([2, 1, 1, 0, 1, 0], cells.Select(c => c.Kind));
    }
}
