using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;

namespace Wintainium.Core.Install;

/// <summary>
/// When an app that is one .exe may be updated in place without the person picking that (X-63). It has to be clear
/// that the release's file is the app itself: a setup in the place of an installed program would break it.
/// </summary>
internal static class InPlace
{
    /// <summary>
    /// The ways to update for a row: "download" comes first as "replace" when the release has the app's new .exe and
    /// nobody chose yet. <paramref name="windows"/> is only read when everything else fits.
    /// </summary>
    public static IReadOnlyList<string> Methods(AppEntry app, IReadOnlyList<ReleaseAsset> assets, Func<IReadOnlyList<InstalledProgram>> windows) =>
        IsUnasked(app) && !app.IsSelf && !app.HasInstalledTag && EntryEdits.HasDownloads(app) && NewFile(app, assets) is not null && !IsInstalled(app.ExpandedExe, windows())
            ? Replacing(app.Update) : app.Update;

    /// <summary>An entry on "download" that nobody picked since "replace" exists: added before, or by Scan.</summary>
    public static bool IsUnasked(AppEntry app) => app.RenameFile is null && app.Update is [string first, ..] && IsDownload(first);

    public static bool IsDownload(string method) => method.Equals("download", StringComparison.OrdinalIgnoreCase);

    /// <summary>The same ways with "replace" first instead of "download".</summary>
    public static IReadOnlyList<string> Replacing(IReadOnlyList<string> methods) =>
        [ExeInstaller.Method, .. methods.Skip(1).Where(m => !m.Equals(ExeInstaller.Method, StringComparison.OrdinalIgnoreCase))];

    /// <summary>The release's file that is clearly the next version of the app's program, or null.</summary>
    public static ReleaseAsset? NewFile(AppEntry app, IReadOnlyList<ReleaseAsset> assets)
    {
        FileMatch match = FileMatch.Find(app, assets, RuntimeInformation.OSArchitecture);
        ReleaseAsset? file = match.Files.Count == 1 ? match.Files[0] : match.Suggested;
        return file is not null && Fits(app.ExpandedExe, file.Name) ? file : null;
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

    private static bool IsExe(string file) => file.EndsWith(".exe", StringComparison.OrdinalIgnoreCase);
}
