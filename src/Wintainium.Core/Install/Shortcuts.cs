namespace Wintainium.Core.Install;

/// <summary>The shortcuts (without folder) that open the new name now, and those that could not be changed.</summary>
public sealed record ShortcutChange(IReadOnlyList<string> Changed, IReadOnlyList<string> Failed)
{
    public static ShortcutChange None { get; } = new([], []);
}

/// <summary>The Desktop, Start menu and taskbar shortcuts on this PC.</summary>
public interface IShortcuts
{
    /// <summary>
    /// Makes every shortcut to <paramref name="oldExe"/> open <paramref name="newExe"/>; the rest of the shortcut
    /// stays as it is. Never throws: a shortcut that can't be changed is listed.
    /// </summary>
    ShortcutChange Retarget(string oldExe, string newExe);
}
