using System.Runtime.InteropServices;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>"Which file?" offers the Windows download for this PC first; the other files follow.</summary>
public sealed class AssetRankingTests
{
    // The release files a tester saw for xemu 0.8.139, in the order GitHub listed them.
    private static readonly string[] Xemu =
    [
        "xemu-0.8.139-aarch64.AppImage",
        "xemu-0.8.139-dbg-aarch64.AppImage",
        "xemu-0.8.139-dbg-x86_64.AppImage",
        "xemu-0.8.139-macos-universal.zip",
        "xemu-0.8.139-windows-arm64-pdb.zip",
        "xemu-0.8.139-windows-arm64.zip",
        "xemu-0.8.139-windows-x86_64-pdb.zip",
        "xemu-0.8.139-windows-x86_64.zip",
        "xemu-0.8.139-x86_64.AppImage",
        "xemu-0.8.139.tar.zst",
    ];

    // DuckStation-style names: "symbols" files, a mac build and a checksum list.
    private static readonly string[] DuckStation =
    [
        "DuckStation-arm64.AppImage",
        "DuckStation-x64.AppImage",
        "duckstation-mac-release.zip",
        "duckstation-windows-arm64-release-symbols.zip",
        "duckstation-windows-arm64-release.zip",
        "duckstation-windows-x64-release-symbols.zip",
        "duckstation-windows-x64-release.zip",
        "SHA256SUMS",
    ];

    // PCSX2-style names: 7z archives, "Qt" in the name, a macOS tar.xz.
    private static readonly string[] Pcsx2 =
    [
        "pcsx2-v2.2.0-linux-appimage-x64-Qt.AppImage",
        "pcsx2-v2.2.0-macos-Qt.tar.xz",
        "pcsx2-v2.2.0-windows-x64-Qt-symbols.7z",
        "pcsx2-v2.2.0-windows-x64-Qt.7z",
    ];

    // Cemu-style names: an Ubuntu zip that also says x64, and a dmg.
    private static readonly string[] Cemu =
    [
        "cemu-2.6-macos-12-x64.dmg",
        "cemu-2.6-ubuntu-22.04-x64.zip",
        "Cemu-2.6-x86_64.AppImage",
        "cemu-2.6-windows-x64.zip",
    ];

    private static IReadOnlyList<string> Order(string[] names, Architecture os) =>
        [.. AssetRanking.Order([.. names.Select(n => new ReleaseAsset(n, "https://dl.example/" + n))], os).Select(a => a.Name)];

    private static string? Suggested(string[] names) =>
        AssetRanking.Suggested([.. names.Select(n => new ReleaseAsset(n, "https://dl.example/" + n))], Architecture.X64)?.Name;

    [Fact(DisplayName = "xemu: the Windows x86_64 zip comes first on an x64 PC")]
    public void Xemu_x64_zip_first()
    {
        IReadOnlyList<string> o = Order(Xemu, Architecture.X64);
        Assert.Equal("xemu-0.8.139-windows-x86_64.zip", o[0]);
        Assert.Equal("xemu-0.8.139-windows-arm64.zip", o[1]); // still a Windows program, below the x64 one
        Assert.Equal(Xemu.Length, o.Count);
        Assert.Equal(Xemu.Order(), o.Order()); // nothing dropped or doubled
    }

    [Fact(DisplayName = "xemu: pdb, dbg, AppImage, macOS and source files go to the bottom")]
    public void Xemu_extras_at_the_bottom()
    {
        IReadOnlyList<string> o = Order(Xemu, Architecture.X64);
        string[] bottom = [.. o.Skip(2)];
        Assert.Equal(
            [
                "xemu-0.8.139-aarch64.AppImage",
                "xemu-0.8.139-dbg-aarch64.AppImage",
                "xemu-0.8.139-dbg-x86_64.AppImage",
                "xemu-0.8.139-macos-universal.zip",
                "xemu-0.8.139-windows-arm64-pdb.zip",
                "xemu-0.8.139-windows-x86_64-pdb.zip",
                "xemu-0.8.139-x86_64.AppImage",
                "xemu-0.8.139.tar.zst",
            ],
            bottom); // in the release's own order
    }

