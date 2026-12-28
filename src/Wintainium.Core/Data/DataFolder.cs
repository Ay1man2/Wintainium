using System.Text.RegularExpressions;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Data;

/// <summary>
/// The folder that holds the user's data files, next to the app (or the folder given with --data).
/// Names are the same as in v0.3.0 so both versions share them.
/// </summary>
public sealed partial class DataFolder
{
    public const string AppsFileName = "wintainium-apps.json";
    public const string SettingsFileName = "wintainium-settings.json";
    public const string CacheFileName = "wintainium-cache.json";
    public const string TokenFileName = "wintainium-token.xml";
    public const string VirusTotalKeyFileName = "wintainium-virustotal.xml";

    /// <summary>Written next to Wintainium by its installer; marks an installed copy.</summary>
    public const string InstalledVersionFileName = "installed-version.txt";

    /// <summary>A save takes well under a second; a temp file this old belongs to none that is running.</summary>
    private static readonly TimeSpan LeftoverAge = TimeSpan.FromMinutes(10);

    public DataFolder(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        Path = System.IO.Path.GetFullPath(path);
    }

    public string Path { get; }

    public string AppsFile => System.IO.Path.Combine(Path, AppsFileName);

    public string SettingsFile => System.IO.Path.Combine(Path, SettingsFileName);

    public string CacheFile => System.IO.Path.Combine(Path, CacheFileName);

    public string TokenFile => System.IO.Path.Combine(Path, TokenFileName);

    public string VirusTotalKeyFile => System.IO.Path.Combine(Path, VirusTotalKeyFileName);

    /// <summary>
    /// Deletes the temp files of saves that were cut off, for example when the PC lost power. Only names
    /// that Wintainium's own saves give them, and only old ones: another Wintainium may be saving right now.
    /// </summary>
    public void DeleteLeftovers(DateTime utcNow)
    {
        try
        {
            foreach (string file in Directory.EnumerateFiles(Path, "*.tmp"))
            {
                if (SaveTemp().IsMatch(System.IO.Path.GetFileName(file)) && File.GetLastWriteTimeUtc(file) < utcNow - LeftoverAge)
                {
                    File.Delete(file);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // they do no harm; the next start tries again
        }
    }

    /// <summary>wintainium-*.json or .xml, then the 32 digits and .tmp that JsonFiles and TokenFile add.</summary>
    [GeneratedRegex(@"^\.?wintainium-[a-z]+\.(json|xml)\.[0-9a-f]{32}\.tmp\z", RegexOptions.CultureInvariant)]
    private static partial Regex SaveTemp();

    /// <summary>
    /// Versions before 0.2 used emu-*.json / emu-token.xml; copy them to the new names once,
    /// only when the new file doesn't exist yet (D-09).
    /// </summary>
    public void MigrateLegacyFiles(ILog? log = null)
    {
        (string Old, string New)[] pairs =
        [
            ("emu-apps.json", AppsFileName),
            ("emu-cache.json", CacheFileName),
            ("emu-token.xml", TokenFileName),
        ];
        foreach ((string oldName, string newName) in pairs)
        {
            string oldPath = System.IO.Path.Combine(Path, oldName);
            string newPath = System.IO.Path.Combine(Path, newName);
            if (File.Exists(oldPath) && !File.Exists(newPath))
            {
                try
                {
                    File.Copy(oldPath, newPath);
                }
                catch (IOException ex)
                {
                    log?.Write($"Could not copy {oldName} to {newName}: {ex.Message}", LogColor.Yellow);
                }
            }
        }
    }
}
