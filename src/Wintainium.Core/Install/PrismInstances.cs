using System.Text.Json;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Json;

namespace Wintainium.Core.Install;

/// <summary>One Minecraft setup in Prism Launcher.</summary>
/// <param name="Loader">Modrinth's name for its mod loader, or "" without one.</param>
/// <param name="GameFolder">The folder that holds mods, resourcepacks and so on.</param>
public sealed record PrismInstance(string Name, string GameVersion, string Loader, string GameFolder);

/// <summary>
/// Finds Prism Launcher's instances, to know which Minecraft version and loader a mods folder is for.
/// Only reads two small files per instance; Prism's own files are never changed.
/// </summary>
public static class PrismInstances
{
    private static readonly (string Uid, string Loader)[] Loaders =
    [
        ("net.fabricmc.fabric-loader", "fabric"),
        ("org.quiltmc.quilt-loader", "quilt"),
        ("net.neoforged", "neoforge"),
        ("net.minecraftforge", "forge"),
    ];

    /// <summary>The instances of an installed Prism and of every portable one in the list, by name.</summary>
    public static IReadOnlyList<PrismInstance> Find(IEnumerable<AppEntry> apps, string? appData = null)
    {
        ArgumentNullException.ThrowIfNull(apps);
        appData ??= Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        IEnumerable<string> folders = apps
            .Select(a => a.ExpandedExe)
            .Where(e => Path.GetFileName(e).Equals("prismlauncher.exe", StringComparison.OrdinalIgnoreCase))
            .Select(e => Path.GetDirectoryName(e) ?? "");
        if (appData.Length > 0)
        {
            folders = folders.Prepend(Path.Combine(appData, "PrismLauncher"));
        }

        return [.. folders
            .Where(Path.IsPathFullyQualified)
            .Select(InstancesFolder)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .SelectMany(Folders)
            .Select(Read)
            .OfType<PrismInstance>()
            .OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase)];
    }

    /// <summary>The instance a folder such as &lt;instance&gt;/minecraft/mods belongs to, or null.</summary>
    public static PrismInstance? Of(string folder)
    {
        string dir = folder;
        for (int up = 0; up < 4 && !string.IsNullOrEmpty(dir); up++)
        {
            if (File.Exists(Path.Combine(dir, "mmc-pack.json")))
            {
                return Read(dir);
            }

            dir = Path.GetDirectoryName(dir) ?? "";
        }

        return null;
    }

    private static PrismInstance? Read(string dir)
    {
        try
        {
            if (JsonFiles.ReadFile(Path.Combine(dir, "mmc-pack.json")) is not JsonObject pack)
            {
                return null;
            }

            var parts = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (JsonObject c in (pack.GetField("components") as JsonArray ?? []).OfType<JsonObject>())
            {
                parts[c.GetString("uid")] = c.GetString("version");
            }

            if (!parts.TryGetValue("net.minecraft", out string? game) || game.Length == 0)
            {
                return null;
            }

            string old = Path.Combine(dir, ".minecraft");
            return new PrismInstance(
                Setting(Path.Combine(dir, "instance.cfg"), "name") is { Length: > 0 } n ? n : Path.GetFileName(dir),
                game,
                Loaders.FirstOrDefault(l => parts.ContainsKey(l.Uid)).Loader ?? "",
                Directory.Exists(old) ? old : Path.Combine(dir, "minecraft"));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return null;
        }
    }

    private static string InstancesFolder(string prism)
    {
        string set = Setting(Path.Combine(prism, "prismlauncher.cfg"), "InstanceDir");
        return Path.GetFullPath(Path.Combine(prism, set.Length > 0 ? set : "instances"));
    }

    private static string[] Folders(string dir)
    {
        try
        {
            return Directory.Exists(dir) ? Directory.GetDirectories(dir) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>One value of Prism's ini files, or "".</summary>
    private static string Setting(string file, string key)
    {
        try
        {
            string? line = File.Exists(file) ? File.ReadLines(file).FirstOrDefault(l => l.StartsWith(key + "=", StringComparison.Ordinal)) : null;
            return line is null ? "" : line[(key.Length + 1)..].Trim().Trim('"').Replace(@"\\", @"\", StringComparison.Ordinal);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return "";
        }
    }
}