    [Fact(DisplayName = "xemu: the Windows arm64 zip comes first on an ARM64 PC, x64 next")]
    public void Xemu_arm64_zip_first_on_arm()
    {
        IReadOnlyList<string> o = Order(Xemu, Architecture.Arm64);
        Assert.Equal("xemu-0.8.139-windows-arm64.zip", o[0]);
        Assert.Equal("xemu-0.8.139-windows-x86_64.zip", o[1]);
    }

    [Fact(DisplayName = "DuckStation: the x64 release zip first, symbols and SHA256SUMS below")]
    public void DuckStation_order()
    {
        IReadOnlyList<string> o = Order(DuckStation, Architecture.X64);
        Assert.Equal(["duckstation-windows-x64-release.zip", "duckstation-windows-arm64-release.zip"], o.Take(2));
        Assert.Equal("SHA256SUMS", o[^1]);
    }

    [Fact(DisplayName = "PCSX2: the Windows 7z first, not its symbols")]
    public void Pcsx2_order() =>
        Assert.Equal("pcsx2-v2.2.0-windows-x64-Qt.7z", Order(Pcsx2, Architecture.X64)[0]);

    [Fact(DisplayName = "Cemu: the Windows zip first, not the Ubuntu zip")]
    public void Cemu_order() =>
        Assert.Equal("cemu-2.6-windows-x64.zip", Order(Cemu, Architecture.X64)[0]);

    [Theory(DisplayName = "matching ignores case: '<name>'")]
    [InlineData("APP-WINDOWS-X86_64.ZIP", "app-windows-x86_64-PDB.zip")]
    [InlineData("App-Win64.zip", "App-Linux-x64.tar.gz")]
    [InlineData("App-x64-Setup.EXE", "App-x64-Setup.exe.SHA256")]
    public void Case_is_ignored(string best, string other) =>
        Assert.Equal(best, Order([other, best], Architecture.X64)[0]);

    [Fact(DisplayName = "darwin is not a Windows name")]
    public void Darwin_is_not_windows() =>
        Assert.Equal("tool-x64.zip", Order(["tool-darwin-x64.zip", "tool-x64.zip"], Architecture.X64)[0]);

    [Fact(DisplayName = "64-bit before 32-bit on an x64 PC")]
    public void X64_before_x86() =>
        Assert.Equal(["tool-win64.zip", "tool-win32.zip"], Order(["tool-win32.zip", "tool-win64.zip"], Architecture.X64));

    [Fact(DisplayName = "files with nothing to tell them apart keep the release's order")]
    public void Ties_keep_order() =>
        Assert.Equal(["b.zip", "a.zip", "c.exe"], Order(["b.zip", "a.zip", "c.exe"], Architecture.X64));

    [Theory(DisplayName = "a likely match for this PC: '<name>'")]
    [InlineData("xemu-0.8.139-windows-x86_64.zip", true)]
    [InlineData("tool.zip", true)]
    [InlineData("xemu-0.8.139-windows-arm64.zip", false)]
    [InlineData("tool-win32.zip", false)]
    [InlineData("xemu-0.8.139-x86_64.AppImage", false)]
    public void Likely_match(string name, bool likely) =>
        Assert.Equal(likely, AssetRanking.IsLikelyMatch(name, Architecture.X64));

    [Theory(DisplayName = "a clear winner is suggested")]
    [InlineData("tool-x64.zip", "tool-arm64.zip", "tool-x86.zip", "tool-x64.zip")]
    [InlineData("tool-windows.zip", "tool.zip", "tool-windows.zip", "tool-windows-symbols.zip")]
    [InlineData("tool-x64.zip", "tool-x64-PDBs.zip", "tool-x64.zip")]
    [InlineData("mod-1.2.zip", "mod-1.2.zip", "mod-1.2-src.zip", "mod-1.2.zip.sha256")]
    public void Clear_winner_is_suggested(string best, params string[] names) =>
        Assert.Equal(best, Suggested(names));

    [Theory(DisplayName = "files that tie for best are not suggested")]
    [InlineData("mod-16x10.zip", "mod-21x9.zip", "mod-32x9.zip")] // screen shapes
    [InlineData("tool-x64-setup.exe", "tool-x64.zip", "tool-arm64.zip")] // installer or zip of one build
    [InlineData("tool-linux.tar.gz", "tool-win-x64-full.7z", "tool-win-x64-lite.7z")] // a lower file between them
    [InlineData("tool-linux.tar.gz", "tool-macos.dmg")] // nothing for Windows
    public void Tie_is_not_suggested(params string[] names) =>
        Assert.Null(Suggested(names));

