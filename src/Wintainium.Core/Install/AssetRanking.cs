using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Install;

/// <summary>
/// Puts the release files most likely to be the Windows download for this PC first in "Which file?".
/// Files for other systems, debug symbols, sources and checksum files go to the bottom; nothing is removed.
/// </summary>
public static class AssetRanking
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(1);

    // Debug symbols, sources, other systems and checksum or signature files: never the program itself.
    private static readonly Regex NotTheProgram = new(
        @"(?<![a-z0-9])(pdbs?|dbg|debug|debuginfo|symbols?|src|sources?|linux|ubuntu|debian|fedora|freebsd|macos|osx|mac|darwin|apple|android|ios|checksums?|sha\d*sums?)(?![a-z0-9])"
        + @"|\.(pdb|tar(\.[a-z0-9]+)?|tgz|tbz2?|txz|zst|gz|bz2|xz|appimage|dmg|pkg|deb|rpm|apk|aab|ipa|flatpak|flatpakref|snap|zsync|sha\d*|md5|sig|asc|minisig|pem|txt|json|ya?ml|blockmap)$",
        Options,
        Timeout);

    private static readonly Regex Windows = new(@"(?<![a-z])win(dows)?(32|64)?(?![a-z])|msvc|mingw", Options, Timeout);
    private static readonly Regex X64 = new(@"(?<![a-z0-9])(x86[_-]?64|x64|amd64)(?![a-z0-9])|(?<![a-z])win64(?![a-z0-9])", Options, Timeout);
    private static readonly Regex Arm64 = new(@"(?:(?<![a-z0-9])|(?<=win|windows|setup|installer))(arm64|aarch64)(?![a-z0-9])", Options, Timeout);

    /// <summary>32-bit ARM, which runs on no PC. A bare "arm" only counts at the end of a name: arm-gcc.zip is a tool for it.</summary>
    private static readonly Regex Arm32 = new(@"(?<![a-z0-9])(armv[5-7][a-z]*|armhf|armel)(?![a-z0-9])|[-_. ]arm\.[a-z0-9]+$", Options, Timeout);

    /// <summary>"win32" next to an ARM word only means Windows (App-win32-arm64.zip, as Electron names it).</summary>
    private static readonly Regex X86 = new(
        @"(?<![a-z0-9])(x86|i[3-6]86|ia32|32-?bit)(?![a-z0-9])|(?<![a-z])(?<!(arm64|aarch64)[-_. ])win32(?![a-z0-9]|[-_. ](arm(64|v[5-7][a-z]*|hf|el)?|aarch64)(?![a-z0-9]))",
        Options,
        Timeout);

    private static readonly Regex WindowsFile = new(@"\.(zip|7z|exe|msi|msix|msixbundle|appx|appxbundle)$", Options, Timeout);

    /// <summary>
    /// The files in the order to offer them, best first. Equal files keep the release's order.
    /// <paramref name="os"/> is the PC's architecture (x64 or Arm64; anything else counts as x64).
    /// </summary>
    public static IReadOnlyList<ReleaseAsset> Order(IReadOnlyList<ReleaseAsset> assets, Architecture os)
    {
        ArgumentNullException.ThrowIfNull(assets);
        return [.. assets.Select((a, i) => (a, i, score: Score(a.Name, os))).OrderByDescending(x => x.score).ThenBy(x => x.i).Select(x => x.a)];
    }

    /// <summary>True when the file looks like a Windows download for this PC. <see cref="Suggested"/> also needs it to beat the others.</summary>
    public static bool IsLikelyMatch(string name, Architecture os) => Score(name, os) >= 1000 + (2 * 100);

    /// <summary>False for a file that can't run on this PC: made for another system, or for Arm64 on an x64 PC.</summary>
    public static bool RunsHere(string name, Architecture os) => Score(name, os) >= 1000 + 100;

    /// <summary>
    /// The one file to suggest, or null when none is a likely match or two or more share the best score.
    /// The names don't say which of those is wanted: they may be variants (screen shapes, languages), or an
    /// installer and a zip of the same build, where the choice is how to install it. The person picks.
    /// </summary>
    public static ReleaseAsset? Suggested(IReadOnlyList<ReleaseAsset> assets, Architecture os)
    {
        IReadOnlyList<ReleaseAsset> ordered = Order(assets, os);
        if (ordered.Count == 0 || !IsLikelyMatch(ordered[0].Name, os))
        {
            return null;
        }

        return ordered.Count == 1 || Score(ordered[0].Name, os) > Score(ordered[1].Name, os) ? ordered[0] : null;
    }

    /// <summary>
    /// Higher is better. Anything that isn't the program sits below every other file; then a matching
    /// architecture, then a Windows name, then a file type Windows runs or unpacks.
    /// </summary>
    internal static int Score(string name, Architecture os)
    {
        name ??= "";
        if (Is(NotTheProgram, name))
        {
            return 0;
        }

        return 1000 + (ArchFit(name, os) * 100) + (Is(Windows, name) ? 10 : 0) + (Is(WindowsFile, name) ? 1 : 0);
    }

    /// <summary>The name says the file is for ARM, and not for other PCs too (tool_x64_x86_arm64.exe).</summary>
    internal static bool IsArm(string name) => (Is(Arm64, name) || Is(Arm32, name)) && !Is(X64, name) && !Is(X86, name);

    /// <summary>The name says the file is for Windows.</summary>
    internal static bool IsWindows(string name) => Is(Windows, name);

    /// <summary>Debug symbols, sources, checksums and files for other systems: never the program for this PC.</summary>
    internal static bool IsExtra(string name) => Is(NotTheProgram, name);

    // 3 = this PC's architecture, 2 = none named, 1 = runs here (emulated or 32-bit), 0 = won't run here
    private static int ArchFit(string name, Architecture os)
    {
        bool x64 = Is(X64, name);
        bool arm64 = Is(Arm64, name);
        bool x86 = !x64 && Is(X86, name);
        if (!x64 && !arm64 && !x86 && Is(Arm32, name))
        {
            return 0;
        }

        if (os == Architecture.Arm64)
        {
            return arm64 ? 3 : (x64 || x86) ? 1 : 2;
        }

        return x64 ? 3 : arm64 ? 0 : x86 ? 1 : 2;
    }

    private static bool Is(Regex re, string name)
    {
        try
        {
            return re.IsMatch(name);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }
}
