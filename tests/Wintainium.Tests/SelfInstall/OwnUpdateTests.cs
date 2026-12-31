using Wintainium.Core.SelfInstall;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.SelfInstall;

/// <summary>What the box after an update of Wintainium itself says and may delete (X-59).</summary>
[Collection("own update")] // both use this process's environment
public sealed class OwnUpdateTests : IDisposable
{
    private static readonly Version V090 = new(0, 9, 0, 0);
    private readonly TempDir dir = new();

    public void Dispose() => dir.Dispose();

    private string Install => dir.File("Programs/Wintainium");

    private string Exe => dir.File("Programs/Wintainium/Wintainium.exe");

    private string Download => dir.File("Downloads/Wintainium.exe");

    [Fact]
    public void Only_a_newer_version_over_an_installed_one_is_an_update()
    {
        Assert.Null(OwnUpdate.Before(Install, V090, Download)); // first install

        dir.Write("Programs/Wintainium/Wintainium.exe", "old");
        Assert.Null(OwnUpdate.Before(Install, V090, Download, _ => null)); // unknown version
        Assert.Equal(new Version(0, 7, 0, 0), OwnUpdate.Before(Install, V090, Download, _ => new Version(0, 7, 0, 0))?.From);

        dir.Write("Programs/Wintainium/" + SelfInstaller.Marker, "0.8.0.0");
        Assert.Equal(new OwnUpdate(new Version(0, 8, 0, 0), Download), OwnUpdate.Before(Install, V090, Download));

        dir.Write("Programs/Wintainium/" + SelfInstaller.Marker, "0.9.0.0");
        Assert.Null(OwnUpdate.Before(Install, V090, Download)); // a repair of the same version
    }

    [Fact]
    public void The_started_copy_gets_the_update_once()
    {
        var env = new Dictionary<string, string?>();
        var update = new OwnUpdate(new Version(0, 8, 0, 0), Download);
        update.Give(env);

        Assert.Equal(update, OwnUpdate.Take(env.GetValueOrDefault, n => env.Remove(n)));
        Assert.Empty(env);
        Assert.Null(OwnUpdate.Take(env.GetValueOrDefault, n => env.Remove(n)));
    }

    [Fact(DisplayName = "X-60: only the exe started by UPDATE knows that the person agreed, and only once")]
    public void Agreed_reaches_only_the_started_exe()
    {
        string? me = Environment.ProcessPath;
        Assert.False(OwnUpdate.TakeAgreed(me));
        Assert.True(OwnUpdate.StartAgreed(() => OwnUpdate.TakeAgreed(me)));
        Assert.False(OwnUpdate.StartAgreed(() => OwnUpdate.TakeAgreed(Exe) || OwnUpdate.TakeAgreed(me))); // another copy's UPDATE; gone after the first look
        Assert.Throws<InvalidOperationException>(() => OwnUpdate.StartAgreed(() => throw new InvalidOperationException()));
        Assert.False(OwnUpdate.TakeAgreed(me));
    }

    [Theory]
    [InlineData("0.8.0.0", "Wintainium.exe")]
    [InlineData("0.8.0.0", "")]
    [InlineData("old", null)]
    public void Unusable_values_show_no_box(string from, string? file)
    {
        var env = new Dictionary<string, string?>
        {
            ["WINTAINIUM_UPDATED_FROM"] = from,
            ["WINTAINIUM_UPDATED_FILE"] = file ?? Download,
        };
        Assert.Null(OwnUpdate.Take(env.GetValueOrDefault, n => env.Remove(n)));
        Assert.Empty(env);
    }

    [Fact]
    public void The_folder_is_named_the_way_people_know_it()
    {
        string downloads = dir.File("Downloads");
        string desktop = dir.File("Desktop");
        string At(string file) => new OwnUpdate(V090, dir.File(file)).Where(downloads, desktop);

        Assert.Equal("from your Downloads folder", At("Downloads/Wintainium.exe"));
        Assert.Equal($"from your {Path.Combine("Downloads", "Wintainium")} folder", At("Downloads/Wintainium/Wintainium.exe"));
        Assert.Equal("from your Desktop", At("Desktop/Wintainium (1).exe"));
        Assert.Equal($"from {dir.File("Downloads2")}", At("Downloads2/Wintainium.exe"));
        Assert.Equal($"from {downloads}", new OwnUpdate(V090, Download).Where(null, null));
    }

    [Fact]
    public void Only_the_file_that_was_installed_may_be_deleted()
    {
        var update = new OwnUpdate(V090, Download);
        dir.Write("Programs/Wintainium/Wintainium.exe", "new exe");
        Assert.ThrowsAny<IOException>(() => update.IsStillTheDownload(Exe));

        dir.Write("Downloads/Wintainium.exe", "new exe");
        Assert.True(update.IsStillTheDownload(Exe));

        // another file under the same name: other size, then only other content
        dir.Write("Downloads/Wintainium.exe", "something else");
        Assert.False(update.IsStillTheDownload(Exe));
        dir.Write("Downloads/Wintainium.exe", "NEW exe");
        Assert.False(update.IsStillTheDownload(Exe));

        Assert.False(new OwnUpdate(V090, Exe).IsStillTheDownload(Exe)); // never the installed copy
    }
}
