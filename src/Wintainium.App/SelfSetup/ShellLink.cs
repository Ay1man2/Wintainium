using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.Versioning;
using System.Text;
using Wintainium.Core.SelfInstall;

namespace Wintainium.App.SelfSetup;

/// <summary>
/// Windows shortcuts (.lnk) through the shell's own ShellLink object, including the taskbar ID
/// (System.AppUserModel.ID) so a pinned shortcut and the open window share one button (H-01).
/// </summary>
[SupportedOSPlatform("windows")]
internal static class ShellLink
{
    private const ushort VtLpwstr = 31;
    private const int StgmRead = 0;
    private const int StgmReadWrite = 2;
    private const int ShcneUpdateItem = 0x2000;
    private const uint ShcnfPathW = 5;

    /// <summary>Room for the longest arguments a shortcut can hold, and any path.</summary>
    private const int MaxText = 32768;

    // PKEY_AppUserModel_ID
    private static readonly PropertyKey AppUserModelId = new(new Guid("9F4C2855-9F79-4B39-A8D0-E1D42DE1D5F3"), 5);

    public static void Write(string lnk, string target, string arguments, string workingDirectory, string description, string iconFile, string appId)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            link.SetPath(target);
            link.SetArguments(arguments);
            link.SetWorkingDirectory(workingDirectory);
            link.SetDescription(description);
            link.SetIconLocation(iconFile, 0);
            SetAppId(link, appId);
            ((IPersistFile)link).Save(lnk, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>Where a shortcut points, or null when it can't be read.</summary>
    public static string? Target(string lnk)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, 0);
            var sb = new StringBuilder(1024);
            link.GetPath(sb, sb.Capacity, IntPtr.Zero, 0);
            return sb.ToString();
        }
        catch (COMException)
        {
            return null;
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>X-44: what a shortcut says now. Nothing is searched for or repaired by Windows here.</summary>
    public static ShortcutState Read(string lnk)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, StgmRead);
            var target = new StringBuilder(MaxText);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            var arguments = new StringBuilder(MaxText);
            link.GetArguments(arguments, arguments.Capacity);
            var icon = new StringBuilder(MaxText);
            link.GetIconLocation(icon, icon.Capacity, out _);
            return new ShortcutState(
                Environment.ExpandEnvironmentVariables(target.ToString()),
                arguments.ToString(),
                Environment.ExpandEnvironmentVariables(icon.ToString()),
                AppIdOf(link));
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }
    }

    /// <summary>
    /// X-44: changes only what <paramref name="fix"/> names in an existing shortcut, in the same
    /// file, so a pin stays a pin and a hotkey stays set. Then tells the taskbar and desktop to look again.
    /// </summary>
    public static void Update(string lnk, ShortcutFix fix, string exe, string description, string appId)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, StgmReadWrite);
            if (fix.Target)
            {
                link.SetPath(exe);
                link.SetArguments("");
                link.SetWorkingDirectory(Path.GetDirectoryName(exe) ?? "");
                link.SetDescription(description);
            }

            if (fix.Icon)
            {
                link.SetIconLocation(exe, 0);
            }

            if (fix.AppId)
            {
                SetAppId(link, appId);
            }

            ((IPersistFile)link).Save(lnk, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }

        SHChangeNotify(ShcneUpdateItem, ShcnfPathW, lnk, IntPtr.Zero);
    }

    /// <summary>
    /// X-63: makes a shortcut open a program's new name, and show its icon when it showed the old one's.
    /// Arguments, the start folder, a hotkey and the taskbar ID stay, and so does a pin.
    /// </summary>
    public static void Retarget(string lnk, string from, string to)
    {
        var link = (IShellLinkW)new CShellLink();
        try
        {
            ((IPersistFile)link).Load(lnk, StgmReadWrite);
            link.SetPath(to);
            var icon = new StringBuilder(MaxText);
            link.GetIconLocation(icon, icon.Capacity, out int index);
            if (string.Equals(Environment.ExpandEnvironmentVariables(icon.ToString()), from, StringComparison.OrdinalIgnoreCase))
            {
                link.SetIconLocation(to, index);
            }

            ((IPersistFile)link).Save(lnk, true);
        }
        finally
        {
            Marshal.FinalReleaseComObject(link);
        }

        SHChangeNotify(ShcneUpdateItem, ShcnfPathW, lnk, IntPtr.Zero);
    }

    private static void SetAppId(IShellLinkW link, string appId)
    {
        var store = (IPropertyStore)link;
        var value = new PropVariant { Type = VtLpwstr, Pointer = Marshal.StringToCoTaskMemUni(appId) };
        try
        {
            PropertyKey key = AppUserModelId;
            store.SetValue(ref key, ref value);
            store.Commit();
        }
        finally
        {
            _ = PropVariantClear(ref value);
        }
    }

    private static string AppIdOf(IShellLinkW link)
    {
        PropertyKey key = AppUserModelId;
        ((IPropertyStore)link).GetValue(ref key, out PropVariant value);
        try
        {
            return value.Type == VtLpwstr ? Marshal.PtrToStringUni(value.Pointer) ?? "" : "";
        }
        finally
        {
            _ = PropVariantClear(ref value);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern void SHChangeNotify(int eventId, uint flags, string item1, IntPtr item2);

    [DllImport("ole32.dll")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int PropVariantClear(ref PropVariant pvar);

    [ComImport]
    [Guid("00021401-0000-0000-C000-000000000046")]
    private class CShellLink
    {
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("000214F9-0000-0000-C000-000000000046")]
    private interface IShellLinkW
    {
        void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile, int cch, IntPtr pfd, uint fFlags);

        void GetIDList(out IntPtr ppidl);

        void SetIDList(IntPtr pidl);

        void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cch);

        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);

        void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cch);

        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);

        void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cch);

        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);

        void GetHotkey(out short pwHotkey);

        void SetHotkey(short wHotkey);

        void GetShowCmd(out int piShowCmd);

        void SetShowCmd(int iShowCmd);

        void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath, int cch, out int piIcon);

        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);

        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);

        void Resolve(IntPtr hwnd, uint fFlags);

        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
    }

    [ComImport]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    [Guid("886D8EEB-8CF2-4446-8D02-CDBA1DBDCF99")]
    private interface IPropertyStore
    {
        void GetCount(out uint cProps);

        void GetAt(uint iProp, out PropertyKey pkey);

        void GetValue(ref PropertyKey key, out PropVariant pv);

        void SetValue(ref PropertyKey key, ref PropVariant pv);

        void Commit();
    }

    [StructLayout(LayoutKind.Sequential, Pack = 4)]
    private readonly struct PropertyKey(Guid formatId, uint propertyId)
    {
        public readonly Guid FormatId = formatId;
        public readonly uint PropertyId = propertyId;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct PropVariant
    {
        [FieldOffset(0)]
        public ushort Type;

        [FieldOffset(8)]
        public IntPtr Pointer;

        // PROPVARIANT is 16 bytes on 32-bit and 24 on 64-bit
        [FieldOffset(16)]
        public IntPtr Reserved;
    }
}
