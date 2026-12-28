namespace Wintainium.Core.Install;

/// <summary>
/// Finds the 7-Zip its installer put on this PC (X-49). Only places that need administrator rights to change
/// count: Program Files, and the folder recorded for the whole PC. A 7z.exe anywhere else is never run.
/// </summary>
public static class SevenZipFinder
{
    /// <param name="programFiles">The Program Files folder; "" when there is none.</param>
    /// <param name="installed">What Windows lists as installed; null when it can't be read.</param>
    public static string? Find(string programFiles, IInstalledPrograms? installed)
    {
        if (In(string.IsNullOrEmpty(programFiles) ? "" : Path.Combine(programFiles, "7-Zip")) is string usual)
        {
            return usual;
        }

        return (installed?.Apps() ?? [])
            .Where(p => p.IsApp && p.ForWholePc && p.Name.StartsWith("7-Zip ", StringComparison.OrdinalIgnoreCase))
            .Select(p => In(p.Folder.Trim().Trim('"')))
            .FirstOrDefault(f => f is not null);
    }

    private static string? In(string folder)
    {
        if (!Path.IsPathFullyQualified(folder))
        {
            return null;
        }

        string exe = Path.Combine(folder, "7z.exe");
        return File.Exists(exe) ? exe : null;
    }
}
