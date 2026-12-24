using System.Windows.Automation;

namespace Wintainium.WindowTest;

/// <summary>
/// The click-through, in order. Each step starts and ends with the full list and no dialog open.
/// A new feature adds its step before "close".
/// </summary>
internal static class Steps
{
    public static readonly (string Name, Action<AppWindow, SampleData> Run)[] All =
    [
        ("list", List),
        ("search and filter", SearchAndFilter),
        ("update questions", UpdateQuestions),
        ("double-click a choice", DoubleClickAChoice),
        ("whats new", WhatsNew),
        ("add app cancel", AddAppCancel),
        ("right-click menu", RightClickMenu),
        ("close", Close),
    ];

    private static void List(AppWindow app, SampleData data)
    {
        app.WaitForMainWindow();
        app.WaitForApps(SampleData.InListOrder);
        Console.WriteLine($"      list shown {app.SinceStart.TotalSeconds:0.0} s after start");
        app.WaitUntilReady();
        app.Shot();
        Row(app, SampleData.Updatable, "UPDATE", "v1.0.0", "v1.2.0", "2026-01-15", "zip install");
        Row(app, SampleData.UpToDate, "up to date", "v3.1.0", "zip install");
        Row(app, SampleData.Missing, "exe not found");
        Row(app, SampleData.Manual, "check manually");
        Contains(app.TextOf("Summary"), "1 update available  -  1 needs attention  -  5 apps");
    }

    private static void SearchAndFilter(AppWindow app, SampleData data)
    {
        app.Type("Search", "LANTERN");
        app.WaitForApps(SampleData.UpToDate);
        app.Shot("search");
        app.Type("Search", "");
        app.WaitForApps(SampleData.InListOrder);

        app.Toggle("OnlyUpdates");
        app.WaitForApps(SampleData.Updatable, SampleData.Missing, SampleData.Manual);
        app.Shot("only-updates");
        app.Toggle("OnlyUpdates");
        app.WaitForApps(SampleData.InListOrder);
    }

    private static void UpdateQuestions(AppWindow app, SampleData data)
    {
        app.Select(SampleData.UpToDate);
        app.Click("BtnUpdate");
        AutomationElement anyway = app.Dialog($"{SampleData.UpToDate} is up to date. Run its update anyway?");
        app.Shot("anyway");
        app.Answer(anyway, "No");
        app.WaitUntilReady();

        // two update methods: double-click asks which
        app.DoubleClick(SampleData.Updatable);
        AutomationElement how = app.Dialog($"How do you want to update {SampleData.Updatable}?");
        app.Shot("how");
        app.Answer(how, "Cancel");
        app.WaitUntilReady();

        // one button per choice: a click on the method leads to the file, best one first
        app.DoubleClick(SampleData.Updatable);
        app.Press(app.Dialog($"How do you want to update {SampleData.Updatable}?"), "zip install");
        AutomationElement which = app.Dialog("Which file?");
        app.Shot("which-file");
        IReadOnlyList<string> choices = AppWindow.Buttons(which);
        True(choices.SequenceEqual([SampleData.WindowsFile + "  (suggested)", SampleData.OtherFile, "Cancel"]), $"\"Which file?\" has the buttons {string.Join(" | ", choices)}");
        app.Answer(which, "Cancel");
        app.WaitUntilReady();
        True(app.Log.Any(l => l.Contains("Cancelled.", StringComparison.Ordinal)), "the log doesn't say Cancelled.");
        Row(app, SampleData.Updatable, "UPDATE");
    }

    /// <summary>The second click lands where "Which file?" opens; it must not pick a file.</summary>
    private static void DoubleClickAChoice(AppWindow app, SampleData data)
    {
        app.DoubleClick(SampleData.Updatable);
        app.DoubleClick(app.Dialog($"How do you want to update {SampleData.Updatable}?"), "zip install");
        Thread.Sleep(1000); // time for a wrong second click to be handled
        AutomationElement which = app.Dialog("Which file?");
        app.Shot();
        True(!app.Log.Any(l => l.Contains("Downloading", StringComparison.Ordinal)), "the double-click picked a file");
        app.Answer(which, "Cancel");
        app.WaitUntilReady();
    }

    private static void WhatsNew(AppWindow app, SampleData data)
    {
        app.Select(SampleData.Updatable);
        app.Click("BtnNotes");
        app.Dialog("you have v1.0.0");
        app.Shot();
        Native.PressEscape();
        app.WaitForNoDialog();
    }

    private static void AddAppCancel(AppWindow app, SampleData data)
    {
        app.Click("BtnAdd");
        AutomationElement add = app.Dialog("URL");
        app.Shot();
        app.Answer(add, "Cancel");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
        True(data.ListUnchanged, "cancelling Add app changed wintainium-apps.json");
    }

    private static void RightClickMenu(AppWindow app, SampleData data)
    {
        app.Select(SampleData.Updatable);
        IReadOnlyDictionary<string, AutomationElement> menu = app.RightClick(SampleData.UpToDate);
        app.Shot();
        True(app.IsSelected(SampleData.UpToDate), "right-click did not select the app under the mouse");
        foreach (string item in new[] { "Update", "What's new", "Launch", "Open release page", "Open folder", "Change exe path...", "Switch to zip install...", "Remove from list..." })
        {
            True(menu.ContainsKey(item), $"the menu has no \"{item}\"; it has: {string.Join(", ", menu.Keys)}");
        }

        AppWindow.Press(menu["Remove from list..."]);
        AutomationElement remove = app.Dialog($"Remove {SampleData.UpToDate} from the list?");
        app.Shot("remove");
        app.Answer(remove, "No");
        app.WaitForNoMenu();
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    private static void Close(AppWindow app, SampleData data)
    {
        app.Shot();
        IReadOnlyList<string> errors = [.. app.Log.Where(l => l.StartsWith("Error", StringComparison.Ordinal))];
        True(errors.Count == 0, $"the log shows: {string.Join(" / ", errors)}");
        int code = app.Close();
        True(code == 0, $"Wintainium exited with code {code}");
        True(data.ListUnchanged, "wintainium-apps.json changed although nothing was");
    }

    private static void Row(AppWindow app, string name, params string[] expected)
    {
        IReadOnlyList<string> texts = app.RowTexts(name);
        foreach (string e in expected)
        {
            True(texts.Contains(e), $"{name}'s row should show \"{e}\"; it shows: {string.Join(" | ", texts)}");
        }
    }

    private static void Contains(string text, string part) => True(text.Contains(part, StringComparison.Ordinal), $"expected \"{part}\" in \"{text}\"");

    private static void True(bool ok, string otherwise)
    {
        if (!ok)
        {
            throw new StepFailedException(otherwise);
        }
    }
}
