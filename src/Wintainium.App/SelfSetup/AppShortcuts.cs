using System.IO;
using System.Runtime.Versioning;
using Wintainium.Core.Install;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.SelfSetup;

/// <summary>
/// X-63: the Desktop, Start menu (with its Startup folder) and taskbar shortcuts of the apps in the list, for
/// when an update renames a program. A test install (WINTAINIUM_INSTALL_DIR) never sees the real ones.
/// </summary>
[SupportedOSPlatform("windows")]
internal sealed class AppShortcuts : IShortcuts
{
    private static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, IgnoreInaccessible = true };

    public ShortcutChange Retarget(string oldExe, string newExe)
    {
        var changed = new List<string>();
        var failed = new List<string>();

        // the shell's shortcut object wants a thread of its own kind
        var worker = new Thread(() =>
        {
            foreach (string lnk in Folders().SelectMany(Shortcuts).Distinct(StringComparer.OrdinalIgnoreCase))
            {
                bool opensIt = false;
                try
                {
                    opensIt = string.Equals(Environment.ExpandEnvironmentVariables(ShellLink.Target(lnk) ?? ""), oldExe, StringComparison.OrdinalIgnoreCase);
                    if (opensIt)
                    {
                        ShellLink.Retarget(lnk, oldExe, newExe);
                        changed.Add(Path.GetFileNameWithoutExtension(lnk));
                    }
                }
#pragma warning disable CA1031 // the update is done either way, whatever the shell throws for one shortcut
                catch (Exception)
#pragma warning restore CA1031
                {
                    if (opensIt)
                    {
                        failed.Add(Path.GetFileNameWithoutExtension(lnk));
                    }
                }
            }
        });
        worker.SetApartmentState(ApartmentState.STA);
        worker.IsBackground = true;
        worker.Start();
        worker.Join();
        return new ShortcutChange(changed, failed);
    }

    private static IEnumerable<string> Folders()
    {
        if (SelfInstaller.IsTestInstall())
        {
            string? test = Environment.GetEnvironmentVariable("WINTAINIUM_SHORTCUT_DIR");
            return string.IsNullOrEmpty(test) ? [] : [test];
        }

        return
        [
            Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonDesktopDirectory),
            Environment.GetFolderPath(Environment.SpecialFolder.StartMenu),
            Environment.GetFolderPath(Environment.SpecialFolder.CommonStartMenu),
            Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned"),
        ];
    }

    private static string[] Shortcuts(string folder)
    {
        try
        {
            return folder.Length > 0 && Directory.Exists(folder) ? Directory.GetFiles(folder, "*.lnk", Everywhere) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return []; // the other folders are still looked at
        }
    }
}
