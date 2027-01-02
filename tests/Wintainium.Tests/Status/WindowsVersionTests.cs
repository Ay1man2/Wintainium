using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Status;

/// <summary>X-39: a program without a version inside gets the one Windows lists, so an old version isn't "up to date".</summary>
public sealed class WindowsVersionTests : IDisposable
{
    private readonly TempDir dir = new();

    public void Dispose() => dir.Dispose();

    private static InstalledProgram Listed(string version, string program = "", string folder = "", string date = "", bool part = false) =>
        new("HKLM/" + version + program, "Copper Lantern", program, folder, "") { IsApp = true, IsPart = part, Version = version, Date = date };

    private static string Of(string exe, params InstalledProgram[] apps) => WindowsVersion.Of(exe, "Copper Lantern", new DateTime(2026, 12, 10, 12, 0, 0, DateTimeKind.Utc), apps);

    [Fact]
    public void Version_of_exactly_this_program()
    {
        string exe = dir.Write("lantern/lantern.exe", "x");
        string folder = Path.GetDirectoryName(exe)!;
        string other = dir.Write("other/other.exe", "x");
        Assert.Equal("5.0", Of(exe, Listed("5.0", $"\"{exe}\",0"), Listed("9.0", other)));
        Assert.Equal("5.0", Of(exe, Listed("v5.0", folder: folder)));
        // the program itself goes before the folder it is in
        Assert.Equal("5.0", Of(exe, Listed("5.0", exe), Listed("7.1", folder: folder)));
        Assert.Equal("", Of(exe, Listed("9.0", other)));
        Assert.Equal("", Of(exe, Listed("5.0", exe, part: true)));
        Assert.Equal("", Of(exe, Listed("build 12", exe)));
        Assert.Equal("", Of("", Listed("5.0")));
    }

    [Fact]
    public void A_plugin_in_the_same_folder_is_not_the_app()
    {
        string exe = dir.Write("lantern/lantern.exe", "x");
        string folder = Path.GetDirectoryName(exe)!;
        InstalledProgram plugin = Listed("9.0", dir.Write("lantern/unins000.exe", "x"), folder) with { Name = "Moth Plugin" };
        Assert.Equal("", Of(exe, plugin));
        InstalledProgram app = Listed("5.0", dir.Write("lantern/unins001.exe", "x"), folder) with { Name = "Copper Lantern 5.0 (x64)" };
        Assert.Equal("5.0", Of(exe, plugin, app));
        Assert.Equal("5.0", Of(exe, plugin with { Program = "" }, app));
        // another name, but nothing says it is another program
        Assert.Equal("5.0", Of(exe, Listed("5.0", folder: folder) with { Name = "CL Suite" }));
    }

    [Fact]
    public void Unclear_or_outdated_entries_are_not_used()
    {
        string exe = dir.Write("lantern/lantern.exe", "x");
        Assert.Equal("", Of(exe, Listed("5.0", exe), Listed("5.1", exe)));
        // the program changed after its setup ran: it updated itself
        Assert.Equal("", Of(exe, Listed("5.0", exe, date: "20261201")));
        Assert.Equal("5.0", Of(exe, Listed("5.0", exe, date: "20261210")));
        Assert.Equal("5.0", Of(exe, Listed("5.0", exe, date: "20261224")));
    }

    [Theory]
    [InlineData("5.0", false, Statuses.Update, "5.0")]
    [InlineData("5.1", false, Statuses.UpToDate, "5.1")]
    [InlineData(null, false, Statuses.UpToDate, null)] // nothing listed: the dates decide, as before
    [InlineData("5.0", true, Statuses.UpToDate, "v5.1")] // the release Wintainium installed goes first
    public async Task Listed_version_decides(string? listed, bool tagged, string status, string? shown)
    {
        string exe = dir.Write("lantern/lantern.exe", "x"); // written now, so by date it is newer than the release
        var http = new FakeHttp().OnJson(
            "https://api.github.com/repos/example/lantern/releases/latest",
            """{ "tag_name": "v5.1", "published_at": "2026-01-01T00:00:00Z", "html_url": "https://github.com/example/lantern", "assets": [] }""");
        using HttpClient client = http.Client();
        var app = new JsonObject { ["name"] = "Copper Lantern", ["exe"] = exe, ["source"] = "github", ["repo"] = "example/lantern" };
        if (tagged)
        {
            app["installedTag"] = "v5.1";
        }

        var lookup = new ReleaseLookup(new ReleaseSources(client), ReleaseCache.Load(dir.File(DataFolder.CacheFileName)), 60);
        var windows = new Windows(listed is null ? [] : [Listed(listed, exe)]);
        AppRow row = Assert.Single(await new AppRows(lookup, new FileExeProbe(), null, windows)
            .BuildAsync([new AppEntry(app)], Settings.Load(dir.File(DataFolder.SettingsFileName)), force: false));
        Assert.Equal(status, row.Status);
        Assert.Equal(shown ?? File.GetLastWriteTime(exe).ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture), row.Installed);
    }

    [Theory]
    [InlineData(false, "replace file")]
    [InlineData(true, "download")]
    public async Task Update_via_says_what_an_update_will_do_to_a_single_exe(bool installed, string via)
    {
        string exe = dir.Write("lantern/lantern.exe", "x");
        var http = new FakeHttp().OnJson(
            "https://api.github.com/repos/example/lantern/releases/latest",
            """{ "tag_name": "v5.1", "published_at": "2026-01-01T00:00:00Z", "html_url": "https://github.com/example/lantern", "assets": [{ "name": "lantern-5.1.exe", "browser_download_url": "https://github.com/example/lantern/releases/download/v5.1/lantern-5.1.exe" }] }""");
        using HttpClient client = http.Client();
        var app = new JsonObject { ["name"] = "Copper Lantern", ["exe"] = exe, ["source"] = "github", ["repo"] = "example/lantern", ["update"] = new JsonArray("download", "page") };
        var lookup = new ReleaseLookup(new ReleaseSources(client), ReleaseCache.Load(dir.File(DataFolder.CacheFileName)), 60);
        AppRow row = Assert.Single(await new AppRows(lookup, new FileExeProbe(), null, new Windows(installed ? [Listed("5.0", exe)] : []))
            .BuildAsync([new AppEntry(app)], Settings.Load(dir.File(DataFolder.SettingsFileName)), force: false));
        Assert.Equal(via, row.Via);
    }

    private sealed class Windows(params InstalledProgram[] apps) : IInstalledPrograms
    {
        public IReadOnlyList<InstalledProgram> List() => apps;
    }
}
