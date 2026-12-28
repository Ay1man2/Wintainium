namespace Wintainium.Core.Install;

/// <summary>One thing Windows knows is installed: an entry of Settings > Apps, or a Start menu or Desktop shortcut.</summary>
/// <param name="Key">Where it was read from, so the same entry is found again after a setup.</param>
/// <param name="Program">The program it opens or takes its icon from; "" when it doesn't say.</param>
/// <param name="Folder">The folder it says it is installed in; "" when it doesn't say.</param>
/// <param name="Stamp">Changes when a setup writes the entry again.</param>
public sealed record InstalledProgram(string Key, string Name, string Program, string Folder, string Stamp)
{
    /// <summary>The version it says it is; "" when it doesn't say.</summary>
    public string Version { get; init; } = "";

    /// <summary>The day it was installed (yyyyMMdd); "" when it doesn't say.</summary>
    public string Date { get; init; } = "";

    public string Publisher { get; init; } = "";

    /// <summary>The web addresses it recorded about itself (about, updates, help), one per line.</summary>
    public string Links { get; init; } = "";

    /// <summary>Hidden from Settings > Apps, or a part or an update of another entry.</summary>
    public bool IsPart { get; init; }

    /// <summary>An entry of Settings > Apps, not a shortcut.</summary>
    public bool IsApp { get; init; }

    /// <summary>Recorded for every user, which takes administrator rights.</summary>
    public bool ForWholePc { get; init; }
}

/// <summary>Reads what is installed on this PC. Nothing is changed.</summary>
public interface IInstalledPrograms
{
    IReadOnlyList<InstalledProgram> List();

    /// <summary>Only the entries of Settings > Apps, which are quick to read.</summary>
    IReadOnlyList<InstalledProgram> Apps() => [.. List().Where(p => p.IsApp)];
}

/// <summary>The programs a setup may have installed, best first.</summary>
/// <param name="Likely">The index of the one that is clearly the app, or null.</param>
public sealed record FoundPrograms(IReadOnlyList<string> Programs, int? Likely)
{
    /// <summary>The likely one is where this known app always goes, so nobody has to confirm it.</summary>
    public bool Sure { get; init; }
}

/// <summary>What the box needs that waits for a setup and then asks which program it installed (X-36).</summary>
/// <param name="Ended">Completes when the setup closed. It may never do so, or too early when the setup goes on in another process.</param>
/// <param name="Find">Looks for the installed program; slow enough to run off the window's thread.</param>
/// <param name="Check">Why a program can't be the app, or null when it can.</param>
public sealed record InstalledQuestion(string App, Task Ended, Func<FoundPrograms> Find, Func<string, string?> Check)
{
    /// <summary>Which of several setups this is, such as "Setup 1 of 3, next is Kite"; "" when it's the only one.</summary>
    public string Step { get; init; } = "";

    /// <summary>For a known app: its program at the usual place, once it is there. A setup can close before it is done.</summary>
    public ArrivalWatch? Arrival { get; init; }
}

/// <summary>Waits for a program a setup is still copying: it is there once two looks in a row find it unchanged.</summary>
/// <param name="places">Where it can be, best first.</param>
public sealed class ArrivalWatch(IReadOnlyList<string> places)
{
    private (string Path, long Size, DateTime Written)? last;

    /// <summary>One look, to be repeated about every second. The program's path once it has arrived, else null.</summary>
    public string? Look()
    {
        (string, long, DateTime)? now = null;
        try
        {
            now = places.Select(p => new FileInfo(p)).FirstOrDefault(f => f.Exists && f.Length > 0) is FileInfo f ? (f.FullName, f.Length, f.LastWriteTimeUtc) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // gone again or locked: look later
        }

        string? arrived = now is not null && now == last ? now.Value.Item1 : null;
        last = now;
        return arrived;
    }
}
