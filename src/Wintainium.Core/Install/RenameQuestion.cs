namespace Wintainium.Core.Install;

/// <summary>
/// "What should the file be called after an update?" for an app that is one .exe with its version in its name (X-63).
/// The same words in Add app and at the first update.
/// </summary>
/// <param name="Folder">The program's folder, where updates go.</param>
/// <param name="Now">The program's file name.</param>
/// <param name="Next">The name a next version has, or would have.</param>
public sealed record RenameQuestion(string App, string Folder, string Now, string Next)
{
    public const string Title = "What should the file be called after an update?";

    public const string KeepLabel = "Keep this name";

    public const string RenameLabel = "Use the new version's name";

    /// <summary>The installed version as the list shows it; "" in Add app, or when the app isn't there.</summary>
    public string From { get; init; } = "";

    /// <summary>The version an update brings; "" in Add app.</summary>
    public string To { get; init; } = "";

    public string Update => From.Length > 0 && To.Length > 0 ? $"Update {App} from {From} to {To}" : $"Update {App}";

    public string About => $"The new version goes into {Folder}, in place of the old one. The old one is backed up. You are only asked once. You can change it later in Edit.";

    public string KeepNote => $"It stays {Now}. All your shortcuts keep working.";

    public string RenameNote => $"For example {Next}. Shortcuts on your desktop, Start menu and taskbar are changed for you.";

    /// <summary>The question for a program, or null when its name has no version in it: then the name just stays.</summary>
    /// <param name="newest">The file the latest release has for it, when known.</param>
    public static RenameQuestion? For(string app, string exe, string? newest = null)
    {
        ArgumentNullException.ThrowIfNull(exe);
        string name = Path.GetFileName(exe);
        if (FileRules.NextVersionName(name) is not string next)
        {
            return null;
        }

        return new RenameQuestion(app, Path.GetDirectoryName(exe) ?? "", name, newest is null || newest.Equals(name, StringComparison.OrdinalIgnoreCase) ? next : newest);
    }
}
