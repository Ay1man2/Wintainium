using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.Versioning;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Install;

/// <summary>Questions to the user (Read-Host in v0.3.0). The window shows them as dialogs.</summary>
public interface IUserPrompts
{
    /// <summary>
    /// A yes/no question where closing the dialog means No. With <paramref name="yesIsDefault"/>
    /// (a "(Y/n)" question in v0.3.0), Enter answers Yes.
    /// </summary>
    bool Confirm(string question, bool yesIsDefault = false);

    /// <summary>
    /// One row per item and a Confirm button. Returns the confirmed index, or null when cancelled or closed.
    /// <paramref name="enterPicks"/> is the item selected at the start, which Enter confirms; with null
    /// nothing is selected, and nothing can be confirmed until an item is picked.
    /// </summary>
    int? Choose(string title, IReadOnlyList<string> items, int? enterPicks);

    /// <summary>
    /// A list with a tick box per item, all ticked at the start. Returns the ticked indexes (at least one)
    /// in list order, or null when cancelled or closed.
    /// </summary>
    IReadOnlyList<int>? ChooseSeveral(string title, IReadOnlyList<string> items);

    /// <summary>
    /// Waits for a setup that is open, then asks which program it installed. The program's full path,
    /// or null when cancelled or closed.
    /// </summary>
    string? PickInstalled(InstalledQuestion question);

    /// <summary>Waits for a setup that updates an app, until the app changed or the person stops waiting.</summary>
    SetupAnswer WaitForSetup(SetupQuestion question);

    /// <summary>
    /// Asks what a single .exe is called after its update, before the first one: true for the new version's name,
    /// false to keep the name, null when cancelled or closed.
    /// </summary>
    bool? RenameFile(RenameQuestion question);

    /// <summary>Asks to close the apps that are open. True once all of them are closed, false when cancelled or skipped.</summary>
    bool CloseApps(CloseQuestion question);

    /// <summary>Asks whether a release's .exe is a setup: true for a setup, false for the app itself, null when cancelled or closed.</summary>
    bool? IsSetupFile(SetupFileQuestion question);

    /// <summary>A typed answer ("" for Enter on an empty box). Null when the question is cancelled or closed.</summary>
    string? Ask(string question);
}

/// <summary>Shows how far an update is, next to the Cancel button. Calls come from the update's own thread.</summary>
public interface IUpdateProgress
{
    /// <summary>A download went on. <paramref name="total"/> is null when the server doesn't give the size.</summary>
    void Downloading(long received, long? total);

    /// <summary>
    /// Work of unknown length. With <paramref name="canCancel"/> false, app files are about to be changed:
    /// once this returns, Cancel can't be pressed any more.
    /// </summary>
    void Working(bool canCancel);
}

/// <summary>Things handed to Windows: links, programs, Explorer.</summary>
public interface IShell
{
    /// <summary>Opens an https link that was already checked.</summary>
    void OpenUrl(Uri link);

    void Start(string file, string workingDirectory);

    /// <summary>Starts a setup file. The task completes when it closed, and never when Windows can't tell.</summary>
    Task StartSetup(string file, string workingDirectory);

    /// <summary>Opens Explorer with the file selected.</summary>
    void ShowInExplorer(string file);

    void OpenFolder(string folder);

    /// <summary>True while that program (a full path) runs.</summary>
    bool IsRunning(string exe);

    /// <summary>True when the program runs with administrator rights that Wintainium doesn't have, so it can't ask it to close.</summary>
    bool RunsAsAdministrator(string exe);

    /// <summary>Asks the program's windows to close, as their X button does. Never ends a process.</summary>
    void AskToClose(string exe);
}

public static class ShellStart
{
    /// <summary>The user answered No to Windows' own question (unknown publisher, administrator rights).</summary>
    private const int ErrorCancelled = 1223;

    /// <summary>Starts a program; false when the user said no to Windows' question about it, which is not an error.</summary>
    public static bool TryStart(this IShell shell, string file, string workingDirectory, ILog log)
    {
        ArgumentNullException.ThrowIfNull(shell);
        return Try(() => shell.Start(file, workingDirectory), log);
    }

    /// <summary>Starts a setup file; null when the user said no to Windows' question about it.</summary>
    public static Task? TryStartSetup(this IShell shell, string file, string workingDirectory, ILog log)
    {
        ArgumentNullException.ThrowIfNull(shell);
        Task? ended = null;
        return Try(() => ended = shell.StartSetup(file, workingDirectory), log) ? ended : null;
    }

    private static bool Try(Action start, ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        try
        {
            start();
            return true;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == ErrorCancelled)
        {
            log.Write("  Cancelled.");
            return false;
        }
    }
}

/// <summary>Windows' "downloaded from the internet" mark (the Zone.Identifier stream).</summary>
public interface IFileMark
{
    void Mark(string file, string hostUrl);

    /// <summary>The mark's text, or null when the file has none.</summary>
    string? Read(string file);
}

/// <summary>What Windows Security detected in a file.</summary>
public sealed record ThreatDetection(string ThreatName, long ThreatId);

