using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Session;

public sealed class EntryEditsTests : IDisposable
{
    private readonly TempDir dir = new();
    private readonly FakeHttp http = new();
    private readonly HttpClient client;
    private readonly MemoryLog log = new();

    public EntryEditsTests() => client = http.Client();

    public void Dispose()
    {
        client.Dispose();
        http.Dispose();
        dir.Dispose();
    }

    private static string Esc(string path) => path.Replace("\\", "\\\\", StringComparison.Ordinal);

    /// <summary>A session whose list holds one entry (the JSON given) and a row for it.</summary>
    private (AppSession Session, AppRow Row) Open(string entryJson, IReadOnlyList<ReleaseAsset>? assets = null)
    {
        dir.Write("wintainium-apps.json", $"[ {entryJson}, {{ \"name\": \"Other\", \"exe\": \"o.exe\", \"source\": \"manual\" }} ]");
        AppSession s = AppSession.Open(dir.Path, log, new FakeProtector(), client);
        AppEntry e = s.List.Entries[0];
        var row = new AppRow
        {
            Entry = e,
            Status = Statuses.UpToDate,
            Installed = "1.0",
            Latest = "2.0",
            Released = "",
            Methods = e.Update,
            Page = "",
            Exe = e.ExpandedExe,
            Assets = assets ?? [],
        };
        return (s, row);
    }

    private static string? CheckFolder(string folder, AppRow row, IEnumerable<string> broad) =>
        EntryEdits.CheckZipFolder(folder, row.App, row.Entry.ExpandedExe, "Pick the program first", broad);

    // ---- the program ----

    [Fact]
    public void Change_exe_refuses_shortcuts_other_files_and_missing_files()
    {
        Assert.Equal("That is a shortcut. Pick the program it opens (the .exe) instead.", EntryEdits.CheckExe(dir.Write("a.lnk", "x")));
        Assert.Equal("Pick a program file (.exe).", EntryEdits.CheckExe(dir.Write("a.txt", "x")));
        Assert.Equal("No file was picked.", EntryEdits.CheckExe(" "));
        Assert.StartsWith("Not found: ", EntryEdits.CheckExe(dir.File("missing.exe")), StringComparison.Ordinal);
        Assert.Null(EntryEdits.CheckExe(dir.Write("A/a.EXE", "x")));
    }

    [Fact]
    public void Change_exe_is_not_offered_for_mods_or_wintainium_itself()
    {
        (AppSession s, AppRow mod) = Open("""{ "name": "Mod", "exe": "p.ips", "installDir": "M", "installedTag": "v1", "source": "github", "repo": "o/m" }""");
        using (s)
        {
            Assert.NotNull(EntryEdits.CannotChangeExe(mod));
        }

        (AppSession s2, AppRow self) = Open($$"""{ "name": "Wintainium", "exe": "w.exe", "source": "github", "repo": "{{Wintainium.Core.AppInfo.Repo}}" }""");
        using (s2)
        {
            Assert.Equal("Wintainium's own row always points at itself.", EntryEdits.CannotChangeExe(self));
            Assert.Equal("Wintainium updates itself.", EntryEdits.CannotSwitchToZip(self));
        }
    }

    // ---- the folder zip updates unpack into ----

    [Fact]
    public void Switch_to_zip_refuses_a_folder_without_the_exe_and_broad_folders()
    {
        string exe = dir.Write("Desktop/xemu.exe", "x");
        Directory.CreateDirectory(dir.File("Apps/xemu"));
        (AppSession s, AppRow row) = Open($$"""{ "name": "xemu", "exe": "{{Esc(exe)}}", "source": "github", "repo": "xemu-project/xemu", "update": ["download"] }""");
        using (s)
        {
            string? notThere = CheckFolder(dir.File("Apps/xemu"), row, []);
            Assert.Contains("is not in that folder", notThere, StringComparison.Ordinal);
            Assert.Contains("Pick the program first", notThere, StringComparison.Ordinal);

            string? broad = CheckFolder(dir.File("Desktop"), row, [dir.File("Desktop") + Path.DirectorySeparatorChar]);
            Assert.Contains("holds much more than one app", broad, StringComparison.Ordinal);

            string root = Path.GetPathRoot(dir.Path)!;
            Assert.Contains("holds much more than one app", CheckFolder(root, row, []), StringComparison.Ordinal);
            Assert.StartsWith("Folder not found: ", CheckFolder(dir.File("nope"), row, []), StringComparison.Ordinal);
            Assert.Null(CheckFolder(dir.File("Desktop"), row, []));
        }
    }

