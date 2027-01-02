using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using Wintainium.Core.SelfInstall;
using Wintainium.Core.Session;

namespace Wintainium.Core.Install;

/// <summary>
/// X-64: the processes of one program, found by its full path, so another program of the same name is never closed.
/// Nothing here ends a process.
/// </summary>
[SupportedOSPlatform("windows")]
internal static class RunningPrograms
{
    private const uint QueryLimitedInformation = 0x1000;
    private const uint TokenQuery = 0x8;
    private const int TokenElevation = 20;
    private const int AccessDenied = 5;
    private const uint OwnerOfWindow = 4;
    private const uint CloseMessage = 0x10;

    /// <summary>
    /// True while the program runs. A process whose path can't be read counts, and so does one with another path
    /// while the file is in use: a link or a mapped drive can give the same file two paths.
    /// </summary>
    public static bool Any(string exe)
    {
        bool others = false;
        foreach ((_, string? path) in Named(exe))
        {
            if (path is null || EntryEdits.SamePath(path, exe))
            {
                return true;
            }

            others = true;
        }

        return others && SelfInstaller.InUse(exe);
    }

    /// <summary>True when a process of the program runs as administrator and Wintainium doesn't.</summary>
    public static bool AsAdministrator(string exe) =>
        !Environment.IsPrivilegedProcess && Named(exe).Any(p => p.Path is null || (EntryEdits.SamePath(p.Path, exe) && Elevated(p.Id)));

    /// <summary>Asks the program's windows to close, as their X button does.</summary>
    public static void AskToClose(string exe)
    {
        var ids = Named(exe).Where(p => p.Path is not null && EntryEdits.SamePath(p.Path, exe)).Select(p => (uint)p.Id).ToHashSet();
        if (ids.Count == 0)
        {
            return;
        }

        EnumWindows((window, data) =>
        {
            _ = GetWindowThreadProcessId(window, out uint id);
            // a window that is off has a question of its own open. Closing a console would end its program at once
            if (ids.Contains(id) && IsWindowVisible(window) && IsWindowEnabled(window) && GetWindow(window, OwnerOfWindow) == IntPtr.Zero && !IsConsole(window))
            {
                PostMessage(window, CloseMessage, IntPtr.Zero, IntPtr.Zero);
            }

            return true;
        }, IntPtr.Zero);
    }

    /// <summary>The other processes with the program's file name; the path is null when Windows doesn't tell it.</summary>
    private static List<(int Id, string? Path)> Named(string exe)
    {
        var found = new List<(int, string?)>();
        string name = Path.GetFileNameWithoutExtension(exe);
        if (name.Length == 0)
        {
            return found;
        }

        foreach (Process p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                if (p.Id != Environment.ProcessId && PathOf(p.Id, out string? path))
                {
                    found.Add((p.Id, path));
                }
            }
        }

        return found;
    }

    /// <summary>False when the process ended meanwhile.</summary>
    private static bool PathOf(int id, out string? path)
    {
        path = null;
        IntPtr process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == IntPtr.Zero)
        {
            return Marshal.GetLastPInvokeError() == AccessDenied;
        }

        try
        {
            var text = new char[32768];
            int length = text.Length;
            if (QueryFullProcessImageName(process, 0, text, ref length))
            {
                path = new string(text, 0, length);
            }

            return true;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static bool Elevated(int id)
    {
        IntPtr process = OpenProcess(QueryLimitedInformation, false, id);
        if (process == IntPtr.Zero)
        {
            return Marshal.GetLastPInvokeError() == AccessDenied;
        }

        try
        {
            if (!OpenProcessToken(process, TokenQuery, out IntPtr token))
            {
                return Marshal.GetLastPInvokeError() == AccessDenied;
            }

            try
            {
                return GetTokenInformation(token, TokenElevation, out int elevated, sizeof(int), out _) && elevated != 0;
            }
            finally
            {
                CloseHandle(token);
            }
        }
        finally
        {
            CloseHandle(process);
        }
    }

    private static bool IsConsole(IntPtr window)
    {
        var name = new char[64];
        int length = GetClassName(window, name, name.Length);
        return new string(name, 0, length) == "ConsoleWindowClass";
    }

    private delegate bool WindowFound(IntPtr window, IntPtr data);

    [DllImport("kernel32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr OpenProcess(uint access, [MarshalAs(UnmanagedType.Bool)] bool inherit, int id);

    [DllImport("kernel32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", EntryPoint = "QueryFullProcessImageNameW", CharSet = CharSet.Unicode, SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool QueryFullProcessImageName(IntPtr process, uint flags, [Out] char[] name, ref int length);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool OpenProcessToken(IntPtr process, uint access, out IntPtr token);

    [DllImport("advapi32.dll", SetLastError = true)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetTokenInformation(IntPtr token, int what, out int value, int size, out int needed);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(WindowFound found, IntPtr data);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint process);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowEnabled(IntPtr window);

    [DllImport("user32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern IntPtr GetWindow(IntPtr window, uint which);

    [DllImport("user32.dll", EntryPoint = "GetClassNameW", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int GetClassName(IntPtr window, [Out] char[] name, int size);

    [DllImport("user32.dll", EntryPoint = "PostMessageW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr w, IntPtr l);
}
