using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;

namespace Wintainium.Core.Install;

/// <summary>
/// How an app that was only downloaded until now is updated, as long as the person didn't pick that (X-63, X-72). Its .exe
/// is replaced only when the release's file clearly is the app itself: a setup in the place of an installed program
/// would break it.
/// </summary>
internal static class InPlace
{
    public const string Installer = "installer";

    /// <summary>
    /// The ways to update for a row. When nobody chose yet, "installer" takes the place of "download" for a file that is
    /// called a setup, and "replace" for one that is clearly the app's new .exe. "download" that is left asks at the
    /// update. <paramref name="windows"/> is only read when everything else fits.
    /// </summary>
    public static IReadOnlyList<string> Methods(AppEntry app, IReadOnlyList<ReleaseAsset> assets, Func<IReadOnlyList<InstalledProgram>> windows) =>
        !CanSettle(app) || Newest(app, assets) is not ReleaseAsset file ? app.Update
            : SetupFiles.ByName(file.Name) == true ? Instead(app.Update, Installer)
            : Fits(app.ExpandedExe, file.Name) && !IsInstalled(app.ExpandedExe, windows()) ? Instead(app.Update, ExeInstaller.Method)
            : app.Update;

    /// <summary>True when an update may still find out how the app is updated: it is an .exe with release files, and nobody chose.</summary>
    public static bool CanSettle(AppEntry app) =>
        IsUnasked(app) && !app.IsSelf && !app.HasInstalledTag && EntryEdits.HasDownloads(app) && IsExe(app.ExpandedExe);

    /// <summary>An entry on "download" that nobody picked since "replace" exists: added before, or by Scan.</summary>
    public static bool IsUnasked(AppEntry app) => app.RenameFile is null && app.Update is [string first, ..] && IsDownload(first);

    public static bool IsDownload(string method) => method.Equals("download", StringComparison.OrdinalIgnoreCase);

    /// <summary>The same ways with another one first instead of "download".</summary>
    public static IReadOnlyList<string> Instead(IReadOnlyList<string> methods, string first) =>
        [first, .. methods.Skip(1).Where(m => !m.Equals(first, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The release's file that is clearly the next version of the app's program, or null.</summary>
    public static ReleaseAsset? NewFile(AppEntry app, IReadOnlyList<ReleaseAsset> assets) =>
        Newest(app, assets) is ReleaseAsset file && Fits(app.ExpandedExe, file.Name) ? file : null;

    private static ReleaseAsset? Newest(AppEntry app, IReadOnlyList<ReleaseAsset> assets)
    {
        FileMatch match = FileMatch.Find(app, assets, RuntimeInformation.OSArchitecture);
        return match.Files.Count == 1 ? match.Files[0] : match.Suggested;
    }

    /// <summary>True when a file is called like the program, apart from the version and the kind of PC it is for.</summary>
    public static bool Fits(string exe, string file)
    {
        string program = exe[(exe.LastIndexOfAny(['\\', '/']) + 1)..];
        return IsExe(program) && IsProgram(file) && FileRules.PlainName(program) is { Length: > 0 } name && name == FileRules.PlainName(file);
    }

    /// <summary>True for an .exe that isn't called a setup.</summary>
    public static bool IsProgram(string file) => IsExe(file) && SetupFiles.ByName(file) != true;

    /// <summary>True when a setup put the program there, as far as Windows tells, or it is in Program Files.</summary>
    public static bool IsInstalled(string exe, IReadOnlyList<InstalledProgram> windows)
    {
        if (!Path.IsPathFullyQualified(exe))
        {
            return false;
        }

        string[] programFiles = [Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86)];
        IReadOnlyList<string> broad = EntryEdits.BroadFolders();
        bool Holds(string folder) =>
            Path.IsPathFullyQualified(folder) && !EntryEdits.SamePath(folder, Path.GetPathRoot(folder) ?? "")
            && !broad.Any(b => EntryEdits.SamePath(b, folder)) && EntryEdits.IsInside(exe, folder);
        return programFiles.Any(f => f.Length > 0 && EntryEdits.IsInside(exe, f))
            || windows.Where(p => p.IsApp).Any(p =>
            {
                string program = InstalledFinder.ProgramIn(p.Program);
                return EntryEdits.SamePath(program, exe) || Holds(Path.GetDirectoryName(program) ?? "") || Holds(AppEntry.Expand(p.Folder.Trim().Trim('"')));
            });
    }

    public static bool IsExe(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}
