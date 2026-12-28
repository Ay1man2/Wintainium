using System.Diagnostics;
using System.IO;

namespace Wintainium.WindowTest;

/// <summary>
/// Installs the exe into a temporary folder over an older version, with old and broken shortcuts in
/// temporary stand-ins for the Desktop, Start menu and taskbar pins, and checks which ones changed.
/// The shortcuts are written and read with Windows' own script objects, not with Wintainium's code.
/// </summary>
internal static class ShortcutCheck
{
    private const string Id = "Ay1man2.Wintainium";

    public static void Run(string exe)
    {
        string root = Directory.CreateTempSubdirectory("wintainium-shortcut-test-").FullName;
        string readOnly = Path.Combine(root, "links", "TaskBar", "Wintainium (4).lnk");
        try
        {
            string install = Path.Combine(root, "install");
            string installed = Path.Combine(install, "Wintainium.exe");
            string links = Path.Combine(root, "links");
            string desktop = Path.Combine(links, "Desktop", "Wintainium.lnk");
            string start = Path.Combine(links, "Programs", "Wintainium.lnk");
            string pin = Path.Combine(links, "TaskBar", "Wintainium.lnk");
            string otherPin = Path.Combine(links, "TaskBar", "Wintainium (2).lnk");
            string otherCopy = Path.Combine(root, "other", "Wintainium.exe");
            foreach (string f in new[] { installed, desktop, start, pin, otherCopy })
            {
                Directory.CreateDirectory(Path.GetDirectoryName(f)!);
            }

            File.WriteAllText(installed, "an older version");
            File.WriteAllText(otherCopy, "another copy");
            string marker = Path.Combine(install, "installed-version.txt");
            File.WriteAllText(marker, "0.1.0.0");

            string deleted = Path.Combine(root, "deleted", "Wintainium.exe");
            Write(desktop, deleted, "", deleted, "CTRL+ALT+F9");
            Write(start, installed, "", Path.Combine(install, "assets", "icon.ico"));
            Write(pin, Path.Combine(Environment.SystemDirectory, "WindowsPowerShell", "v1.0", "powershell.exe"),
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{Path.Combine(install, "Wintainium.ps1")}\" gui", "");
            Write(otherPin, otherCopy, "", otherCopy);

            // one that isn't a shortcut and one that can't be written must not stop the update or the others
            File.WriteAllText(Path.Combine(links, "TaskBar", "Wintainium (3).lnk"), "not a shortcut");
            Write(readOnly, installed, "", installed);
            File.SetAttributes(readOnly, FileAttributes.ReadOnly);
            byte[] otherBefore = File.ReadAllBytes(otherPin);
            Same("", AppId(start), "taskbar ID before the update");

            // the same download, but portable: it must not touch any of them
            string portable = Path.Combine(root, "portable");
            Directory.CreateDirectory(portable);
            File.Copy(exe, Path.Combine(portable, "Wintainium.exe"));
            File.WriteAllText(Path.Combine(portable, "portable.txt"), "");
            Start(Path.Combine(portable, "Wintainium.exe"), install, links);
            Same(deleted, (string)Open(desktop).TargetPath, "target after a portable copy ran");
            Same("", AppId(start), "taskbar ID after a portable copy ran");

            Start(exe, install, links);
            foreach (string lnk in new[] { desktop, start, pin })
            {
                Good(lnk, installed);
            }

            Same("Alt+Ctrl+F9", (string)Open(desktop).Hotkey, "hotkey");
            if (!File.ReadAllBytes(otherPin).AsSpan().SequenceEqual(otherBefore))
            {
                throw new StepFailedException("the shortcut to another copy changed");
            }

            // the installed exe replaced by hand; a shortcut the user deleted doesn't come back
            File.WriteAllText(marker, "0.1.0.0");
            File.Delete(desktop);
            Write(start, installed, "", installed);
            Same("", AppId(start), "taskbar ID before the second update");
            Start(installed, install, links);
            Good(start, installed);
            if (File.Exists(desktop))
            {
                throw new StepFailedException("a deleted shortcut came back");
            }
        }
        finally
        {
            try
            {
                if (File.Exists(readOnly))
                {
                    File.SetAttributes(readOnly, FileAttributes.Normal);
                }

                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Could not delete {root}: {ex.Message}");
            }
        }
    }

    internal static void Good(string lnk, string installed)
    {
        dynamic s = Open(lnk);
        string where = Path.GetFileName(Path.GetDirectoryName(lnk))!;
        Same(installed, (string)s.TargetPath, where + " target");
        Same("", (string)s.Arguments, where + " arguments");
        Same(Id, AppId(lnk), where + " taskbar ID");
        string icon = ((string)s.IconLocation).Split(',')[0];
        if (icon.Length > 0)
        {
            Same(installed, icon, where + " icon");
        }
    }

    private static void Start(string exe, string install, string links)
    {
        var start = new ProcessStartInfo(exe, "--install-only") { UseShellExecute = false };
        start.Environment["WINTAINIUM_INSTALL_DIR"] = install;
        start.Environment["WINTAINIUM_SHORTCUT_DIR"] = links;
        using Process p = Process.Start(start) ?? throw new StepFailedException($"{exe} did not start");
        if (!p.WaitForExit(60_000))
        {
            p.Kill();
            throw new StepFailedException($"{exe} --install-only did not finish");
        }

        Same("0", p.ExitCode.ToString(System.Globalization.CultureInfo.InvariantCulture), "exit code");
    }

    internal static void Write(string lnk, string target, string arguments, string icon, string hotkey = "")
    {
        File.Delete(lnk);
        dynamic s = Open(lnk);
        s.TargetPath = target;
        s.Arguments = arguments;
        if (icon.Length > 0)
        {
            s.IconLocation = icon + ",0";
        }

        if (hotkey.Length > 0)
        {
            s.Hotkey = hotkey;
        }

        s.Save();
    }

    private static dynamic Open(string lnk) => Script("WScript.Shell").CreateShortcut(lnk);

    private static string AppId(string lnk)
    {
        dynamic folder = Script("Shell.Application").NameSpace(Path.GetDirectoryName(lnk));
        return (string?)folder.ParseName(Path.GetFileName(lnk)).ExtendedProperty("System.AppUserModel.ID") ?? "";
    }

    private static dynamic Script(string name) => Activator.CreateInstance(Type.GetTypeFromProgID(name, throwOnError: true)!)!;

    private static void Same(string expected, string actual, string what)
    {
        if (!string.Equals(expected, actual, StringComparison.OrdinalIgnoreCase))
        {
            throw new StepFailedException($"{what}: expected \"{expected}\", found \"{actual}\"");
        }
    }
}
