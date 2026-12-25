using System.Text.RegularExpressions;
using Wintainium.Core.Data;
using Wintainium.Core.Install;

namespace Wintainium.Core.Session;

/// <summary>Finds the program a setup installed, from what Windows lists before and after it ran (X-35).</summary>
public static partial class InstalledFinder
{
    /// <summary>
    /// Programs of entries the setup added or changed, and of entries named like the app (a reinstall may
    /// change nothing). Uninstallers and other helpers are left out. One is likely only when its name fits
    /// the app, so another program that updated itself meanwhile is never picked.
    /// </summary>
    /// <param name="names">Names the app goes by, best first.</param>
    /// <param name="broad">Folders that can't be one app's own, so their programs aren't listed.</param>
    public static FoundPrograms Find(
        IReadOnlyList<InstalledProgram> before, IReadOnlyList<InstalledProgram> after, IReadOnlyList<string> names, IEnumerable<string> broad)
    {
        ArgumentNullException.ThrowIfNull(before);
        ArgumentNullException.ThrowIfNull(after);
        ArgumentNullException.ThrowIfNull(names);
        string[] wide = [.. broad ?? []];
        string[] plain = [.. names.Select(MainProgram.Plain).Where(n => n.Length >= 3).Distinct()];
        var old = before.ToHashSet();
        var found = new Dictionary<string, (string Path, int Rank)>(StringComparer.OrdinalIgnoreCase);
        foreach (InstalledProgram p in after)
        {
            bool changed = !old.Contains(p);
            bool named = Fits(p.Name);
            if (!changed && !named)
            {
                continue;
            }

            foreach (string exe in ProgramsOf(p))
            {
                // 3 = named like the app and changed by the setup, 2 = named like it, 1 = only changed
                int rank = named || Fits(Path.GetFileNameWithoutExtension(exe)) ? (changed ? 3 : 2) : 1;
                if (!found.TryGetValue(exe, out var known) || known.Rank < rank)
                {
                    found[exe] = (exe, rank);
                }
            }
        }

        var ordered = found.Values.OrderByDescending(f => f.Rank).ThenBy(f => f.Path, StringComparer.OrdinalIgnoreCase).ToList();
        string[] all = [.. ordered.Select(f => f.Path)];
        if (ordered.Count == 0 || ordered[0].Rank == 1)
        {
            return new FoundPrograms(all, null);
        }

        string[] best = [.. ordered.Where(f => f.Rank == ordered[0].Rank).Select(f => f.Path)];
        string? likely = best.Length == 1 ? best[0] : MainProgram.Guess(best, [.. names]);
        return new FoundPrograms(all, likely is null ? null : Array.IndexOf(all, likely));

        bool Fits(string name)
        {
            string n = MainProgram.Plain(name);
            return plain.Any(p => n.Contains(p, StringComparison.Ordinal));
        }

        // the folder is only searched when the entry itself names no usable program
        IReadOnlyList<string> ProgramsOf(InstalledProgram p) =>
            Usable(ProgramIn(p.Program)) is string named ? [named] : [.. InFolder(p.Folder).Select(Usable).OfType<string>()];

        string? Usable(string path)
        {
            if (EntryEdits.CheckExe(path) is not null || !Path.IsPathFullyQualified(path))
            {
                return null;
            }

            string full = Path.GetFullPath(path);
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            if (windows.Length > 0 && EntryEdits.IsInside(full, windows))
            {
                return null;
            }

            string stem = Path.GetFileNameWithoutExtension(full);
            return MainProgram.IsHelper(stem) && !plain.Contains(MainProgram.Plain(stem)) ? null : full;
        }

        string[] InFolder(string folder)
        {
            string dir = AppEntry.Expand(folder.Trim().Trim('"'));
            if (dir.Length == 0 || !Path.IsPathFullyQualified(dir) || !Directory.Exists(dir))
            {
                return [];
            }

            string full = EntryEdits.Trimmed(Path.GetFullPath(dir));
            if (EntryEdits.SamePath(full, Path.GetPathRoot(full) ?? "") || wide.Any(b => b.Length > 0 && EntryEdits.SamePath(full, b)))
            {
                return [];
            }

            try
            {
                return Directory.GetFiles(full, "*.exe");
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return [];
            }
        }
    }

    /// <summary>The program in a DisplayIcon value or shortcut target: without quotes and the icon number, variables filled in.</summary>
    internal static string ProgramIn(string? text) =>
        AppEntry.Expand(IconNumber().Replace((text ?? "").Trim(), "").Trim().Trim('"'));

    [GeneratedRegex(@",\s*-?\d+$", RegexOptions.CultureInvariant)]
    private static partial Regex IconNumber();
}
