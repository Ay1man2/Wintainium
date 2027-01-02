namespace Wintainium.Core.Install;

/// <summary>An app that is open and has to close before its files can be changed.</summary>
/// <param name="AsAdministrator">Windows doesn't let Wintainium close it, nor open it the same way again.</param>
public sealed record OpenApp(string Name, string Exe, bool AsAdministrator);

/// <summary>What the "close the app" box shows.</summary>
/// <param name="Apps">A row per app; empty when the question names the only one.</param>
/// <param name="MainButton">"" when there is nothing Wintainium can close.</param>
public sealed record CloseText(string Question, string Note, IReadOnlyList<string> Apps, string MainButton, string StopButton);

/// <summary>
/// X-64: asks to close the apps that are open, before anything is downloaded. Apps are asked to close as their X
/// button does and never forced, so they can still ask to save.
/// </summary>
/// <param name="several">Update all: the other apps go on without the ones that are skipped.</param>
public sealed class CloseQuestion(IReadOnlyList<OpenApp> apps, IShell shell, bool several)
{
    /// <summary>The apps that are open now.</summary>
    public IReadOnlyList<OpenApp> StillOpen() => [.. apps.Where(a => shell.IsRunning(a.Exe))];

    public void AskToClose()
    {
        foreach (OpenApp app in StillOpen().Where(a => !a.AsAdministrator))
        {
            shell.AskToClose(app.Exe);
        }
    }

    /// <summary>The question at the start.</summary>
    public CloseText Start => Ask(apps);

    /// <summary>After the apps were asked to close and some didn't.</summary>
    public CloseText Waiting(IReadOnlyList<OpenApp> open)
    {
        ArgumentNullException.ThrowIfNull(open);
        if (open.All(a => a.AsAdministrator))
        {
            return Ask(open);
        }

        return open.Count == 1
            ? new CloseText($"{open[0].Name} is still open",
                $"It may be asking you something, such as whether to save. Answer it, or close {open[0].Name} yourself. The update then goes on by itself.",
                [], "Try again", Stop(open))
            : new CloseText($"{open.Count} apps are still open",
                "They may be asking you something, such as whether to save. Answer them, or close them yourself. The updates then go on by themselves.",
                Rows(open), "Try again", Stop(open));
    }

    private CloseText Ask(IReadOnlyList<OpenApp> open)
    {
        bool byHand = open.All(a => a.AsAdministrator);
        string skip = !several ? "" : open.Count == 1 ? " If you skip it, your other apps are still updated." : " If you skip them, your other apps are still updated.";
        if (open.Count == 1)
        {
            string app = open[0].Name;
            return byHand
                ? new CloseText($"Close {app} yourself to update it",
                    $"{app} runs as administrator, so Windows doesn't let Wintainium close it. Once you close it, the update goes on by itself. You then open it again yourself." + skip,
                    [], "", Stop(open))
                : new CloseText($"Close {app} to update it?",
                    $"Save your game or work in {app} first, because it may close without asking. It opens again after the update." + skip,
                    [], "Close it for me", Stop(open));
        }

        return byHand
            ? new CloseText($"Close {open.Count} open apps yourself to update them",
                "They run as administrator, so Windows doesn't let Wintainium close them. Once you close them, the updates go on by themselves. You then open them again yourself." + skip,
                Rows(open), "", Stop(open))
            : new CloseText($"Close {open.Count} open apps to update them?",
                "Save your game or work in them first, because they may close without asking. They open again after the updates." + skip,
                Rows(open), "Close them for me", Stop(open));
    }

    private string Stop(IReadOnlyList<OpenApp> open) => !several ? "Cancel" : open.Count == 1 ? "Skip it" : "Skip them";

    private static string[] Rows(IReadOnlyList<OpenApp> open) =>
        [.. open.Select(a => a.AsAdministrator && !open.All(o => o.AsAdministrator) ? $"{a.Name} (runs as administrator: close and reopen it yourself)" : a.Name)];
}
