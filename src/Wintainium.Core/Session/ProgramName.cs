using System.Text.RegularExpressions;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>
/// The name a program gives itself ("Rufus"), for a new entry that would else be named after its link
/// ("rufus") (X-61). Programs often carry an engine's or a template's name, so a name only counts when
/// it fits the link or the program's own file name.
/// </summary>
public static partial class ProgramName
{
    /// <summary>Longer ones are sentences, not names.</summary>
    private const int MaxLength = 40;

    /// <summary>A downloaded program can hold any text, so a longer one isn't even cleaned up.</summary>
    private const int MaxRawLength = 200;

    /// <summary>What engines, runtimes and templates leave behind, as <see cref="MainProgram.Plain"/> writes it.</summary>
    private static readonly HashSet<string> NotNames =
    [
        "app", "application", "program", "game", "launcher", "main", "client", "gui", "product", "productname", "myapp", "myproduct",
        "electron", "nwjs", "nw", "tauriapp", "unity", "unityplayer", "godot", "godotengine", "unrealengine", "ue4game", "ue5game", "bootstrappackagedgame",
        "python", "pythonw", "java", "javaw", "openjdk", "openjdkplatform", "autohotkey", "autoit", "autoitv3script", "qt", "qt5", "qt6", "dotnet",
        "consoleapp", "windowsformsapp", "wpfapp", "microsoftwindowsoperatingsystem",
    ];

    /// <summary>The name to use, or "" when the program has none that fits.</summary>
    /// <param name="exe">The program's path.</param>
    /// <param name="info">What was read from it.</param>
    /// <param name="linkName">The project's name in its link.</param>
    public static string From(string exe, ExeInfo info, string linkName)
    {
        ArgumentNullException.ThrowIfNull(info);
        string stem = FileVersion().Replace(Path.GetFileNameWithoutExtension(exe ?? ""), "");
        return new[] { info.ProductName, info.Description }.Select(Clean).FirstOrDefault(n => Fits(n, linkName ?? "", stem)) ?? "";
    }

    /// <summary>Without trademark signs, line ends, and a version or "(64-bit)" at the end.</summary>
    private static string Clean(string? name)
    {
        if (name is null || name.Length > MaxRawLength)
        {
            return "";
        }

        string s = new([.. name.Where(c => c is not ('®' or '™' or '©')).Select(c => char.IsControl(c) ? ' ' : c)]);
        return Ending().Replace(Spaces().Replace(s, " ").Trim(), "").Trim();
    }

    private static bool Fits(string name, string linkName, string stem)
    {
        string plain = MainProgram.Plain(name);
        string link = MainProgram.Plain(linkName);
        if (plain.Length < 2 || name.Length > MaxLength)
        {
            return false;
        }

        // the same letters: take it, unless it only loses the link's capitals
        if (plain == link)
        {
            return name.Any(char.IsUpper) || !linkName.Any(char.IsUpper);
        }

        // Some.App.Wpf and some_app are names for programmers; a helper's name isn't the app's
        if (NotNames.Contains(plain.TrimEnd("0123456789".ToCharArray())) || NotNames.Contains(plain) || CodeName().IsMatch(name) || MainProgram.IsHelper(name))
        {
            return false;
        }

        return plain == MainProgram.Plain(stem)
            || (Math.Min(plain.Length, link.Length) >= 3
                && (Starts(name, link) || Starts(linkName, plain) || LastWord(name) == link));
    }

    /// <summary>The text's first words are exactly this name: "stremio-shell-ng" starts with "stremio", "packages" doesn't with "pack".</summary>
    private static bool Starts(string text, string plain)
    {
        string soFar = "";
        foreach (string word in Words(text))
        {
            soFar += word;
            if (soFar == plain)
            {
                return true;
            }
        }

        return false;
    }

    private static string LastWord(string name) => Words(name).LastOrDefault() ?? "";

    /// <summary>The words of a name; a new word also starts at a capital after a small letter.</summary>
    private static IEnumerable<string> Words(string text) =>
        WordBreak().Split(text).Select(MainProgram.Plain).Where(w => w.Length > 0);

    [GeneratedRegex(@"[\s_.-]+|(?<=\p{Ll})(?=\p{Lu})", RegexOptions.CultureInvariant)]
    private static partial Regex WordBreak();

    [GeneratedRegex(@"[\p{L}\d][._][\p{L}\d]", RegexOptions.CultureInvariant)]
    private static partial Regex CodeName();

    [GeneratedRegex(@"\s+", RegexOptions.CultureInvariant)]
    private static partial Regex Spaces();

    /// <summary>The version is atomic: trying it in every way takes forever on "-1.1-1.1-1.1...".</summary>
    [GeneratedRegex(@"((?>[\s,-]+(v(ersion)?\s?)?\d+(\.\d+)+\S*)|\s*\(?\b(x64|x86|x86[_-]64|arm64|(32|64)[ -]?bit)\b\)?)+$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Ending();

    /// <summary>The version in a file name, and what follows it: rufus-4.15p.</summary>
    [GeneratedRegex(@"[\s_.-]+v?\d+(\.\d+)+.*$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex FileVersion();
}
