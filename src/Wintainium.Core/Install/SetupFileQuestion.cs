namespace Wintainium.Core.Install;

/// <summary>
/// "Is this file a setup?", asked once at the first update of an app that was only downloaded until now, when it isn't
/// clear whether the release's .exe is the app itself (X-72).
/// </summary>
/// <param name="File">The release's file.</param>
/// <param name="Folder">The program's folder.</param>
public sealed record SetupFileQuestion(string App, string File, string Folder)
{
    public const string Title = "Is this file a setup?";

    public const string SetupLabel = "Yes, it's a setup";

    public const string AppLabel = "No, it's the app itself";

    public const string SetupNote = "The setup opens. Wintainium waits until you finish it, then shows the new version.";

    public const string Hint = "Not sure? Keep \"Yes\". Most apps you once installed with a setup update with a setup too.";

    /// <summary>The installed version as the list shows it.</summary>
    public string From { get; init; } = "";

    /// <summary>The version an update brings.</summary>
    public string To { get; init; } = "";

    public string Update => From.Length > 0 && To.Length > 0 ? $"Update {App} from {From} to {To}" : $"Update {App}";

    public string About => $"Wintainium can't tell what the new file {File} is. You are only asked once. You can change it later in Edit.";

    public string AppNote => $"It goes into {Folder}, in place of the old one. The old one is backed up.";
}
