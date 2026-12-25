using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>
/// The row menu's "Change exe path..." and "Switch to zip install...": fixes an entry in place, so
/// it doesn't have to be removed and added again. Other fields and their order are kept.
/// </summary>
public static class EntryEdits
{
    /// <summary>Sources whose releases list files Wintainium can download.</summary>
    private static readonly string[] DownloadSources = ["github", "gitlab", "gitea", "dolphin"];

    /// <summary>Why the row's exe can't be changed, or null when it can.</summary>
    public static string? CannotChangeExe(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.Self)
        {
            return "Wintainium's own row always points at itself.";
        }

        return row.Entry.HasInstalledTag
            ? $"{row.App} is a mod or data pack tracked by release, so it has no program to point at."
            : null;
    }

    /// <summary>Why the picked file can't be the app's program, or null when it can.</summary>
    public static string? CheckExe(string? path)
    {
        string p = (path ?? "").Trim().Trim('"');
        if (p.Length == 0)
        {
            return "No file was picked.";
        }

        string ext = Path.GetExtension(p);
        if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase))
        {
            return "That is a shortcut. Pick the program it opens (the .exe) instead.";
        }

        if (!ext.Equals(".exe", StringComparison.OrdinalIgnoreCase))
        {
            return "Pick a program file (.exe).";
        }

        return File.Exists(p) ? null : $"Not found: {p}";
    }

    /// <summary>Points the entry at another exe and saves the list. True when it changed.</summary>
    public static bool ChangeExe(AppSession session, AppRow row, string path)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(row);
        ILog log = session.Log;
        string? why = CannotChangeExe(row) ?? CheckExe(path);
        if (why is not null)
        {
            log.Write($"  {why}", LogColor.Yellow);
            return false;
        }

        AppEntry? entry = Find(session, row);
        if (entry is null)
        {
            return false;
        }

        string full = Path.GetFullPath(path.Trim().Trim('"'));
        if (SamePath(full, entry.ExpandedExe))
        {
            log.Write($"  {row.App} already points at {full}.");
            return false;
        }

        entry.Exe = KeepVariables(entry.Exe, full);
        session.List.Save();
        log.Write($"  {row.App} now points at {full}.", LogColor.Green);
        if (entry.Launch.Length > 0)
        {
            log.Write($"  Launch still starts {entry.ExpandedLaunch} (its \"launch\" in wintainium-apps.json).", LogColor.Yellow);
        }

        if (entry.InstallDir.Length > 0 && !IsInside(full, entry.ExpandedInstallDir))
        {
            log.Write($"  Zip updates still unpack into {entry.ExpandedInstallDir}. Use \"Switch to zip install...\" to change that.", LogColor.Yellow);
        }

        return true;
    }

    /// <summary>Why the row can't switch to zip install, or null when it can.</summary>
    public static string? CannotSwitchToZip(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        AppEntry e = row.Entry;
        if (row.Self)
        {
            return "Wintainium updates itself.";
        }

        if (e.Source.Equals("itch", StringComparison.OrdinalIgnoreCase))
        {
            return "itch.io downloads go through its website, so Wintainium can't unpack them.";
        }

        return HasDownloads(e) ? null : $"{row.App} has no release files to download.";
    }

    /// <summary>True when the entry's releases have files Wintainium can download.</summary>
    internal static bool HasDownloads(AppEntry e) =>
        e.DownloadUrl.Length > 0 || DownloadSources.Contains(e.Source, StringComparer.OrdinalIgnoreCase);

    /// <summary>The folder zip updates unpack into now (the exe's folder unless "installDir" is set).</summary>
    public static string DefaultZipFolder(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return ZipInstaller.AppFolder(row.Entry);
    }

    /// <summary>
    /// Folders that hold far more than one app. A zip update backs up and unpacks over the whole
    /// folder, so these are refused (a stray exe on the Desktop must not make the Desktop the app folder).
    /// </summary>
    public static IReadOnlyList<string> BroadFolders()
    {
        string profile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        string[] all =
        [
            profile,
            profile.Length > 0 ? Path.GetDirectoryName(Trimmed(profile)) ?? "" : "",
            profile.Length > 0 ? Path.Combine(profile, "Downloads") : "",
            profile.Length > 0 ? Path.Combine(profile, "AppData") : "",
            Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
            Environment.GetFolderPath(Environment.SpecialFolder.Desktop),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.Windows),
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            local,
            local.Length > 0 ? Path.Combine(local, "Programs") : "",
        ];
        return [.. all.Where(f => f.Length > 0)];
    }

    /// <summary>Why zip updates can't unpack into that folder, or null when they can.</summary>
    public static string? CheckZipFolder(string? folder, AppRow row, IEnumerable<string> broad)
    {
        ArgumentNullException.ThrowIfNull(row);
        return CheckZipFolder(folder, row.App, row.Entry.ExpandedExe, "Use \"Change exe path...\" first", broad);
    }

    /// <param name="fix">What to do first when the exe isn't in the folder ("Use ... first"); null for a mod, whose file can't be picked.</param>
    internal static string? CheckZipFolder(string? folder, string app, string exe, string? fix, IEnumerable<string> broad)
    {
        ArgumentNullException.ThrowIfNull(broad);
        string f = (folder ?? "").Trim().Trim('"');
        if (f.Length == 0)
        {
            return "No folder was picked.";
        }

        if (!Directory.Exists(f))
        {
            return $"Folder not found: {f}";
        }

        string full = Trimmed(Path.GetFullPath(f));
        if (string.Equals(full, Trimmed(Path.GetPathRoot(full) ?? ""), StringComparison.OrdinalIgnoreCase)
            || broad.Any(b => b.Length > 0 && (SamePath(full, b) || IsInside(b, full))))
        {
            return $"{full} holds much more than one app. Each update backs up and unpacks over the whole folder, so pick the app's own folder.";
        }

        if (exe.Length > 0 && !IsInside(exe, full))
        {
            return fix is null
                ? $"{app}'s tracked file ({exe}) is not in that folder. Pick the folder the mod is in now."
                : $"{app}'s exe ({exe}) is not in that folder, so updates would not change the version it shows. {fix}, or pick the folder it is in.";
        }

        return null;
    }

    /// <summary>
    /// Makes zip install the entry's first update method (in place of "download"), unpacking into
    /// <paramref name="folder"/>. Asks first, then saves the list. True when it changed.
    /// </summary>
    public static bool SwitchToZip(AppSession session, AppRow row, string folder, IUserPrompts prompts, IEnumerable<string>? broad = null)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(row);
        ArgumentNullException.ThrowIfNull(prompts);
        ILog log = session.Log;
        string? why = CannotSwitchToZip(row) ?? CheckZipFolder(folder, row, broad ?? BroadFolders());
        if (why is not null)
        {
            log.Write($"  {why}", LogColor.Yellow);
            return false;
        }

        AppEntry? entry = Find(session, row);
        if (entry is null)
        {
            return false;
        }

        string dir = Trimmed(Path.GetFullPath(folder.Trim().Trim('"')));
        IReadOnlyList<string> methods = entry.Update;
        bool zipFirst = methods[0].Equals("zip", StringComparison.OrdinalIgnoreCase);
        if (zipFirst && SamePath(dir, ZipInstaller.AppFolder(entry)))
        {
            log.Write($"  {row.App} already updates by unpacking the release into {dir}.");
            return false;
        }

        if (!prompts.Confirm($"Switch {row.App} to zip install? Each update backs up {dir} and unpacks the new release over it."))
        {
            log.Write("  Cancelled.");
            return false;
        }

        entry.Update = ["zip", .. methods.Where(m => !m.Equals("zip", StringComparison.OrdinalIgnoreCase) && !m.Equals("download", StringComparison.OrdinalIgnoreCase))];

        // "installDir" only when the folder isn't simply the exe's own (mods always keep theirs)
        string exeDir = Path.GetDirectoryName(entry.ExpandedExe) ?? "";
        if (!entry.HasInstalledTag && SamePath(dir, exeDir))
        {
            entry.Json.RemoveField("installDir");
        }
        else
        {
            entry.InstallDir = dir;
        }

        session.List.Save();
        log.Write($"  {row.App} now updates by unpacking the release into {dir}. The folder is backed up first each time.", LogColor.Green);
        if (!OffersArchive(row))
        {
            log.Write($"  The latest release has no .zip or .7z that matches its \"asset\" pattern. Edit \"asset\" in wintainium-apps.json if updates pick the wrong file.", LogColor.Yellow);
        }

        return true;
    }

    /// <summary>False when the row's latest release is known and no file it would pick can be unpacked.</summary>
    private static bool OffersArchive(AppRow row)
    {
        if (row.Entry.DownloadUrl.Length > 0 || row.Assets.Count == 0)
        {
            return true;
        }

        string pattern = row.Entry.Asset;
        return row.Assets.Any(a => (pattern.Length == 0 || AssetPicker.Matches(a.Name, pattern)) && IsArchive(a.Name));
    }

    internal static bool IsArchive(string file) =>
        file.EndsWith(".zip", StringComparison.OrdinalIgnoreCase) || file.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The new path, written with the old path's leading %VARIABLE% when the new one sits below the
    /// same folder (so %LOCALAPPDATA%\... stays portable between users).
    /// </summary>
    internal static string KeepVariables(string oldExe, string newFull)
    {
        if (!oldExe.StartsWith('%'))
        {
            return newFull;
        }

        int end = oldExe.IndexOf('%', 1);
        if (end < 2)
        {
            return newFull;
        }

        string variable = oldExe[..(end + 1)];
        string value = AppEntry.Expand(variable);
        if (value == variable || value.Length == 0)
        {
            return newFull;
        }

        string prefix = Trimmed(value) + Path.DirectorySeparatorChar;
        return newFull.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
            ? variable + Path.DirectorySeparatorChar + newFull[prefix.Length..]
            : newFull;
    }

    /// <summary>The list's own entry for the row (rows can outlive a reload of the list).</summary>
    internal static AppEntry? Find(AppSession session, AppRow row)
    {
        AppEntry? entry = session.List.Entries.FirstOrDefault(e => ReferenceEquals(e, row.Entry)) ?? session.List.Find(row.App);
        if (entry is null)
        {
            session.Log.Write($"  {row.App} is no longer in the list. Refresh and try again.", LogColor.Yellow);
        }

        return entry;
    }

    internal static string Trimmed(string path) =>
        path.Length > 3 ? path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) : path;

    internal static bool SamePath(string a, string b) =>
        a.Length > 0 && b.Length > 0 && string.Equals(Trimmed(Path.GetFullPath(a)), Trimmed(Path.GetFullPath(b)), StringComparison.OrdinalIgnoreCase);

    /// <summary>True when the file is somewhere below the folder.</summary>
    internal static bool IsInside(string file, string folder)
    {
        string dir = Trimmed(Path.GetFullPath(folder)) + Path.DirectorySeparatorChar;
        return Path.GetFullPath(file).StartsWith(dir, StringComparison.OrdinalIgnoreCase);
    }
}
