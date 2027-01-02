using System.Diagnostics;
using System.Runtime.Versioning;
using Wintainium.Core.Install;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Install;

/// <summary>X-64 with a real program that only shows a window, made with the C# compiler that is part of Windows.</summary>
public class RunningProgramTests
{
    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public async Task Only_the_program_at_that_path_is_running_and_closes()
    {
        using var dir = new TempDir();
        string source = dir.Write("w.cs", "class P { [System.STAThread] static void Main() { System.Windows.Forms.Application.Run(new System.Windows.Forms.Form()); } }");
        string mine = dir.File("a/wintainium-test-window.exe"), other = dir.File("b/wintainium-test-window.exe");
        Directory.CreateDirectory(Path.GetDirectoryName(mine)!);
        Directory.CreateDirectory(Path.GetDirectoryName(other)!);
        string csc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), @"Microsoft.NET\Framework64\v4.0.30319\csc.exe");
        using (Process build = Process.Start(new ProcessStartInfo(csc, ["/nologo", "/target:winexe", "/r:System.Windows.Forms.dll", "/out:" + mine, source]) { CreateNoWindow = true })!)
        {
            await build.WaitForExitAsync();
            Assert.Equal(0, build.ExitCode);
        }

        File.Copy(mine, other);

        var shell = new WindowsShell();
        Assert.False(shell.IsRunning(mine));
        using Process p = Process.Start(mine)!;
        try
        {
            p.WaitForInputIdle(10_000);
            Assert.False(p.HasExited, "the test window closed by itself");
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

    [WindowsFact]
    [SupportedOSPlatform("windows")]
    public void The_own_process_counts_as_running() => Assert.True(new WindowsShell().IsRunning(Environment.ProcessPath!));
}