    [Fact(DisplayName = "real release lists still get a suggestion")]
    public void Real_lists_keep_their_suggestion()
    {
        Assert.Equal("xemu-0.8.139-windows-x86_64.zip", Suggested(Xemu));
        Assert.Equal("duckstation-windows-x64-release.zip", Suggested(DuckStation));
        Assert.Equal("pcsx2-v2.2.0-windows-x64-Qt.7z", Suggested(Pcsx2));
        Assert.Equal("cemu-2.6-windows-x64.zip", Suggested(Cemu));
        Assert.Null(Suggested([]));
    }

    [Fact(DisplayName = "Which file? with a tie for best selects nothing and keeps the release's order")]
    public void Picker_with_a_tie_selects_nothing()
    {
        AppRow row = Row(
            new ReleaseAsset("mod-1.2-src.zip", "https://dl.example/src"),
            new ReleaseAsset("mod-1.2-21x9.zip", "https://dl.example/21"),
            new ReleaseAsset("mod-1.2-16x10.zip", "https://dl.example/16"));
        var prompts = new FakePrompts();
        prompts.Choices.Enqueue(1);
        Assert.Equal("https://dl.example/16", AssetPicker.Select(row, prompts)!.Url);
        Assert.Equal("Which file?: mod-1.2-21x9.zip | mod-1.2-16x10.zip | mod-1.2-src.zip", prompts.Asked[0]);
        Assert.Null(Assert.Single(prompts.EnterPicks));
    }

    [Fact(DisplayName = "Which file? lists the best file first, marks it, and selects it")]
    public void Picker_offers_best_first()
    {
        // names whose order doesn't depend on the test machine's architecture
        AppRow row = Row(
            new ReleaseAsset("tool-1.2-windows-pdb.zip", "https://dl.example/pdb"),
            new ReleaseAsset("tool-1.2-linux.tar.gz", "https://dl.example/tar"),
            new ReleaseAsset("tool-1.2-windows.zip", "https://dl.example/win"));
        var prompts = new FakePrompts();
        prompts.Choices.Enqueue(0);
        PickedFile got = AssetPicker.Pick(row, prompts);
        Assert.False(got.Cancelled);
        Assert.Equal("tool-1.2-windows.zip", got.File!.Name);
        Assert.Equal("Which file?: tool-1.2-windows.zip  (suggested) | tool-1.2-windows-pdb.zip | tool-1.2-linux.tar.gz", prompts.Asked[0]);
        Assert.Equal(0, Assert.Single(prompts.EnterPicks));
    }

    [Fact(DisplayName = "Which file? without a suggested file selects nothing")]
    public void Picker_without_suggestion_selects_nothing()
    {
        AppRow row = Row(
            new ReleaseAsset("tool-1.2.jar", "https://dl.example/jar"),
            new ReleaseAsset("tool-1.2-docs.jar", "https://dl.example/docs"));
        var prompts = new FakePrompts();
        prompts.Choices.Enqueue(null);
        PickedFile got = AssetPicker.Pick(row, prompts);
        Assert.Null(got.File);
        Assert.True(got.Cancelled);
        Assert.DoesNotContain(AssetPicker.SuggestedMark, prompts.Asked[0], StringComparison.Ordinal);
        Assert.Null(Assert.Single(prompts.EnterPicks));
    }

    [Fact(DisplayName = "Which file? picks the file on the chosen row, not the release's order")]
    public void Picker_maps_the_row_to_the_shown_file()
    {
        AppRow row = Row(
            new ReleaseAsset("tool-1.2-windows-pdb.zip", "https://dl.example/pdb"),
            new ReleaseAsset("tool-1.2-windows.zip", "https://dl.example/win"));
        var prompts = new FakePrompts();
        prompts.Choices.Enqueue(1);
        Assert.Equal("https://dl.example/pdb", AssetPicker.Select(row, prompts)!.Url);
    }

    private static AppRow Row(params ReleaseAsset[] assets) => new()
    {
        Entry = new AppEntry(JsonNode.Parse("""{ "name": "Tool" }""")!.AsObject()),
        Status = Statuses.Update,
        Installed = "1.1",
        Latest = "v1.2",
        LatestTag = "v1.2",
        Released = "2026-11-20",
        Methods = ["download", "page"],
        Page = "https://gh/tool/releases/tag/v1.2",
        Exe = "",
        Assets = assets,
    };
}
