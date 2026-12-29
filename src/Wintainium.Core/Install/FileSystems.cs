using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Install;

/// <summary>Tells files that are clearly for another system than this PC (X-57). A name that doesn't say is never one.</summary>
public static partial class FileSystems
{
    private const RegexOptions Options = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;

    /// <summary>
    /// True for a file made for Mac, Linux or a phone, or for ARM on another PC.
    /// <paramref name="meant"/> is text whose words don't count, such as the app's own name: "Mac" in Mac Mouse Fix.
    /// </summary>
    public static bool IsForAnother(string name, Architecture os, string meant = "")
    {
        ArgumentNullException.ThrowIfNull(name);
        ArgumentNullException.ThrowIfNull(meant);
        string rest = Without(SystemWord(), name, meant);
        if (AssetRanking.IsArm(rest) && os != Architecture.Arm64)
        {
            return true;
        }

        return !AssetRanking.IsWindows(rest) && !WindowsProgram().IsMatch(rest) && (SystemWord().IsMatch(rest) || SystemFile().IsMatch(rest));
    }

    /// <summary>
    /// The files without those for another system. A mod or data pack keeps all, as it doesn't run by itself,
    /// and so does a rule that asks for such a file itself.
    /// </summary>
    public static IReadOnlyList<ReleaseAsset> ForThisPc(AppEntry app, IReadOnlyList<ReleaseAsset> assets, Architecture os)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assets);
        string rule = app.Asset.Replace("\\", "", StringComparison.Ordinal).TrimEnd('$');
        return app.HasInstalledTag || (rule.Length > 0 && IsForAnother(rule, os, OwnName(app))) ? assets : [.. assets.Where(a => !IsForAnother(a.Name, os, OwnName(app)))];
    }

    /// <summary>
    /// True when a release has programs for other systems and nothing this PC could use. Never for a release
    /// without files, or with one whose name doesn't say what it is for: its download may be elsewhere.
    /// </summary>
    public static bool NothingForThisPc(AppEntry app, IReadOnlyList<ReleaseAsset> assets, Architecture os)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assets);
        if (app.DownloadUrl.Length > 0)
        {
            return false;
        }

        IReadOnlyList<ReleaseAsset> left = ForThisPc(app, assets, os);
        return left.Count < assets.Count && left.All(a => IsNoProgram(app, a.Name));
    }

    /// <summary>
    /// True for sources, debug symbols, checksums and the like. Words from the app's own name or its rule don't count,
    /// and a mod's files never are.
    /// </summary>
    public static bool IsSpare(AppEntry app, string name)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(name);
        string meant = OwnName(app) + " " + app.Asset.Replace("\\", "", StringComparison.Ordinal);
        return !app.HasInstalledTag
            && ((AssetRanking.IsExtra(name) && !Usable().IsMatch(name)) || SpareName().IsMatch(Without(SpareWord(), name, meant)));
    }

    /// <summary>As <see cref="IsSpare"/>, but a debug build of a program (.exe, .msi) can still be used.</summary>
    internal static bool IsNoProgram(AppEntry app, string name) => IsSpare(app, name) && !WindowsProgram().IsMatch(name);

    private static string Without(Regex words, string name, string meant) => words.Matches(meant).Select(m => m.Value)
        .Distinct(StringComparer.OrdinalIgnoreCase)
        .Aggregate(name, (rest, word) => rest.Replace(word, "app", StringComparison.OrdinalIgnoreCase));

    private static string OwnName(AppEntry app) => app.Name + " " + app.Repo;

    [GeneratedRegex(@"(?<![a-z0-9])(linux|ubuntu|debian|fedora|freebsd|macosx?|osx|mac|darwin|apple|android|ios)\d*(?![a-z0-9])", Options)]
    private static partial Regex SystemWord();

    [GeneratedRegex(@"\.(appimage|dmg|pkg|deb|rpm|apk|aab|ipa|flatpak|flatpakref|snap)$", Options)]
    private static partial Regex SystemFile();

    [GeneratedRegex(@"(?<![a-z0-9])(pdbs?|dbg|debug|debuginfo|symbols?|src|sources?|sourcecode)(?![a-z0-9])", Options)]
    private static partial Regex SpareWord();

    /// <summary>Such a word at the end, at most with a version or an architecture after it. "Open Source" is part of a name.</summary>
    [GeneratedRegex(@"(?<![a-z0-9])(?<!open[-_. ])(pdbs?|dbg|debug|debuginfo|symbols?|src|sources?|source[-_. ]?code)([-_. ]+(v?\d[a-z0-9]*|x64|x86|amd64|arm64|win(dows)?\d*))*\.[a-z0-9]+$", Options)]
    private static partial Regex SpareName();

    /// <summary>A file Windows runs or unpacks.</summary>
    [GeneratedRegex(@"\.(zip|7z|exe|msi|msix|msixbundle|appx|appxbundle)$", Options)]
    internal static partial Regex Usable();

    [GeneratedRegex(@"\.(exe|msi|msix|msixbundle|appx|appxbundle)$", Options)]
    private static partial Regex WindowsProgram();
}
