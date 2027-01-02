using System.Diagnostics;

namespace Wintainium.Core.Status;

/// <summary>What the status engine needs to know about an app's program file.</summary>
public sealed record ExeInfo(bool Exists, string ProductVersion, DateTime? LastWriteUtc)
{
    public static readonly ExeInfo Missing = new(false, "", null);

    /// <summary>The name of the product the program says it is, as written in it; often empty or an engine's.</summary>
    public string ProductName { get; init; } = "";

    /// <summary>What Windows shows for the program, for example in Task Manager.</summary>
    public string Description { get; init; } = "";
}

/// <summary>Reads a program's version and date (Get-Item ... .VersionInfo.ProductVersion, LastWriteTimeUtc).</summary>
public interface IExeProbe
{
    ExeInfo Probe(string path);
}

public sealed class FileExeProbe : IExeProbe
{
    public ExeInfo Probe(string path)
    {
        if (string.IsNullOrEmpty(path))
        {
            return ExeInfo.Missing;
        }

        try
        {
            if (File.Exists(path))
            {
                FileVersionInfo? v = null;
                try
                {
                    v = FileVersionInfo.GetVersionInfo(path);
                }
                catch (FileNotFoundException)
                {
                    // gone meanwhile: no version
                }

                return new ExeInfo(true, v?.ProductVersion ?? "", File.GetLastWriteTimeUtc(path))
                {
                    ProductName = v?.ProductName ?? "",
                    Description = v?.FileDescription ?? "",
                };
            }

            // Test-Path is also true for a folder
            if (Directory.Exists(path))
            {
                return new ExeInfo(true, "", Directory.GetLastWriteTimeUtc(path));
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return ExeInfo.Missing;
        }

        return ExeInfo.Missing;
    }
}
