using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.Text.RegularExpressions;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Status;

/// <summary>One cell of the Installed or Latest column.</summary>
/// <param name="Text">What the cell shows.</param>
/// <param name="Dim">The text isn't a version number, so it is shown dimmed.</param>
/// <param name="Tip">Tooltip: the full original text.</param>
[SuppressMessage("Design", "CA1036", Justification = "Only the list compares cells, to sort them.")]
public sealed record VersionCell(string Text, bool Dim, string Tip) : IComparable<VersionCell>, IComparable
{
    public static VersionCell Empty { get; } = new("", false, "");

    /// <summary>
    /// Sorting keeps the kinds apart: version numbers first, then build dates and names, then empty cells (X-42).
    /// </summary>
    public int Kind => Text.Length == 0 ? 2 : Dim ? 1 : 0;

    /// <summary>By kind, then version numbers by number (2.6.3 before 2.18.9) and the rest as text, which sorts dates.</summary>
    public int CompareTo(VersionCell? other)
    {
        if (other is null)
        {
            return 1;
        }

        int c = Kind.CompareTo(other.Kind);
        return c != 0 ? c
            : Kind == 0 ? VersionOrder.Compare(Text, other.Text)
            : string.Compare(Text, other.Text, StringComparison.OrdinalIgnoreCase);
    }

    int IComparable.CompareTo(object? obj) => CompareTo(obj as VersionCell);
}

/// <summary>
/// The Installed and Latest columns in one format (X-41): "1.2.3" when there is a version number, else a
/// dimmed "Build 2026-12-26". For display only: statuses, updates and the log keep using the original text.
/// </summary>
public static partial class VersionText
{
    /// <summary>Ends the Latest text when it comes from an earlier check.</summary>
    public const string CachedMark = " (cached)";

    /// <summary>What is known about the installed side.</summary>
    /// <param name="Version">Version of the program, or "".</param>
    /// <param name="Tag">Release recorded as installed, for apps without a version; or "".</param>
    /// <param name="Written">Local date of the program file.</param>
    public sealed record InstalledSide(string Version, string Tag, DateTime? Written);

    /// <summary>What is known about the latest release.</summary>
    /// <param name="Date">Local release date.</param>
    public sealed record LatestSide(string Tag, DateTime? Date, bool Cached);

    /// <summary>Both cells of a row. <paramref name="latest"/> is null when no release is known.</summary>
    public static (VersionCell Installed, VersionCell Latest) Cells(InstalledSide installed, LatestSide? latest, string status)
    {
        ArgumentNullException.ThrowIfNull(installed);
        bool byTag = installed.Version.Length == 0 && installed.Tag.Length > 0;
        string name = byTag ? installed.Tag : installed.Version;
        Label have = Read(name, byTag ? null : installed.Written);
        Label? newest = latest is null ? null : Read(latest.Tag, latest.Date);

        if (newest is Label n)
        {
            if (status == Statuses.UpToDate && IsSame(have, n, byTag && string.Equals(name, latest!.Tag, StringComparison.OrdinalIgnoreCase)))
            {
                have = have with { Text = n.Text, Dim = n.Dim };
            }
            else if (status is Statuses.Update or Statuses.Skipped or Statuses.NoWindowsFile && have.Text == n.Text)
            {
                // the difference is in the part that was left out
                bool enough = have.Full != n.Full || name.Length == 0;
                have = have with { Text = enough ? have.Full : name };
                newest = n with { Text = enough ? n.Full : latest!.Tag };
            }
        }

        string tip = name.Length == 0
            ? installed.Written is DateTime w ? $"No version number inside. The program file is from {Day(w)}." : ""
            : byTag ? $"Installed release: {name}"
            : have.Dim && installed.Written is DateTime f ? $"The program calls its version \"{name}\". The program file is from {Day(f)}."
            : $"Installed version: {name}";
        return (
            have.Text.Length == 0 ? VersionCell.Empty : new VersionCell(have.Text, have.Dim, tip),
            newest is not Label l ? VersionCell.Empty : new VersionCell(
                l.Text + (latest!.Cached ? CachedMark : ""),
                l.Dim,
                $"Release name: {latest.Tag}" + (latest.Cached ? "\nFrom an earlier check; the last one failed." : "")));
    }

    /// <summary>Full: the text with nothing left out. Date: only for builds.</summary>
    private readonly record struct Label(string Text, bool Dim, string Full, DateTime? Date);

    /// <summary>An up-to-date app reads the same in both columns when only the way of writing differs.</summary>
    private static bool IsSame(Label have, Label latest, bool sameTag)
    {
        if (have.Dim != latest.Dim)
        {
            return false;
        }

        if (!have.Dim)
        {
            // 2.6.0 and 2.6
            return TrailingZeros().Replace(have.Text, "") == TrailingZeros().Replace(latest.Text, "");
        }

        // a commit or a date names one build; a name like "nightly" is used again for the next one
        // a program file a little older than its release (grace period) is that release
        return sameTag ? latest.Full.Any(char.IsAsciiDigit) : have.Date < latest.Date;
    }

