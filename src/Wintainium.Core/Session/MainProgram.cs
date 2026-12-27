using System.Text.RegularExpressions;

namespace Wintainium.Core.Session;

/// <summary>Which of several unpacked programs is the app itself.</summary>
public static partial class MainProgram
{
    /// <summary>
    /// The program named like the app, or the only one that isn't a helper such as an uninstaller, crash
    /// reporter or settings program. Null when that isn't clear, so the person is asked instead of guessed for.
    /// </summary>
    /// <param name="names">Names the app goes by, best first.</param>
    public static string? Guess(IReadOnlyList<string> programs, params string[] names)
    {
        ArgumentNullException.ThrowIfNull(programs);
        ArgumentNullException.ThrowIfNull(names);
        string[] plain = [.. names.Select(Plain).Where(n => n.Length > 0).Distinct()];
        foreach (string n in plain)
        {
            if (Only(programs.Where(p => Plain(Stem(p)) == n)) is string same)
            {
                return same;
            }
        }

        string[] apps = [.. programs.Where(p => !IsHelper(Stem(p)))];
        if (apps.Length == 1)
        {
            return apps[0];
        }

        foreach (string n in plain.Where(n => n.Length >= 3))
        {
            if (Only(apps.Where(p => Plain(Stem(p)).StartsWith(n, StringComparison.Ordinal))) is string starts)
            {
                return starts;
            }
        }

        return null;
    }

    /// <summary>The one program with one of these file names, or null.</summary>
    public static string? Named(IReadOnlyList<string> programs, IReadOnlyList<string> fileNames) =>
        Only((programs ?? []).Where(p => (fileNames ?? []).Contains(Path.GetFileName(p), StringComparer.OrdinalIgnoreCase)));

    private static string? Only(IEnumerable<string> found)
    {
        string[] first = [.. found.Take(2)];
        return first.Length == 1 ? first[0] : null;
    }

    private static string Stem(string path) => Path.GetFileNameWithoutExtension(path);

    internal static bool IsHelper(string stem) => Helper().IsMatch(stem);

    /// <summary>
    /// A name's letters and digits only, in lower case, so "Prism Launcher" and "prismlauncher" are the same.
    /// A + counts as "plus", because links can't have it: Notepad++ is notepad-plus-plus on GitHub.
    /// </summary>
    internal static string Plain(string name) =>
        new([.. (name ?? "").Replace("+", "plus", StringComparison.Ordinal).ToLowerInvariant().Where(char.IsLetterOrDigit)]);

    [GeneratedRegex(@"unins|setup|install|crash|report|updat|helper|redist|dxweb|config|settings", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Helper();
}
