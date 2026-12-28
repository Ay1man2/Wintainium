using Wintainium.Core.Logging;
using Wintainium.Core.Token;

namespace Wintainium.Core.VirusTotal;

/// <summary>
/// The optional VirusTotal key in wintainium-virustotal.xml: encrypted like the GitHub token (DPAPI, this
/// Windows user only) and in the same file format, but a file of its own.
/// </summary>
public sealed class VirusTotalKeyStore(string path, ISecretProtector protector)
{
    public string FilePath => path;

    public bool HasSavedKey => File.Exists(path);

    /// <summary>The saved key, or null (with a warning when the file exists but can't be read).</summary>
    public string? Read(ILog log)
    {
        ArgumentNullException.ThrowIfNull(log);
        if (!HasSavedKey)
        {
            return null;
        }

        try
        {
            string key = TokenFile.Read(path, protector).Token;
            return VirusTotalKeyCheck.LooksRight(key) ? key : throw new TokenFileException("not a key");
        }
        catch (TokenFileException)
        {
            log.Write($"Could not read {path}. Click More > Setup to save the VirusTotal key again.", LogColor.Yellow);
            return null;
        }
    }

    /// <summary>Saves a key that <see cref="VirusTotalKeyCheck"/> accepted.</summary>
    public void Save(string key) => TokenFile.Write(path, new StoredToken(key, null), protector);
}