    private static Label Read(string name, DateTime? date)
    {
        string text = CommaVersion().IsMatch(name.Trim()) ? name.Trim().Replace(" ", "", StringComparison.Ordinal).Replace(',', '.') : name.Trim();
        text = VersionCompare.WithoutWindowsWord(LeadingV().Replace(text, ""));
        DateTime? named = DateIn(text);
        if (named is null && !OnlyZeros().IsMatch(text))
        {
            Match m = Number(text);
            if (m.Success)
            {
                string number = m.Groups["n"].Value;
                string rest = text[(m.Groups["n"].Index + number.Length)..];
                // "1.21-0.5.3" (a mod for version 1.21): which of the two is the version isn't known, so both stay
                string shown = Number(rest).Success ? number + BuildInfo().Replace(rest, "") : PaddingZero().Replace(number, "$1") + KeptSuffix().Match(rest).Value;
                return new Label(shown, false, number + rest, null);
            }

            m = Single().Match(text);
            string whole = m.Groups["n"].Value + m.Groups["s"].Value;
            if (m.Success && !Commit().IsMatch(text) && !Commit().IsMatch(whole))
            {
                return new Label(whole, false, whole, null);
            }
        }

        DateTime? day = named ?? date?.Date;
        string label = day is DateTime d ? "Build " + Day(d) : name;
        return new Label(label, true, name.Length > 0 ? name : label, day);
    }

    /// <summary>The date in a name such as "nightly-2026-12-26" or "20261226-9f27f98"; none when it also has a version number.</summary>
    private static DateTime? DateIn(string text)
    {
        Match m = Number(text).Success ? Match.Empty : NamedDate().Match(text);
        return m.Success && DateTime.TryParseExact(m.Groups["y"].Value + m.Groups["m"].Value + m.Groups["d"].Value, "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime d) ? d : null;
    }

    /// <summary>The first number with dots; one glued to a name ("MyApp1.2.3") only when there is no other.</summary>
    private static Match Number(string text) => Dotted().Match(text) is { Success: true } m ? m : GluedDotted().Match(text);

    private static string Day(DateTime d) => d.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^\d+(\s*,\s*\d+)+$", Options)]
    private static partial Regex CommaVersion();

    [GeneratedRegex(@"^v\.?(?=\d)", Options)]
    private static partial Regex LeadingV();

    [GeneratedRegex(@"^0+(\.0+)*$", Options)]
    private static partial Regex OnlyZeros();

    /// <summary>A number with dots that stands on its own, or after a word like "v" or "release".</summary>
    [GeneratedRegex(@"(?<![a-z\d.])(?:version|ver|release|rel|build|[vrnb])?\.?(?<n>\d+(?:\.\d+)+)", Options)]
    private static partial Regex Dotted();

    [GeneratedRegex(@"(?<=[a-z])(?<n>\d+(?:\.\d+)+)", Options)]
    private static partial Regex GluedDotted();

    /// <summary>The name is one number: "2612", "2506a", "r1234", "build-1234", "3-rc1", or "app-v5".</summary>
    [GeneratedRegex(@"^(?:(?:version|ver|release|rel|build|[vrnb])[-_. ]?|.*[-_ ]v)?(?<n>\d+)(?<s>" + Suffix + @")?(?:[-_. ](?:windows|win|x64|x86|amd64|arm64|portable)\d*)*$", Options)]
    private static partial Regex Single();

    /// <summary>Looks like a commit code: hex, with a letter in it.</summary>
    [GeneratedRegex(@"^(?=\d*[a-f])[\da-f]{7,40}$", Options)]
    private static partial Regex Commit();

    private const string Suffix = @"(?:[a-z](?![a-z\d])|[-._ ]?(?:alpha|beta|pre-?release|preview|pre|rc|dev|nightly|canary|snapshot|unstable|testing|experimental|insiders?|milestone|hotfix|patch|[abmpr](?=\d))(?:[-. ]?\d+)*(?![a-z\d])|-\d{1,5}(?![a-z\d]|-\d))";

    /// <summary>What stays after the number: "-rc1", "-beta.2", "a", "-3". Commits, platforms and the like go.</summary>
    [GeneratedRegex("^" + Suffix, Options)]
    private static partial Regex KeptSuffix();

    /// <summary>"+eaff2d3" at the end.</summary>
    [GeneratedRegex(@"\+.*$", Options)]
    private static partial Regex BuildInfo();

    [GeneratedRegex(@"^(\d+\.\d+\.\d+)\.0+$", Options)]
    private static partial Regex PaddingZero();

    [GeneratedRegex(@"(\.0+)+$", Options)]
    private static partial Regex TrailingZeros();

    [GeneratedRegex(@"(?<![a-z\d])(?<y>20\d\d)(?<s>[-_]?)(?<m>\d\d)\k<s>(?<d>\d\d)(?![a-z\d])", Options)]
    private static partial Regex NamedDate();
}
