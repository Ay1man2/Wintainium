using System.IO;
using System.Windows;
using Microsoft.Win32;

namespace Wintainium.App.Ui;

/// <summary>Windows' own file and folder pickers, opened where the app is now.</summary>
internal static class Pickers
{
    /// <summary>A program (shortcuts are followed), or null when cancelled.</summary>
    public static string? Exe(Window owner, string title, string current)
    {
        var pick = new OpenFileDialog
        {
            Title = title,
            Filter = "Programs (*.exe)|*.exe",
            DereferenceLinks = true,
            CheckFileExists = true,
        };
        if (StartFolder(Path.GetDirectoryName(current)) is string start)
        {
            pick.InitialDirectory = start;
        }

        return pick.ShowDialog(owner) == true ? pick.FileName : null;
    }

    /// <summary>A folder, or null when cancelled.</summary>
    public static string? Folder(Window owner, string title, string current)
    {
        var pick = new OpenFolderDialog { Title = title, Multiselect = false };
        if (StartFolder(current) is string start)
        {
            pick.InitialDirectory = start;
        }

        return pick.ShowDialog(owner) == true ? pick.FolderName : null;
    }

    /// <summary>The folder a picker opens in: the given one, or its nearest parent that exists.</summary>
    private static string? StartFolder(string? folder)
    {
        for (string? d = folder; !string.IsNullOrEmpty(d); d = Path.GetDirectoryName(d))
        {
            if (Directory.Exists(d))
            {
                return d;
            }
        }

        return null;
    }
}
