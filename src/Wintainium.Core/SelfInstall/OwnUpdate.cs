using System.Security.Cryptography;

namespace Wintainium.Core.SelfInstall;

/// <summary>
/// X-59: a downloaded Wintainium.exe just replaced an older installed copy. It hands this to the copy
/// it starts, which says so and offers to remove the download.
/// </summary>
/// <param name="From">The version that was installed before.</param>
/// <param name="File">The full path of the download.</param>
public sealed record OwnUpdate(Version From, string File)
{
    private const string FromVariable = "WINTAINIUM_UPDATED_FROM";
    private const string FileVariable = "WINTAINIUM_UPDATED_FILE";
    private const string AgreedVariable = "WINTAINIUM_UPDATE_AGREED";

    /// <summary>
    /// The update that installing <paramref name="own"/> from <paramref name="download"/> will be; ask before
    /// installing. Null for a first install, a repair of the same version and an unknown old version.
    /// </summary>
    public static OwnUpdate? Before(string installDir, Version own, string download, Func<string, Version?>? exeVersion = null) =>
        SelfInstaller.InstalledVersion(installDir, exeVersion) is Version from && own > from ? new OwnUpdate(from, download) : null;

    /// <summary>The variables for the copy that is started next.</summary>
    public void Give(IDictionary<string, string?> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        environment[FromVariable] = From.ToString();
        environment[FileVariable] = File;
    }

    /// <summary>
    /// What <see cref="Give"/> left, or null. Cleared at once, so apps started from Wintainium don't get it.
    /// </summary>
    public static OwnUpdate? Take(Func<string, string?>? get = null, Action<string>? clear = null)
    {
        get ??= Environment.GetEnvironmentVariable;
        clear ??= name => Environment.SetEnvironmentVariable(name, null);
        string? from = get(FromVariable);
        string? file = get(FileVariable);
        clear(FromVariable);
        clear(FileVariable);
        return Version.TryParse(from, out Version? v) && !string.IsNullOrEmpty(file) && Path.IsPathFullyQualified(file)
            ? new OwnUpdate(v, file)
            : null;
    }

    /// <summary>
    /// X-60: runs <paramref name="start"/>, which starts the new Wintainium.exe, so that it knows that UPDATE was
    /// clicked in this copy and doesn't ask again. It is told which copy: a portable one can't agree for the installed one.
    /// </summary>
    public static bool StartAgreed(Func<bool> start)
    {
        ArgumentNullException.ThrowIfNull(start);
        Environment.SetEnvironmentVariable(AgreedVariable, Environment.ProcessPath);
        try
        {
            return start();
        }
        finally
        {
            Environment.SetEnvironmentVariable(AgreedVariable, null);
        }
    }

    /// <summary>True when <see cref="StartAgreed"/> in the copy at <paramref name="installedExe"/> started this process. Cleared at once.</summary>
    public static bool TakeAgreed(string? installedExe)
    {
        bool yes = Environment.GetEnvironmentVariable(AgreedVariable) is { Length: > 0 } by && string.Equals(by, installedExe, StringComparison.OrdinalIgnoreCase);
        Environment.SetEnvironmentVariable(AgreedVariable, null);
        return yes;
    }

    /// <summary>
    /// Where the download is, in words: "from your Downloads folder", "from your Downloads\Wintainium folder",
    /// "from your Desktop", or "from" and the whole folder.
    /// </summary>
    public string Where(string? downloads, string? desktop)
    {
        string folder = Path.GetDirectoryName(File) ?? "";
        if (!string.IsNullOrEmpty(desktop) && SelfInstaller.SameFolder(folder, desktop))
        {
            return "from your Desktop";
        }

        if (!string.IsNullOrEmpty(downloads))
        {
            string inside = Path.GetRelativePath(downloads, folder);
            if (inside == ".")
            {
                return "from your Downloads folder";
            }

            if (!Path.IsPathRooted(inside) && inside != ".." && !inside.StartsWith(".." + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            {
                return $"from your {Path.Combine("Downloads", inside)} folder";
            }
        }

        return $"from {folder}";
    }

    /// <summary>
    /// True when the download may be removed: it is still the same file that was installed, byte for byte,
    /// and not the installed copy itself. A file saved under that name since then is somebody else's.
    /// </summary>
    public bool IsStillTheDownload(string installedExe)
    {
        if (string.Equals(Path.GetFullPath(File), Path.GetFullPath(installedExe), StringComparison.OrdinalIgnoreCase)
            || new FileInfo(File).Length != new FileInfo(installedExe).Length)
        {
            return false;
        }

        return Hash(File).AsSpan().SequenceEqual(Hash(installedExe));
    }

    private static byte[] Hash(string file)
    {
        using FileStream f = new(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        return SHA256.HashData(f);
    }
}
