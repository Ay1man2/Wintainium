using Wintainium.Core.Logging;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>Everything downloads and installs need from outside: network, user, Windows and folders.</summary>
public sealed class InstallContext
{
    public required HttpClient Http { get; init; }

    public required ILog Log { get; init; }

    public required IUserPrompts Prompts { get; init; }

    public required IShell Shell { get; init; }

    public IFileMark Mark { get; init; } = new ZoneIdentifierMark();

    public IThreatInfo? Threats { get; init; }

    /// <summary>What is installed on this PC, to find an app its setup installed; null when it can't be read.</summary>
    public IInstalledPrograms? Installed { get; init; }

    /// <summary>The shortcuts to change when an update renames a program; null when they can't be reached.</summary>
    public IShortcuts? Shortcuts { get; init; }

    /// <summary>Reads the version and date of an app's program, to notice that its setup replaced it.</summary>
    public IExeProbe Probe { get; init; } = new FileExeProbe();

    /// <summary>Told how far an update is; null when nothing shows it.</summary>
    public IUpdateProgress? Progress { get; init; }

    public IProcessRunner Processes { get; init; } = new ProcessRunner();

    /// <summary>Where downloads are saved.</summary>
    public required string DownloadDir { get; init; }

    /// <summary>EmuDeck's own program, opened for apps EmuDeck manages.</summary>
    public string EmuDeckExe { get; init; } = Environment.ExpandEnvironmentVariables(@"%LOCALAPPDATA%\Programs\EmuDeck\EmuDeck.exe");

    /// <summary>EmuDeck's data folder (%APPDATA%\EmuDeck): its backend, temp and logs.</summary>
    public string EmuDeckData { get; init; } = Environment.ExpandEnvironmentVariables(@"%APPDATA%\EmuDeck");

    /// <summary>EmuDeck's 7-Zip, used for .7z (and .zip) when present.</summary>
    public string EmuDeckSevenZip => Path.Combine(EmuDeckData, "backend", "wintools", "7z.exe");

    /// <summary>Finds an installed 7-Zip, or null; asked each time, since it can be installed meanwhile (X-49).</summary>
    public Func<string?> InstalledSevenZip { get; init; } = () => null;

    /// <summary>The 7-Zip that unpacks .7z files: EmuDeck's, else an installed one. The file may not exist.</summary>
    public string SevenZip => File.Exists(EmuDeckSevenZip) ? EmuDeckSevenZip : InstalledSevenZip() ?? EmuDeckSevenZip;

    /// <summary>Folder for unpacking before files are copied into place.</summary>
    public string TempDir { get; init; } = Path.GetTempPath();

    /// <summary>Waits; tests pass a no-op.</summary>
    public Func<TimeSpan, CancellationToken, Task> Delay { get; init; } = Task.Delay;

    public Func<DateTime> Now { get; init; } = () => DateTime.Now;

    /// <summary>How many update backups of one folder to keep (X-12).</summary>
    public int BackupsToKeep { get; init; } = 2;
}
