using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Install;

/// <summary>How the files for an update were found.</summary>
public enum FoundBy
{
    /// <summary>By the entry's rule, or there is no rule.</summary>
    Rule,

    /// <summary>The rule finds nothing, but one file has the same name apart from numbers and signs.</summary>
    SameName,

    /// <summary>The rule finds nothing and no name fits: these could be it, and only the person knows.</summary>
    Guess,
}

/// <summary>The files of a release an app could be updated with (X-55, X-57): the same answer for an update, VirusTotal and Edit.</summary>
/// <param name="Files">Best one for this PC first with <see cref="FoundBy.Guess"/>, else in the release's order. Empty when there is none.</param>
/// <param name="Suggested">The one to start with when the person is asked, or null.</param>
public sealed partial record FileMatch(FoundBy By, IReadOnlyList<ReleaseAsset> Files, ReleaseAsset? Suggested)
{
    public static FileMatch Find(AppEntry app, IReadOnlyList<ReleaseAsset> assets, Architecture os)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(assets);
        string rule = app.Asset;
        IReadOnlyList<ReleaseAsset> found = FileRules.Matching(rule, assets);
        if (rule.Length == 0)
        {
            found = WithoutProofs(found);
            // the person can still pick any file, unless there is nothing at all for this PC
            return FileSystems.NothingForThisPc(app, found, os) ? new(FoundBy.Rule, [], null) : new(FoundBy.Rule, found, Likely(app, found, os));
        }

        int matching = found.Count;
        found = FileSystems.ForThisPc(app, found, os);

        // sources or symbols that are only alone because the other files were left out aren't what the rule meant
        bool onlySpare = found.Count < matching && found.All(a => FileSystems.IsSpare(app, a.Name));
        if (found.Count > 0 && !onlySpare)
        {
            return new(FoundBy.Rule, found, Likely(app, found, os));
        }

        IReadOnlyList<ReleaseAsset> usable = [.. FileSystems.ForThisPc(app, FileRules.Matching("", assets), os)
            .Where(a => FileSystems.Usable().IsMatch(a.Name) && !FileSystems.IsNoProgram(app, a.Name))];
        string? was = FileRules.NameOf(rule);
        if (was is not null && usable.Where(a => FileRules.SameApartFromNumbers(a.Name, was)).ToArray() is [ReleaseAsset one])
        {
            return new(FoundBy.SameName, [one], one);
        }

        if (usable.Any(a => !AssetRanking.IsExtra(a.Name)))
        {
            usable = [.. usable.Where(a => !AssetRanking.IsExtra(a.Name))];
        }

        // an archive stays an archive and a program a program: they are installed in different ways
        string type = was ?? rule.TrimEnd('$');
        ReleaseAsset[] alike = [.. usable.Where(a => Archive().IsMatch(a.Name) == Archive().IsMatch(type))];
        IReadOnlyList<ReleaseAsset> ordered = [.. AssetRanking.Order(alike, os), .. AssetRanking.Order([.. usable.Except(alike)], os)];
        return new(FoundBy.Guess, ordered, AssetRanking.Suggested(alike, os));
    }

    /// <summary>
    /// The file to start with (X-65): the one called like the app's own program apart from the version, so
    /// rufus-4.15.exe gets rufus-4.16.exe and not rufus-4.16p.exe; else the best one for this PC.
    /// </summary>
    private static ReleaseAsset? Likely(AppEntry app, IReadOnlyList<ReleaseAsset> found, Architecture os)
    {
        string program = app.Exe[(app.Exe.LastIndexOfAny(['\\', '/']) + 1)..];
        bool takesExe = app.Update[0].ToLowerInvariant() is ExeInstaller.Method or "download"; // the others unpack or run a file
        return takesExe && program.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
            && found.Where(a => AssetRanking.RunsHere(a.Name, os) && FileRules.SameApartFromNumbers(a.Name, program)).ToArray() is [ReleaseAsset same]
            ? same : AssetRanking.Suggested(found, os);
    }

    /// <summary>Without signature and checksum files, which are never an app, unless there is nothing else.</summary>
    private static IReadOnlyList<ReleaseAsset> WithoutProofs(IReadOnlyList<ReleaseAsset> files)
    {
        ReleaseAsset[] rest = [.. files.Where(a => !Proof().IsMatch(a.Name))];
        return rest.Length > 0 ? rest : files;
    }

    [GeneratedRegex(@"\.(sig|asc|minisig|sha\d*|sha\d*sums?|md5)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Proof();

    [GeneratedRegex(@"\.(zip|7z)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Archive();
}