    [Theory]
    [InlineData("""{ "name": "I", "exe": "i.exe", "source": "itch", "url": "https://a.itch.io/i" }""", "itch.io downloads go through its website, so Wintainium can't unpack them.")]
    [InlineData("""{ "name": "M", "exe": "m.exe", "source": "manual" }""", "M has no release files to download.")]
    [InlineData("""{ "name": "D", "exe": "d.exe", "source": "manual", "downloadUrl": "https://example.org/{version}/d.zip" }""", null)]
    [InlineData("""{ "name": "G", "exe": "g.exe", "source": "GitHub", "repo": "o/g" }""", null)]
    [InlineData("""{ "name": "F", "exe": "f.exe", "source": "gitea", "api": "https://codeberg.org/api" }""", null)]
    [InlineData("""{ "name": "P", "exe": "p.exe", "source": "dolphin", "api": "https://dolphin-emu.org/api" }""", null)]
    public void Switch_to_zip_needs_release_files(string json, string? why)
    {
        (AppSession s, AppRow row) = Open(json);
        using (s)
        {
            Assert.Equal(why, EntryEdits.CannotSwitchToZip(row));
        }
    }

    [Fact]
    public void Switch_to_zip_refuses_a_folder_that_holds_a_broad_folder()
    {
        string exe = dir.Write("Users/me/Apps/x/x.exe", "x");
        Directory.CreateDirectory(dir.File("Users/me/AppData"));
        (AppSession s, AppRow row) = Open($$"""{ "name": "x", "exe": "{{Esc(exe)}}", "source": "github", "repo": "o/x", "update": ["download"] }""");
        string[] broad = [dir.File("Users/me"), dir.File("Users/me/AppData")];
        using (s)
        {
            Assert.Contains("holds much more than one app", CheckFolder(dir.File("Users"), row, broad), StringComparison.Ordinal);
            Assert.Contains("holds much more than one app", CheckFolder(dir.File("Users/me"), row, broad), StringComparison.Ordinal);
            Assert.Null(CheckFolder(dir.File("Users/me/Apps/x"), row, broad));
        }
    }

    [Fact]
    public void Broad_folders_include_the_folder_above_the_profile()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        Assume(profile.Length > 0);
        Assert.Contains(Path.GetDirectoryName(profile.TrimEnd(Path.DirectorySeparatorChar)), EntryEdits.BroadFolders());
    }

    [Fact]
    public void Change_exe_keeps_the_variable_form_of_the_path()
    {
        string name = "WINTAINIUM_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(name, dir.File("Local"));
        try
        {
            string sep = Path.DirectorySeparatorChar.ToString();
            string oldExe = $"%{name}%{sep}Old{sep}a.exe";
            Assert.Equal($"%{name}%{sep}New{sep}a.exe", EntryEdits.KeepVariables(oldExe, dir.File("Local/New/a.exe")));
            Assert.Equal(dir.File("Other/a.exe"), EntryEdits.KeepVariables(oldExe, dir.File("Other/a.exe")));
            Assert.Equal(dir.File("Local/a.exe"), EntryEdits.KeepVariables(dir.File("Local/Old/a.exe"), dir.File("Local/a.exe")));
            Assert.Equal(dir.File("Local/a.exe"), EntryEdits.KeepVariables("%NO_SUCH_WINTAINIUM_VAR%" + sep + "a.exe", dir.File("Local/a.exe")));
        }
        finally
        {
            Environment.SetEnvironmentVariable(name, null);
        }
    }

    private static void Assume(bool condition)
    {
        if (!condition)
        {
            throw new InvalidOperationException("test needs a user profile folder");
        }
    }
}
