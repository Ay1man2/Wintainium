using System.Globalization;
using System.IO;
using System.Text.Json.Nodes;

namespace Wintainium.WindowTest;

/// <summary>
/// A temporary data folder with made-up apps. Every lookup is already in the cache and stays
/// fresh, so the window has a full list without the network.
/// </summary>
internal sealed class SampleData : IDisposable
{
    public const string Updatable = "Paper Kite";
    public const string UpToDate = "Copper Lantern";
    public const string Missing = "Velvet Compass";
    public const string Manual = "Quiet Harbor";
    public const string AlsoUpToDate = "Amber Notebook";

    /// <summary>One .exe with its version in its name; only in the list after <see cref="AddSingleExe"/>.</summary>
    public const string Single = "Tin Whistle";

    public const string SingleFile = "tin-whistle-1.2.exe";

    public const string WindowsFile = "app-win-x64.zip";
    public const string OtherFile = "app-linux-x64.tar.gz";

    /// <summary>Two files that fit a PC equally well, so neither is suggested.</summary>
    public static readonly string[] AlikeFiles = ["app-16x10.zip", "app-21x9.zip"];

    /// <summary>The order the list shows them in: updates, problems, manual checks, up to date.</summary>
    public static readonly string[] InListOrder = [Updatable, Missing, Manual, AlsoUpToDate, UpToDate];

    private readonly JsonArray apps = [];
    private readonly JsonObject cache = [];
    private readonly JsonObject single;
    private readonly byte[] listAtStart;

    public SampleData()
    {
        Folder = Directory.CreateTempSubdirectory("wintainium-window-test-").FullName;
        Add(Updatable, installed: "v1.0.0", latest: "v1.2.0", update: ["zip", "page"], files: [OtherFile, WindowsFile], digests: true);
        Add(UpToDate, installed: "v3.1.0", latest: "v3.1.0", update: ["zip"], files: AlikeFiles);
        Add(AlsoUpToDate, installed: "v2.0.0", latest: "v2.0.0", update: ["page"]);
        Add(Missing, installed: "v0.9.0", latest: "v0.9.0", update: ["page"], programExists: false);
        Add(Single, installed: "", latest: "v1.3", update: ["download", "page"], programExists: false, files: ["tin-whistle-1.3.exe"]);
        single = apps[^1]!.AsObject();
        apps.Remove(single);
        single.Remove("installedTag");
        apps.Add(new JsonObject { ["name"] = Manual, ["exe"] = Program(Manual, create: true), ["source"] = "manual" });

        File.WriteAllText(ListFile, apps.ToJsonString());
        File.WriteAllText(Path.Combine(Folder, "wintainium-cache.json"), cache.ToJsonString());
        File.WriteAllText(SettingsFile, new JsonObject
        {
            ["setupDone"] = true,
            ["cacheMinutes"] = 600000,
            ["installRoot"] = Path.Combine(Folder, "installs"),
            ["downloadDir"] = Path.Combine(Folder, "downloads"),
        }.ToJsonString());
        listAtStart = File.ReadAllBytes(ListFile);

        // a save that was cut off yesterday
        string leftover = Path.Combine(Folder, $".wintainium-cache.json.{Guid.NewGuid():N}.tmp");
        File.WriteAllText(leftover, "{");
        File.SetLastWriteTimeUtc(leftover, DateTime.UtcNow.AddDays(-1));
    }

    /// <summary>Temp files of saves in the data folder.</summary>
    public IReadOnlyList<string> TempFiles => [.. Directory.GetFiles(Folder, "*.tmp").Select(f => Path.GetFileName(f))];

    public string Folder { get; }

    /// <summary>A program file that exists.</summary>
    public string AnyProgram => Program(UpToDate, create: false);

    /// <summary>True while wintainium-apps.json is byte for byte what the test wrote.</summary>
    public bool ListUnchanged => File.ReadAllBytes(ListFile).AsSpan().SequenceEqual(listAtStart);

    /// <summary>The font in wintainium-settings.json, or null.</summary>
    public string? SavedFont => (string?)JsonNode.Parse(File.ReadAllText(SettingsFile))!["font"];

