using System.IO;
using System.Runtime.Versioning;
using Microsoft.Win32;
using Wintainium.Core.Install;

namespace Wintainium.App.SelfSetup;

/// <summary>What Windows lists as installed: Settings > Apps, and the Start menu and Desktop shortcuts. Only read, never changed.</summary>
[SupportedOSPlatform("windows")]
internal sealed class InstalledPrograms : IInstalledPrograms
{
    private const string UninstallKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";

    private static readonly EnumerationOptions Everywhere = new() { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 4 };

    public IReadOnlyList<InstalledProgram> List()
    {
        var found = new List<InstalledProgram>();

        // the shell's shortcut reader wants a single-threaded apartment
        var reader = new Thread(() =>
        {
            found.AddRange(Apps());
            foreach (Environment.SpecialFolder f in new[]
            {
                Environment.SpecialFolder.Programs, Environment.SpecialFolder.CommonPrograms,
                Environment.SpecialFolder.DesktopDirectory, Environment.SpecialFolder.CommonDesktopDirectory,
            })
            {
                Try(() => ReadShortcuts(found, Environment.GetFolderPath(f)));
            }
        });
        reader.SetApartmentState(ApartmentState.STA);
        reader.IsBackground = true;
        reader.Start();
        reader.Join();
        return found;
    }

    public IReadOnlyList<InstalledProgram> Apps()
    {
        var found = new List<InstalledProgram>();
        Try(() => ReadApps(found, RegistryHive.CurrentUser, RegistryView.Default));
        Try(() => ReadApps(found, RegistryHive.LocalMachine, RegistryView.Registry64));
        Try(() => ReadApps(found, RegistryHive.LocalMachine, RegistryView.Registry32));
        return found;
    }

    private static void ReadApps(List<InstalledProgram> found, RegistryHive hive, RegistryView view)
    {
        using RegistryKey root = RegistryKey.OpenBaseKey(hive, view);
        using RegistryKey? apps = root.OpenSubKey(UninstallKey);
        foreach (string name in apps?.GetSubKeyNames() ?? [])
        {
            Try(() =>
            {
                using RegistryKey? app = apps!.OpenSubKey(name);
                string Text(string value) => app?.GetValue(value) as string ?? "";
                if (Text("DisplayName").Length > 0)
                {
                    found.Add(new InstalledProgram(
                        $@"{hive}\{view}\{name}", Text("DisplayName"), Text("DisplayIcon"), Text("InstallLocation"), Text("DisplayVersion") + "|" + Text("InstallDate"))
                    {
                        IsApp = true,
                        ForWholePc = hive == RegistryHive.LocalMachine,
                        Version = Text("DisplayVersion"),
                        Date = Text("InstallDate"),
                        Publisher = Text("Publisher"),
                        Links = string.Join('\n', new[] { Text("URLInfoAbout"), Text("URLUpdateInfo"), Text("HelpLink") }.Where(l => l.Length > 0)),
                        IsPart = app?.GetValue("SystemComponent") is 1 || Text("ParentKeyName").Length > 0 || Text("ReleaseType").Length > 0,
                    });
                }
            });
        }
    }

    private static void ReadShortcuts(List<InstalledProgram> found, string folder)
    {
        if (folder.Length == 0 || !Directory.Exists(folder))
        {
            return;
        }

        foreach (string lnk in Directory.EnumerateFiles(folder, "*.lnk", Everywhere))
        {
            Try(() =>
            {
                if (ShellLink.Target(lnk) is { Length: > 0 } target)
                {
                    string stamp = File.GetLastWriteTimeUtc(lnk).Ticks + "|" + File.GetCreationTimeUtc(lnk).Ticks;
                    found.Add(new InstalledProgram(lnk, Path.GetFileNameWithoutExtension(lnk), target, "", stamp));
                }
            });
        }
    }

    /// <summary>One entry that can't be read must not hide the others.</summary>
    private static void Try(Action read)
    {
        try
        {
            read();
        }
#pragma warning disable CA1031 // whatever the registry or the shell throws, the person can still pick the program
        catch (Exception)
#pragma warning restore CA1031
        {
            // left out
        }
    }
}
