using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Wintainium.Core.Json;

namespace Wintainium.Core.Install;

/// <summary>The versions an update went between, as the row showed them.</summary>
/// <param name="From">What was installed: a version, a tag or a date.</param>
/// <param name="To">The release's tag.</param>
public sealed record UpdateVersions(string From, string To);

/// <summary>A file as an update left it.</summary>
/// <param name="Path">Relative to the app folder.</param>
/// <param name="Existed">The app folder had this file before, so the backup has the old one.</param>
internal sealed record RecordedFile(string Path, long Size, long Ticks, string Sha256, bool Existed);

/// <summary>
/// What a zip update, or replacing an .exe (X-62), did (X-28), saved in its backup folder once the update is complete. Undo needs it
/// to tell the release's own files from saves and settings, which must stay.
/// </summary>
internal sealed record UpdateRecord
{
    public const string FileName = "wintainium-update.json";

    /// <summary>The backup folder's own name. A record that ended up in another folder describes nothing there.</summary>
    public required string Backup { get; init; }

    public required UpdateVersions Versions { get; init; }

    /// <summary>"installedTag" before the update; "" for apps that have none.</summary>
    public string OldTag { get; init; } = "";

    /// <summary>"installedRelease" before the update (X-71); null when the entry had none.</summary>
    public JsonNode? OldRelease { get; init; }

    /// <summary>The file the app is tracked by, also when the release didn't write it.</summary>
    public required RecordedFile Program { get; init; }

    /// <summary>The program's file name before an update that renamed it (X-63); "" when it kept its name.</summary>
    public string Previous { get; init; } = "";

    public required IReadOnlyList<RecordedFile> Files { get; init; }

    /// <summary>Folders the release added, parents first.</summary>
    public IReadOnlyList<string> NewFolders { get; init; } = [];

    /// <summary>What was in the way of the release, and the name it was kept under (X-33).</summary>
    public IReadOnlyList<(string Path, string KeptAs)> MovedAside { get; init; } = [];

    /// <summary>Describes the files as they are now, so only call it when the update is complete.</summary>
    public static UpdateRecord Of(FolderUpdate update, string dir, string backup, string program, UpdateVersions versions, string oldTag, JsonNode? oldRelease = null)
    {
        string Rel(string path) => Path.GetRelativePath(dir, path);
        List<RecordedFile> files = [.. update.Written.Select(w => Describe(w.Path, Rel(w.Path), w.Existed))];
        string own = Rel(program);
        return new UpdateRecord
        {
            Backup = Path.GetFileName(backup),
            Versions = versions,
            OldTag = oldTag,
            OldRelease = oldRelease,
            Program = files.Find(f => f.Path.Equals(own, StringComparison.OrdinalIgnoreCase)) ?? Describe(program, own, existed: true),
            Files = files,
            NewFolders = [.. update.NewFolders.Select(Rel)],
            MovedAside = [.. update.MovedAside.Select(m => (Rel(m.Path), Rel(m.KeptAs)))],
        };
    }

    /// <summary>
    /// True when the file is still the one the update left. Its date alone can change without its
    /// content, for example when the download mark is removed; then the content decides. With
    /// <paramref name="quick"/>, the same size and date are enough; without it, only the content counts.
    /// </summary>
    public static bool Unchanged(string path, RecordedFile file, bool quick)
    {
        FileInfo now = Real(path);
        return now.Exists && now.Length == file.Size && ((quick && now.LastWriteTimeUtc.Ticks == file.Ticks) || Hash(now.FullName) == file.Sha256);
    }

    public static bool SameContent(string a, string b) =>
        File.Exists(a) && File.Exists(b) && Real(a).Length == Real(b).Length && Hash(a) == Hash(b);

    public void Save(string backupDir) => JsonFiles.WriteFileAtomic(Path.Combine(backupDir, FileName), ToJson(), keepBackup: false);

    /// <summary>The record in a backup folder, or null when there is none that can be used.</summary>
    public static UpdateRecord? Load(string backupDir)
    {
        string file = Path.Combine(backupDir, FileName);
        try
        {
            return File.Exists(file) && JsonFiles.ReadFile(file) is JsonObject o && FromJson(o) is UpdateRecord r
                && r.Backup.Equals(Path.GetFileName(backupDir), StringComparison.OrdinalIgnoreCase) && r.StaysInside(backupDir) ? r : null;
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException or ArgumentException or NullReferenceException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private bool StaysInside(string dir)
    {
        string root = Path.GetFullPath(dir) + Path.DirectorySeparatorChar;
        return Files.Select(f => f.Path).Append(Program.Path).Append(Previous.Length > 0 ? Previous : Program.Path).Concat(NewFolders).Concat(MovedAside.SelectMany(m => new[] { m.Path, m.KeptAs }))
            .All(p => p.Length > 0 && Path.GetFullPath(Path.Combine(root, p)).StartsWith(root, StringComparison.OrdinalIgnoreCase));
    }

    internal static RecordedFile Describe(string path, string rel, bool existed)
    {
        FileInfo f = Real(path);
        return new RecordedFile(rel, f.Length, f.LastWriteTimeUtc.Ticks, Hash(f.FullName), existed);
    }

    /// <summary>The file itself when <paramref name="path"/> is a link: a link's own date never changes.</summary>
    private static FileInfo Real(string path)
    {
        var f = new FileInfo(path);
        return f.LinkTarget is not null && f.ResolveLinkTarget(returnFinalTarget: true) is FileInfo target ? target : f;
    }

    private static string Hash(string path)
    {
        using FileStream s = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(s));
    }

    private JsonObject ToJson()
    {
        var o = new JsonObject
        {
            ["backup"] = Backup,
            ["from"] = Versions.From,
            ["to"] = Versions.To,
            ["oldTag"] = OldTag,
            ["program"] = ToJson(Program),
            ["files"] = new JsonArray([.. Files.Select(ToJson)]),
            ["newFolders"] = new JsonArray([.. NewFolders.Select(f => (JsonNode)f)]),
            ["movedAside"] = new JsonArray([.. MovedAside.Select(m => (JsonNode)new JsonObject { ["path"] = m.Path, ["keptAs"] = m.KeptAs })]),
        };
        if (Previous.Length > 0)
        {
            o["previous"] = Previous;
        }

        if (OldRelease is not null)
        {
            o["oldRelease"] = OldRelease.DeepClone();
        }

        return o;
    }

    private static JsonNode ToJson(RecordedFile f) => new JsonObject
    {
        ["path"] = f.Path,
        ["size"] = f.Size,
        ["ticks"] = f.Ticks,
        ["sha256"] = f.Sha256,
        ["existed"] = f.Existed,
    };

    private static UpdateRecord FromJson(JsonObject o) => new()
    {
        Backup = (string)o["backup"]!,
        Versions = new UpdateVersions((string)o["from"]!, (string)o["to"]!),
        OldTag = (string)o["oldTag"]!,
        Program = FileOf(o["program"]!),
        Previous = (string?)o["previous"] ?? "",
        OldRelease = o["oldRelease"] as JsonObject,
        Files = [.. o["files"]!.AsArray().Select(f => FileOf(f!))],
        NewFolders = [.. o["newFolders"]!.AsArray().Select(f => (string)f!)],
        MovedAside = [.. o["movedAside"]!.AsArray().Select(m => ((string)m!["path"]!, (string)m["keptAs"]!))],
    };

    private static RecordedFile FileOf(JsonNode f) =>
        new((string)f["path"]!, (long)f["size"]!, (long)f["ticks"]!, (string)f["sha256"]!, (bool)f["existed"]!);
}