    /// <summary>The colors picked for own tags, then for sources, in wintainium-settings.json.</summary>
    public string SavedColors
    {
        get
        {
            JsonNode saved = JsonNode.Parse(File.ReadAllText(SettingsFile))!;
            return $"{saved["tagColors"]?.ToJsonString()} {saved["sourceColors"]?.ToJsonString()}";
        }
    }

    private string SettingsFile => Path.Combine(Folder, "wintainium-settings.json");

    /// <summary>What wintainium-apps.json says about an app now, or null when it isn't in it.</summary>
    public JsonObject? Saved(string appName) => JsonNode.Parse(File.ReadAllText(ListFile))!.AsArray()
        .Select(a => a!.AsObject()).FirstOrDefault(a => a["name"]!.GetValue<string>() == appName);

    /// <summary>Puts the list back as the test wrote it.</summary>
    public void RestoreList() => File.WriteAllBytes(ListFile, listAtStart);

    /// <summary>Adds <see cref="Single"/> to the list, older than its release. Called <paramref name="file"/>.</summary>
    public void AddSingleExe(string file = SingleFile)
    {
        string exe = Path.Combine(Folder, "apps", Single, file);
        single["exe"] = exe;
        Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
        File.WriteAllText(exe, "MZ made-up program, never started");
        File.SetLastWriteTimeUtc(exe, new DateTime(2025, 6, 1, 0, 0, 0, DateTimeKind.Utc));
        JsonArray list = JsonNode.Parse(File.ReadAllText(ListFile))!.AsArray();
        list.Add(single.DeepClone());
        File.WriteAllText(ListFile, list.ToJsonString());
    }

    /// <summary>Adds an app that isn't on this PC to an exported list, as if it came from another one.</summary>
    public static void AddToExport(string file, string name)
    {
        JsonNode list = JsonNode.Parse(File.ReadAllText(file))!;
        list["apps"]!.AsArray().Add(new JsonObject
        {
            ["name"] = name,
            ["exe"] = $@"C:\Not on this PC\{name}\{name}.exe",
            ["source"] = "github",
            ["repo"] = "example/" + name.Replace(' ', '-'),
            ["update"] = new JsonArray("zip", "page"),
        });
        File.WriteAllText(file, list.ToJsonString());
    }

    private string ListFile => Path.Combine(Folder, "wintainium-apps.json");

    public void Dispose()
    {
        try
        {
            Directory.Delete(Folder, recursive: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Console.WriteLine($"Could not delete {Folder}: {ex.Message}");
        }
    }

    private void Add(string name, string installed, string latest, string[] update, bool programExists = true, string[]? files = null, bool digests = false)
    {
        string repo = "example/" + name.Replace(' ', '-');
        apps.Add(new JsonObject
        {
            ["name"] = name,
            ["exe"] = Program(name, programExists),
            ["source"] = "github",
            ["repo"] = repo,
            ["update"] = new JsonArray([.. update.Select(u => (JsonNode)u)]),
            ["installedTag"] = installed,
        });
        cache[name] = new JsonObject
        {
            ["Tag"] = latest,
            ["Date"] = "2026-01-15T12:00:00Z",
            ["Page"] = $"https://github.com/{repo}/releases/tag/{latest}",
            ["Assets"] = new JsonArray([.. (files ?? [WindowsFile]).Select(f => (JsonNode)new JsonObject
            {
                ["name"] = f,
                ["browser_download_url"] = $"https://github.com/{repo}/releases/download/{latest}/{f}",
                ["digest"] = digests ? "sha256:" + new string('0', 64) : "",
            })]),
            ["Notes"] = $"What changed in {name}",
            ["Fetched"] = DateTime.UtcNow.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
        };
    }

    private string Program(string name, bool create)
    {
        string exe = Path.Combine(Folder, "apps", name, name + ".exe");
        if (create)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(exe)!);
            File.WriteAllText(exe, "made-up program, never started");
        }

        return exe;
    }
}
