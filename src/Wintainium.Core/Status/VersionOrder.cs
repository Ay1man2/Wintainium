using System.Text.RegularExpressions;

namespace Wintainium.Core.Status;

/// <summary>The order of two version numbers as the list shows them (X-42). For sorting only, never for statuses.</summary>
public static partial class VersionOrder
{
    /// <summary>Below zero when <paramref name="a"/> is the older one. 2.6 and 2.6.0 are the same.</summary>
    public static int Compare(string a, string b)
    {
        Match x = Parts().Match(a ?? "");
        Match y = Parts().Match(b ?? "");
        string[] m = x.Groups["n"].Value.Split('.');
        string[] n = y.Groups["n"].Value.Split('.');
        for (int i = 0; i < Math.Max(m.Length, n.Length); i++)
        {
            int c = CompareNumbers(i < m.Length ? m[i] : "", i < n.Length ? n[i] : "");
            if (c != 0)
            {
                return c;
            }
        }

        string restA = x.Groups["rest"].Value;
        string restB = y.Groups["rest"].Value;
        int rank = Rank(restA).CompareTo(Rank(restB));
        return rank != 0 ? rank : CompareRest(restA, restB);
    }

    /// <summary>3.0-rc1, then 3.0, then 3.0a and 3.0-2.</summary>
    private static int Rank(string rest) => rest.Length == 0 ? 1 : PreRelease().IsMatch(rest) ? 0 : 2;

    /// <summary>Text, with the numbers in it by value: beta.2 before beta.10.</summary>
    private static int CompareRest(string a, string b)
    {
        MatchCollection x = Pieces().Matches(a);
        MatchCollection y = Pieces().Matches(b);
        for (int i = 0; i < Math.Min(x.Count, y.Count); i++)
        {
            string p = x[i].Value;
            string q = y[i].Value;
            int c = char.IsAsciiDigit(p[0]) && char.IsAsciiDigit(q[0]) ? CompareNumbers(p, q) : string.Compare(p, q, StringComparison.OrdinalIgnoreCase);
            if (c != 0)
            {
                return c;
            }
        }

        return x.Count.CompareTo(y.Count);
    }

    /// <summary>Whole numbers of any length; a missing one is 0.</summary>
    private static int CompareNumbers(string a, string b)
    {
        a = a.TrimStart('0');
        b = b.TrimStart('0');
        return a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
    }

    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    [GeneratedRegex(@"^v?\.?(?<n>\d+(?:\.\d+)*)(?<rest>.*?)(?: \(cached\))?$", Options)]
    private static partial Regex Parts();

    [GeneratedRegex(@"^[-._ ]?(?:alpha|beta|pre|rc|dev|nightly|canary|snapshot|unstable|testing|experimental|insider|milestone|[abm]\d)", Options)]
    private static partial Regex PreRelease();

    [GeneratedRegex(@"\d+|\D+", Options)]
    private static partial Regex Pieces();
}
