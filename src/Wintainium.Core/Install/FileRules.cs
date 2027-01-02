using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.RegularExpressions;
using Wintainium.Core.Releases;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>
/// The "asset" rules saved for release files: making one for a file that was picked, and recognizing that
/// file when a later release writes its name differently than the rule allows (X-55).
/// </summary>
public static partial class FileRules
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>The parts of a rule that stand for a version number or build, longest first.</summary>
    private static readonly string[] Wildcards =
        [@"\d[\w.]*", "[0-9a-f-]+", "[\\w.+-]*", "[\\w.+-]+", "[\\w.-]+", "[\\d.]+", @"[\d.]*", @"\d+", @"\w+", ".+", ".*"];

    /// <summary>The file's name with its version number wildcarded (A-09).</summary>
    public static string Plain(string fileName, string tag)
    {
        string pattern = "^" + Regex.Escape(fileName) + "$";
        string ver = VersionCompare.TagNumber(tag);
        return ver.Length > 0 ? pattern.Replace(Regex.Escape(ver), ".+", StringComparison.Ordinal) : pattern;
    }

    /// <summary>
    /// The rule saved for a file picked from a release: <see cref="Plain"/>, with dates, build numbers and
    /// commit ids allowed to change too. When that also finds another file of the release (app-2.0.0.zip and
    /// app-2.0.0-arm64.zip), one that allows less in the version's place.
    /// </summary>
    public static string For(ReleaseAsset file, string tag, IReadOnlyList<ReleaseAsset> assets)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(assets);
        string plain = Plain(file.Name, tag);
        string wide = BuildNumber().Replace(plain, "[0-9a-f-]+");
        string[] tries = [wide, wide.Replace(".+", @"\d[\w.]*", StringComparison.Ordinal), wide.Replace(".+", @"[\d.]+", StringComparison.Ordinal), plain];
        return tries.FirstOrDefault(p => Matching(p, assets) is [ReleaseAsset one] && one == file) ?? plain;
    }

    /// <summary>The files that can be downloaded and that the rule finds; "" finds every one.</summary>
    public static IReadOnlyList<ReleaseAsset> Matching(string rule, IReadOnlyList<ReleaseAsset> assets)
    {
        ArgumentNullException.ThrowIfNull(rule);
        return [.. assets.Where(a => a.Url.Length > 0 && (rule.Length == 0 || AssetPicker.Matches(a.Name, rule)))];
    }

    /// <summary>
    /// The file name a rule was made for, with <paramref name="number"/> where the version goes. Null when the
    /// rule isn't the name of one file, such as one that only looks at the ending.
    /// </summary>
    public static string? NameOf(string rule, string number = "1")
    {
        ArgumentNullException.ThrowIfNull(rule);
        string r = rule.StartsWith("(?i)", StringComparison.Ordinal) ? rule[4..] : rule;
        if (r.Length < 3 || r[0] != '^' || r[^1] != '$' || r[^2] == '\\')
        {
            return null;
        }

        r = r[1..^1];
        var name = new StringBuilder();
        for (int i = 0; i < r.Length;)
        {
            if (Wildcards.FirstOrDefault(w => string.CompareOrdinal(r, i, w, 0, w.Length) == 0) is string wild)
            {
                name.Append(number);
                i += wild.Length;
            }
            else if (r[i] == '\\')
            {
                // Regex.Escape only puts a backslash before signs and spaces; \d, \w and the like mean something else
                if (i + 1 == r.Length || char.IsAsciiLetterOrDigit(r[i + 1]))
                {
                    return null;
                }

                name.Append(r[i + 1]);
                i += 2;
            }
            else if (@".[(|?*+{^$".Contains(r[i], StringComparison.Ordinal))
            {
                return null;
            }
            else
            {
                name.Append(r[i++]);
            }
        }

        return name.ToString();
    }

    /// <summary>True when two file names differ only in numbers and in the signs between their parts.</summary>
    public static bool SameApartFromNumbers(string a, string b) => Shape(a) == Shape(b);

    /// <summary>The name in small letters without its version, the kind of PC it is for, and the signs between parts.</summary>
    public static string PlainName(string fileName)
    {
        string bare = Version().Replace(Bare(fileName), " ");
        return string.Concat(Signs().Split(Spare().Replace(bare, " ")));
    }

    /// <summary>The name without its ending, with x64 and the like blanked out at the same length.</summary>
    private static string Bare(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        int dot = fileName.LastIndexOf('.');
        return Parts().Replace((dot > 0 ? fileName[..dot] : fileName).ToLowerInvariant(), m => m.Groups["keep"].Success ? new string(' ', m.Length) : m.Value);
    }

    /// <summary>
    /// The file's name one version further, such as rufus-4.17.exe for rufus-4.16.exe; null when it has no version in
    /// it. x64, win32 and the like aren't versions, and neither is a small number alone, as in tool2.exe.
    /// </summary>
    public static string? NextVersionName(string fileName)
    {
        // a place in the bare name is the same place in the name
        if (Version().Match(Bare(fileName)) is not { Success: true } version)
        {
            return null;
        }

        Group last = version.Groups["last"];
        string digits = last.Value;
        string next = (BigInteger.Parse(digits, CultureInfo.InvariantCulture) + 1).ToString(CultureInfo.InvariantCulture).PadLeft(digits.Length, '0');
        return fileName[..last.Index] + next + fileName[(last.Index + digits.Length)..];
    }

    /// <summary>
    /// The name without its version: numbers and commit ids become "#", signs between parts "-". Numbers that
    /// tell files of one release apart stay: x64, win32, 64-bit, arm64 and screen shapes such as 21x9.
    /// </summary>
    private static string Shape(string name)
    {
        string s = Parts().Replace(name.ToLowerInvariant(), m => m.Groups["keep"].Success ? "<" + m.Value.Replace("-", "", StringComparison.Ordinal).Replace("_", "", StringComparison.Ordinal) + ">" : "#");
        return Numbers().Replace(Signs().Replace(s, "-"), "#");
    }

    /// <summary>A date (2026-12-24), a commit id with a digit in it, or a number of four digits or more.</summary>
    [GeneratedRegex(@"\d{4}-\d{2}-\d{2}|(?<![0-9a-z])(?=[a-f]*\d)[0-9a-f]{7,40}(?![0-9a-z])|\d{4,}", Options)]
    private static partial Regex BuildNumber();

    [GeneratedRegex(@"(?<keep>(?<![a-z0-9])(?:x86[_-]?64|x86[_-]32|x86|x64|amd64|i[3-6]86|386|(?:32|64)-?bit|arm64|aarch64|armv\d\w*)(?![a-z0-9])|(?<=[a-uw-z])(?:32|64)(?!\.?\d)|(?<![a-z0-9])\d{2,}x\d+(?![a-z0-9]))|(?<![a-z0-9])g?(?=[a-f]*\d)[0-9a-f]{7,40}(?![a-z0-9])|(?<![a-z])v\d+|\d+", RegexOptions.CultureInvariant)]
    private static partial Regex Parts();

    /// <summary>A version number in a name: 4.16, v2, a date, 2301, or three digits that stand alone (not x264).</summary>
    [GeneratedRegex(@"(?:\d+[._])+(?<last>\d+)|\d{4}-\d{2}-(?<last>\d{2})|(?<![a-z])v(?:\d+[._])*(?<last>\d+)|(?<last>\d{4,}|(?<![a-z\d])\d{3})", RegexOptions.CultureInvariant)]
    private static partial Regex Version();

    /// <summary>Words that say nothing about which program it is.</summary>
    [GeneratedRegex(@"(?<![a-z])(?:windows|win|portable|standalone|(?:alpha|beta|rc|pre)[._-]?\d*)(?![a-z])", RegexOptions.CultureInvariant)]
    private static partial Regex Spare();

    [GeneratedRegex(@"[ ._+()\[\]-]+", RegexOptions.CultureInvariant)]
    private static partial Regex Signs();

    [GeneratedRegex(@"#(?:-?#)+", RegexOptions.CultureInvariant)]
    private static partial Regex Numbers();
}
