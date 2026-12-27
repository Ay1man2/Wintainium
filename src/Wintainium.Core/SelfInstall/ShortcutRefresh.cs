using System.Text.RegularExpressions;

namespace Wintainium.Core.SelfInstall;

/// <summary>What a shortcut file says now. An empty icon file means Windows shows the target's own icon.</summary>
public sealed record ShortcutState(string Target, string Arguments, string IconFile, string AppId);

/// <summary>What to change in a shortcut; everything else in it stays as it is.</summary>
/// <param name="Target">Point it at the installed exe, without arguments, starting in the install folder.</param>
/// <param name="Icon">Show the installed exe's icon.</param>
/// <param name="AppId">Give it Wintainium's taskbar ID.</param>
public sealed record ShortcutFix(bool Target, bool Icon, bool AppId);

/// <summary>
/// X-44: when Wintainium is installed or updated, its own shortcuts that are old or broken are put
/// right. Without the taskbar ID the open window gets a second taskbar button, and one that points
/// at a deleted copy shows a blank icon. Only files that exist are looked at; none are added.
/// </summary>
public static partial class ShortcutRefresh
{
    public const string FileName = "Wintainium.lnk";

    /// <summary>
    /// What to change, or null to leave the shortcut alone: it is fine, isn't Wintainium's, opens
    /// another copy that is still there, or starts a deleted copy with options the user added.
    /// </summary>
    /// <param name="isGone">True when a file is missing, see <see cref="IsGone"/>.</param>
    public static ShortcutFix? Plan(ShortcutState now, string installedExe, string appId, Func<string, bool> isGone)
    {
        ArgumentNullException.ThrowIfNull(now);
        ArgumentNullException.ThrowIfNull(isGone);
        bool ours = Same(now.Target, installedExe);
        if (!ours && !IsDeadCopy(now, FolderOf(installedExe), isGone))
        {
            return null;
        }

        var fix = new ShortcutFix(
            Target: !ours,
            Icon: now.IconFile.Length > 0 && (isGone(now.IconFile) || (!ours && IsStandIn(now.IconFile))),
            AppId: !string.Equals(now.AppId, appId, StringComparison.Ordinal));
        return fix is { Target: false, Icon: false, AppId: false } ? null : fix;
    }

    /// <summary>
    /// True when a file is missing from one of this PC's own drives. A drive that isn't there now, a
    /// removable one and a network folder say nothing about whether the copy still exists. A file in a
    /// folder this user may not open counts as missing too: the shortcut can't start it either way.
    /// </summary>
    public static bool IsGone(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (file.Length < 3 || !char.IsAsciiLetter(file[0]) || file[1] != ':' || file[2] is not ('\\' or '/'))
        {
            return false;
        }

        try
        {
            var drive = new DriveInfo(file[..1]);
            return drive.DriveType == DriveType.Fixed && drive.IsReady && !File.Exists(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            return false;
        }
    }

    /// <summary>Wintainium's pins on the taskbar; Windows adds a number when the name is taken.</summary>
    public static bool IsPinName(string fileName) => PinName().IsMatch(fileName);

    /// <summary>
    /// A shortcut to a Wintainium.exe that was deleted, or (v0.2.0 and v0.3.0) one that runs
    /// Wintainium.ps1 through PowerShell when that script was deleted or is the stub in the install folder.
    /// </summary>
    private static bool IsDeadCopy(ShortcutState now, string installDir, Func<string, bool> isGone)
    {
        string program = NameOf(now.Target);
        if (program.Equals(SelfInstaller.ExeName, StringComparison.OrdinalIgnoreCase))
        {
            return now.Arguments.Trim().Length == 0 && isGone(now.Target);
        }

        if (!program.Equals("powershell.exe", StringComparison.OrdinalIgnoreCase) && !program.Equals("pwsh.exe", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        Match m = ScriptArguments().Match(now.Arguments);
        string script = m.Groups["script"].Value;
        return m.Success
            && NameOf(script).Equals(SelfInstaller.StubScript, StringComparison.OrdinalIgnoreCase)
            && (Same(FolderOf(script), installDir) || isGone(script));
    }

    /// <summary>The Windows icon that v0.2.0 and v0.3.0 put on a shortcut when they found none of their own.</summary>
    private static bool IsStandIn(string icon) => NameOf(icon).Equals("shell32.dll", StringComparison.OrdinalIgnoreCase);

    private static bool Same(string a, string b) => a.Length > 0 && b.Length > 0 && SelfInstaller.SameFolder(a, b);

    // the paths come from Windows, whatever system the tests run on
    private static string NameOf(string path) => path[(path.LastIndexOfAny(['\\', '/']) + 1)..];

    private static string FolderOf(string path) => path[..Math.Max(path.LastIndexOfAny(['\\', '/']), 0)];

    /// <summary>The arguments old Setups wrote: ... -File "folder\Wintainium.ps1" gui. More after that is the user's own.</summary>
    [GeneratedRegex("""(^|\s)-File\s+("(?<script>[^"]+)"|(?<script>[^\s"]+))(\s+(gui|setup))?\s*$""", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex ScriptArguments();

    [GeneratedRegex(@"^Wintainium( \(\d+\))?\.lnk$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PinName();
}