/// <summary>Reads Windows Security's recent detections. Throws UnauthorizedAccessException when it needs admin rights.</summary>
public interface IThreatInfo
{
    ThreatDetection? FindRecent(string fileName);
}

/// <summary>How a started program ended.</summary>
public sealed record ProcessOutcome(int ExitCode, string Errors);

/// <summary>Runs a program and calls <c>tick</c> while it works.</summary>
public interface IProcessRunner
{
    Task<ProcessOutcome> RunAsync(string file, IReadOnlyList<string> arguments, Action tick, TimeSpan tickEvery, CancellationToken cancel = default);
}

/// <summary>The real shell.</summary>
[SupportedOSPlatform("windows")]
public sealed class WindowsShell : IShell
{
    public void OpenUrl(Uri link)
    {
        ArgumentNullException.ThrowIfNull(link);
        using Process? p = Process.Start(new ProcessStartInfo(link.AbsoluteUri) { UseShellExecute = true });
    }

    public void Start(string file, string workingDirectory)
    {
        using Process? p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = workingDirectory });
    }

    public Task StartSetup(string file, string workingDirectory)
    {
        Process? p = Process.Start(new ProcessStartInfo(file) { UseShellExecute = true, WorkingDirectory = workingDirectory });
        return p is null ? Never() : EndOf(p);

        static Task Never() => new TaskCompletionSource().Task;

        static async Task EndOf(Process p)
        {
            using (p)
            {
                try
                {
                    await p.WaitForExitAsync().ConfigureAwait(false);
                    return;
                }
                catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or NotSupportedException)
                {
                    // Windows may refuse this for a setup that runs with administrator rights
                }
            }

            await Never().ConfigureAwait(false);
        }
    }

    public void ShowInExplorer(string file)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add("/select," + file);
        using Process? p = Process.Start(psi);
    }

    public void OpenFolder(string folder)
    {
        var psi = new ProcessStartInfo("explorer.exe") { UseShellExecute = false };
        psi.ArgumentList.Add(folder);
        using Process? p = Process.Start(psi);
    }

    public bool IsRunning(string exe) => RunningPrograms.Any(exe);

    public bool RunsAsAdministrator(string exe) => RunningPrograms.AsAdministrator(exe);

    public void AskToClose(string exe) => RunningPrograms.AskToClose(exe);
}

/// <summary>The mark as an NTFS stream, the way browsers and v0.3.0 write it.</summary>
public sealed class ZoneIdentifierMark : IFileMark
{
    public void Mark(string file, string hostUrl)
    {
        if (OperatingSystem.IsWindows())
        {
            File.WriteAllText(file + ":Zone.Identifier", $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={hostUrl}\r\n");
        }
    }

    public string? Read(string file)
    {
        if (!OperatingSystem.IsWindows())
        {
            return null;
        }

        try
        {
            return File.ReadAllText(file + ":Zone.Identifier");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}

/// <summary>Starts a program and waits, calling back on a timer.</summary>
public sealed class ProcessRunner : IProcessRunner
{
    /// <summary>How long a stopped program may take to be gone.</summary>
    private static readonly TimeSpan ExitTimeout = TimeSpan.FromSeconds(5);

    /// <summary>Told the process ID once it started (for tests).</summary>
    internal Action<int>? Started { get; init; }

    public async Task<ProcessOutcome> RunAsync(string file, IReadOnlyList<string> arguments, Action tick, TimeSpan tickEvery, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentNullException.ThrowIfNull(tick);
        var psi = new ProcessStartInfo(file)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardError = true,
            RedirectStandardOutput = true,
        };
        foreach (string a in arguments)
        {
            psi.ArgumentList.Add(a);
        }

        // Windows PowerShell must not pick up this process's module path
        psi.Environment.Remove("PSModulePath");
        using Process p = Process.Start(psi) ?? throw new InvalidOperationException($"Could not start {file}");
        Started?.Invoke(p.Id);
        Task<string> errors = p.StandardError.ReadToEndAsync(CancellationToken.None);
        Task<string> output = p.StandardOutput.ReadToEndAsync(CancellationToken.None);
        Task exited = p.WaitForExitAsync(CancellationToken.None);
        try
        {
            while (await Task.WhenAny(exited, Task.Delay(tickEvery, cancel)).ConfigureAwait(false) != exited)
            {
                cancel.ThrowIfCancellationRequested();
                tick();
            }
        }
        catch (OperationCanceledException)
        {
            // Cancel stops the work too: 7-Zip, or EmuDeck's PowerShell and whatever it started
            // and wait for the exit, so its files can be deleted
            KillTree(p);
            await Task.WhenAny(exited, Task.Delay(ExitTimeout, CancellationToken.None)).ConfigureAwait(false);
            throw;
        }

        await exited.ConfigureAwait(false);
        await output.ConfigureAwait(false);
        return new ProcessOutcome(p.ExitCode, (await errors.ConfigureAwait(false)).Trim());
    }

    internal static void KillTree(Process p)
    {
        try
        {
            if (!p.HasExited)
            {
                p.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or NotSupportedException)
        {
            // it ended on its own in the meantime
        }
    }
}
