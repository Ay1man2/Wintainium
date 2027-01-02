using System.Diagnostics;
using System.Runtime.Versioning;
using Wintainium.Core.Install;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>X-64 with a real program: a copy of Windows' own winver.exe, which only shows a small window.</summary>
public class RunningProgramTests
{
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public async Task Only_the_program_at_that_path_is_running_and_closes()
    {
        using var dir = new TempDir();
        string winver = Path.Combine(Environment.SystemDirectory, "winver.exe");
        string mine = dir.File("a/winver.exe"), other = dir.File("b/winver.exe");
        foreach (string copy in new[] { mine, other })
        {
            Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
            File.Copy(winver, copy);
        }

        var shell = new WindowsShell();
        Assert.False(shell.IsRunning(mine));
        using Process p = Process.Start(mine)!;
        try
        {
            p.WaitForInputIdle(10_000);
            Assert.True(shell.IsRunning(mine));
            Assert.False(shell.IsRunning(other));
            Assert.False(shell.RunsAsAdministrator(other));

            shell.AskToClose(other);
            await Task.Delay(500);
            Assert.False(p.HasExited);

            // the window can take a moment to appear
            for (int i = 0; i < 40 && !p.HasExited; i++)
            {
                shell.AskToClose(mine);
                await Task.Delay(250);
            }

            Assert.True(p.HasExited);
            Assert.False(shell.IsRunning(mine));
        }
        finally
        {
            if (!p.HasExited)
            {
                p.Kill();
                await p.WaitForExitAsync();
            }
        }
    }
}
