using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace Wintainium.App.SelfSetup;

/// <summary>Moves a file to the Recycle Bin the way Explorer does.</summary>
[SupportedOSPlatform("windows")]
internal static class RecycleBin
{
    private const uint Delete = 3;
    private const ushort Silent = 0x0004;
    private const ushort NoConfirmation = 0x0010;
    private const ushort AllowUndo = 0x0040;
    private const ushort NoErrorBox = 0x0400;

    /// <summary>Windows asks first when the file can't go to the bin (a USB stick, a network drive) and would be gone for good.</summary>
    private const ushort WarnWhenPermanent = 0x4000;

    /// <summary>False when the person said no to Windows' question.</summary>
    /// <exception cref="IOException">Windows could not move the file.</exception>
    public static bool Move(string file, IntPtr owner)
    {
        var op = new FileOperation
        {
            Owner = owner,
            Function = Delete,
            From = Path.GetFullPath(file) + "\0", // a list of names that ends with an empty one
            Flags = Silent | NoConfirmation | AllowUndo | NoErrorBox | WarnWhenPermanent,
        };
        int error = SHFileOperation(ref op);
        if (op.Aborted)
        {
            return false;
        }

        if (error != 0 || File.Exists(file))
        {
            throw new IOException($"Windows could not delete {file} (0x{error:X}).");
        }

        return true;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct FileOperation
    {
        public IntPtr Owner;
        public uint Function;
        [MarshalAs(UnmanagedType.LPWStr)] public string From;
        [MarshalAs(UnmanagedType.LPWStr)] public string? To;
        public ushort Flags;
        [MarshalAs(UnmanagedType.Bool)] public bool Aborted;
        public IntPtr NameMappings;
        [MarshalAs(UnmanagedType.LPWStr)] public string? ProgressTitle;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, EntryPoint = "SHFileOperationW")]
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    private static extern int SHFileOperation(ref FileOperation operation);
}
