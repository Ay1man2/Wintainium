using System.Globalization;
using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;

namespace Wintainium.Core.Status;

/// <summary>
/// X-39: the version Windows lists for an installed program that has none inside. Without it only dates
/// can be compared, and an old version that was installed recently would say "up to date".
/// </summary>
internal static partial class WindowsVersion
{
    /// <summary>The version, or "" when Windows doesn't say it clearly for exactly this program.</summary>
    /// <param name="name">What the app is called in Wintainium's list.</param>
    /// <param name="written">When the program was last changed. Later than its setup ran means it updated itself since, so the list may be behind.</param>
    public static string Of(string exe, string name, DateTime? written, IReadOnlyList<InstalledProgram> apps)
    {
        ArgumentNullException.ThrowIfNull(apps);
        if (string.IsNullOrEmpty(exe) || !Path.IsPathFullyQualified(exe))
        {
            return "";
        }

        InstalledProgram[] own = [.. apps.Where(p => p.IsApp && !p.IsPart && EntryEdits.SamePath(InstalledFinder.ProgramIn(p.Program), exe))];
        if (own.Length == 0)
        {
            string folder = Path.GetDirectoryName(exe) ?? "";
            if (folder.Length == 0 || EntryEdits.BroadFolders().Any(b => EntryEdits.SamePath(folder, b)))
            {
                return "";
            }

            // a plugin can be installed into the same folder: the entry with the app's name goes first, and
            // one that names another program is never this app's
            InstalledProgram[] here = [.. apps.Where(p => p.IsApp && !p.IsPart && EntryEdits.SamePath(AppEntry.Expand(p.Folder.Trim().Trim('"')), folder))];
            string[] names = [MainProgram.Plain(InstalledApps.PlainName(name)), MainProgram.Plain(Path.GetFileNameWithoutExtension(exe))];
            own = [.. here.Where(p => names.Contains(MainProgram.Plain(InstalledApps.PlainName(p.Name))))];
            if (own.Length == 0)
            {
                own = [.. here.Where(p => !InstalledFinder.ProgramIn(p.Program).EndsWith(".exe", StringComparison.OrdinalIgnoreCase))];
            }
        }

        string[] versions = [.. own.Select(p => Number().Match(p.Version.Trim()).Groups[1].Value).Distinct(StringComparer.OrdinalIgnoreCase)];
        return versions.Length == 1 && !own.Any(p => ChangedSince(p.Date, written)) ? versions[0] : "";
    }

    private static bool ChangedSince(string installed, DateTime? written) =>
        written is DateTime w
        && DateTime.TryParseExact(installed.Trim(), "yyyyMMdd", CultureInfo.InvariantCulture, DateTimeStyles.None, out DateTime day)
        && w.ToLocalTime().Date > day.AddDays(1);

    [GeneratedRegex(@"^v?(\d+(\.\d+)+.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex Number();
}
