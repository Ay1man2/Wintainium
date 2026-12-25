using System.Text.RegularExpressions;

namespace Wintainium.Core.Install;

/// <summary>Tells a setup program, which installs the app somewhere else, from a download that is the app itself (X-35).</summary>
public static partial class SetupFiles
{
    /// <summary>The builder's marks sit in the program part at the start; the packed files behind it aren't read.</summary>
    private const int MarkerBytes = 4 * 1024 * 1024;

    private static readonly byte[][] Markers =
    [
        [.. "Nullsoft.NSIS"u8],
        [.. "JR.Inno.Setup"u8],
        [.. ".wixburn"u8],
        [.. "InstallShield"u8],
    ];

    /// <summary>What the file name says: true for a setup program, false for the app itself or an archive, null when it doesn't say.</summary>
    public static bool? ByName(string? fileName)
    {
        string name = fileName ?? "";
        string ext = Path.GetExtension(name);
        if (ext.Equals(".msi", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase) || AppItself().IsMatch(name))
        {
            return false;
        }

        return Setup().IsMatch(name) ? true : null;
    }

    /// <summary>True when the file was made by a well-known setup builder. Some portable apps are packed with one too, so this alone isn't proof.</summary>
    public static bool HasMarker(string file)
    {
        using FileStream s = File.OpenRead(file);
        byte[] start = new byte[(int)Math.Min(s.Length, MarkerBytes)];
        int read = s.ReadAtLeast(start, start.Length, throwOnEndOfStream: false);
        return Markers.Any(m => start.AsSpan(0, read).IndexOf(m) >= 0);
    }

    [GeneratedRegex(@"portable|standalone|uninstall|no[-_. ]?(setup|install)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex AppItself();

    [GeneratedRegex(@"setup|install", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Setup();
}
