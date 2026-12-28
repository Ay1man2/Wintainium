using System.Globalization;
using System.Text.RegularExpressions;

namespace Wintainium.Core.Status;

/// <summary>Comparing the installed program's version with a release tag.</summary>
public static partial class VersionCompare
{
    /// <summary>The release tag without its leading non-digits ("v2.9.181" -> "2.9.181").</summary>
    public static string TagNumber(string tag) => LeadingNonDigits().Replace(tag ?? "", "");

    /// <summary>
    /// The installed version the way the app's releases write it (X-46). Brave puts Chromium's version in front:
    /// its release 1.101.68 installs 159.1.101.68. Only for Brave, since other apps do start with a large number.
    /// </summary>
    public static string AsReleased(string installed, string repo) =>
        string.Equals(repo, "brave/brave-browser", StringComparison.OrdinalIgnoreCase) ? ChromiumFirst().Replace(installed ?? "", "") : installed ?? "";

    /// <summary>
    /// True when the installed version is that release (X-10). v0.3.0 used a substring test,
    /// where 12.1.0 "contained" 2.1. Now the release number must stand on its own in the installed
    /// version: "2.9.181", "2.9.181.0" and "2.9.181-qt" match 2.9.181; "12.1.0" and "1.2.1" don't
    /// match 2.1.
    /// </summary>
    public static bool IsSameRelease(string installed, string tagNumber)
    {
        installed = WithoutWindowsWord(installed);
        tagNumber = WithoutWindowsWord(tagNumber);
        if (string.IsNullOrEmpty(installed) || string.IsNullOrEmpty(tagNumber))
        {
            return false;
        }

        if (string.Equals(installed, tagNumber, StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var rx = new Regex(@"(?<![\d.])" + Regex.Escape(tagNumber) + @"(?:\.0+)*(?!\d|\.\d)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        return rx.IsMatch(installed);
    }

    /// <summary>
    /// True if the installed version is older than the release, false if not, null when the two
    /// can't be compared and the release date decides instead (Test-OlderVersion).
    /// Same numbering scheme (same major, and for x.y.z the same minor too): the numbers decide.
    /// Different scheme (X-09): v0.3.0 always fell back to the date, so 2.9.181 -> 3.0.0 could
    /// show "up to date". Now a real installed version (not a placeholder like 1.0.0.0) that is
    /// lower than the release counts as older, but only when the two clearly use the same kind of
    /// numbering: neither or both are date-style (a major of 1000 or more, like 2024.11.1), and the
    /// majors are at most <see cref="MaxMajorGap"/> apart. Anything else still falls back to the date,
    /// so an exe versioned 1.2.3 with releases tagged 2024.11.1 isn't shown as UPDATE forever.
    /// </summary>
    public static bool? IsOlder(string installed, string release)
    {
        string a = VersionPrefix().Match(WithoutWindowsWord(installed)).Value;
        string b = VersionPrefix().Match(WithoutWindowsWord(release)).Value;
        if (a.Length == 0 || b.Length == 0)
        {
            return null;
        }

        if (!Version.TryParse(a, out Version? va) || !Version.TryParse(b, out Version? vb))
        {
            return null;
        }

        Version pa = Pad(va);
        Version pb = Pad(vb);
        bool sameScheme = va.Major == vb.Major && !(va.Build >= 0 && vb.Build >= 0 && va.Minor != vb.Minor);
        if (sameScheme)
        {
            return pa < pb;
        }

        bool placeholder = va.Minor == 0 && Math.Max(va.Build, 0) == 0 && Math.Max(va.Revision, 0) == 0;
        bool similar = IsDateStyle(va) == IsDateStyle(vb) && Math.Abs(vb.Major - va.Major) <= MaxMajorGap;
        if (!placeholder && similar && pa < pb)
        {
            return true;
        }

        return null;
    }

    /// <summary>
    /// True when the program calls itself a test version (alpha, beta, preview, rc) that comes before this release
    /// of the same number: 1.0.0-rc.2 before 1.0.0-rc.3 and before 1.0.0 (X-48). Some programs keep such a name in
    /// the release after it, so this alone doesn't make an update: the dates have to agree.
    /// </summary>
    public static bool IsOlderTestVersion(string installed, string release)
    {
        Match a = TestVersion().Match(installed ?? "");
        Match b = TestVersion().Match(release ?? "");
        if (!a.Groups["word"].Success || !b.Success || TrailingZeros().Replace(a.Groups["n"].Value, "") != TrailingZeros().Replace(b.Groups["n"].Value, ""))
        {
            return false;
        }

        if (!b.Groups["word"].Success)
        {
            return true;
        }

        string wordA = a.Groups["word"].Value;
        string wordB = b.Groups["word"].Value;
        if (string.Equals(wordA, wordB, StringComparison.OrdinalIgnoreCase))
        {
            // "beta" next to "beta.4" doesn't say which beta it is
            return int.TryParse(a.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int x)
                && int.TryParse(b.Groups["count"].Value, NumberStyles.None, CultureInfo.InvariantCulture, out int y) && x < y;
        }

        int rankA = Array.FindIndex(TestWords, w => string.Equals(w, wordA, StringComparison.OrdinalIgnoreCase));
        int rankB = Array.FindIndex(TestWords, w => string.Equals(w, wordB, StringComparison.OrdinalIgnoreCase));
        return rankA >= 0 && rankA < rankB;
    }

    /// <summary>True for a release that is a test version itself, such as 1.0.0-rc.3.</summary>
    public static bool IsTestVersion(string release) => TestVersion().Match(release ?? "").Groups["word"].Success;

    /// <summary>In the order they come out; where "preview" belongs differs between projects.</summary>
    private static readonly string[] TestWords = ["alpha", "beta", "rc"];

    /// <summary>The comparison v0.3.0 made, kept so tests can show exactly where v0.4.0 differs.</summary>
    internal static bool? IsOlderV030(string installed, string release)
    {
        string a = VersionPrefix().Match(installed ?? "").Value;
        string b = VersionPrefix().Match(release ?? "").Value;
        if (a.Length == 0 || b.Length == 0 || !Version.TryParse(a, out Version? va) || !Version.TryParse(b, out Version? vb))
        {
            return null;
        }

        if (va.Major != vb.Major || (va.Build >= 0 && vb.Build >= 0 && va.Minor != vb.Minor))
        {
            return null;
        }

        return Pad(va) < Pad(vb);
    }

    /// <summary>Largest major-version step still treated as the same numbering scheme.</summary>
    public const int MaxMajorGap = 3;

    /// <summary>
    /// Git for Windows numbers its own builds after a word: 2.56.1.windows.2. Its files call that one 2.56.1.2,
    /// and 2.56.1.windows.1 is plain 2.56.1 (X-39).
    /// </summary>
    internal static string WithoutWindowsWord(string? version) =>
        WindowsWord().Replace(version ?? "", m => m.Groups[2].Value == "1" ? m.Groups[1].Value : $"{m.Groups[1].Value}.{m.Groups[2].Value}");

    private static bool IsDateStyle(Version v) => v.Major >= 1000;

    private static Version Pad(Version v) => new(v.Major, v.Minor, Math.Max(v.Build, 0), Math.Max(v.Revision, 0));

    [GeneratedRegex(@"^\d+(\.\d+){1,3}")]
    private static partial Regex VersionPrefix();

    /// <summary>1.0.0-rc.2, or 1.0.0 with nothing after it; a build number or commit after "+" doesn't count.</summary>
    [GeneratedRegex(@"^v?(?<n>\d+(?:\.\d+)+)(?:[-._ ]?(?<word>alpha|beta|preview|pre|rc)[-._ ]?(?<count>\d+)?(?![a-z\d])|(?=\+|$))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex TestVersion();

    [GeneratedRegex(@"(?:\.0+)+$")]
    private static partial Regex TrailingZeros();

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)\.windows\.(\d+)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex WindowsWord();

    [GeneratedRegex(@"^\d{2,}\.(?=\d+\.\d+\.\d+$)")]
    private static partial Regex ChromiumFirst();

    [GeneratedRegex(@"^[^\d]*")]
    private static partial Regex LeadingNonDigits();
}
