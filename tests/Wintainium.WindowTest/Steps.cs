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
        ("double-click confirm", DoubleClickConfirm),
        ("files alike", FilesAlike),
        ("whats new", WhatsNew),
        ("add app cancel", AddAppCancel),
        ("right-click menu", RightClickMenu),
        ("edit app", EditApp),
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

        // a click on a row only selects it; Confirm leads to the file, best one first and selected
        app.DoubleClick(SampleData.Updatable);
        how = app.Dialog($"How do you want to update {SampleData.Updatable}?");
        True(AppWindow.Selected(how) == "zip install", $"the first method should start selected, not \"{AppWindow.Selected(how)}\"");
        AppWindow.DoubleClickRow(how, "release page");
        app.WaitFor("release page to be selected", () => AppWindow.Selected(how) == "release page");
        AppWindow.DoubleClickRow(how, "zip install");
        app.WaitFor("zip install to be selected", () => AppWindow.Selected(how) == "zip install");
        app.Press(how, "Confirm");
        AutomationElement which = app.Dialog("Which file?");
        app.Shot("which-file");
        IReadOnlyList<string> files = AppWindow.Choices(which);
        True(files.SequenceEqual([SampleData.WindowsFile + "  (suggested)", SampleData.OtherFile]), $"\"Which file?\" lists {string.Join(" | ", files)}");
        True(AppWindow.Selected(which) == files[0], "the suggested file is not selected");
        app.Answer(which, "Cancel");
        app.WaitUntilReady();
        True(app.Log.Any(l => l.Contains("Cancelled.", StringComparison.Ordinal)), "the log doesn't say Cancelled.");
        Row(app, SampleData.Updatable, "UPDATE");
    }

    /// <summary>The second click lands on the Confirm of "Which file?"; it must not start the download.</summary>
    private static void DoubleClickConfirm(AppWindow app, SampleData data)
    {
        app.DoubleClick(SampleData.Updatable);
        app.DoubleClick(app.Dialog($"How do you want to update {SampleData.Updatable}?"), "Confirm");
        Thread.Sleep(1000); // time for a wrong second click to be handled
        AutomationElement which = app.Dialog("Which file?");
        app.Shot();
        True(!app.Log.Any(l => l.Contains("Downloading", StringComparison.Ordinal)), "the double-click also confirmed the file");
        app.Answer(which, "Cancel");
        app.WaitUntilReady();
    }

    /// <summary>Files that fit equally well: none is suggested, and Confirm waits for a pick.</summary>
    private static void FilesAlike(AppWindow app, SampleData data)
    {
        app.Select(SampleData.UpToDate);
        app.Click("BtnUpdate");
        app.Press(app.Dialog($"{SampleData.UpToDate} is up to date. Run its update anyway?"), "Yes");
        AutomationElement which = app.Dialog("Which file?");
        app.Shot();
        IReadOnlyList<string> files = AppWindow.Choices(which);
        True(files.SequenceEqual(SampleData.AlikeFiles), $"\"Which file?\" lists {string.Join(" | ", files)}");
        True(AppWindow.Selected(which) is null, $"\"{AppWindow.Selected(which)}\" is selected although the files are alike");
        True(!AppWindow.IsEnabled(which, "Confirm"), "Confirm is on before a file is picked");
        AppWindow.DoubleClickRow(which, files[1]);
        app.WaitFor("Confirm to turn on", () => AppWindow.Selected(which) == files[1] && AppWindow.IsEnabled(which, "Confirm"));
        app.Shot("picked");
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
        foreach (string item in new[] { "Update", "What's new", "Launch", "Open release page", "Open folder", "Edit...", "Change exe path...", "Switch to zip install...", "Remove from list..." })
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

    /// <summary>Cancel changes nothing; Save writes the name, file and methods, and keeps the saved lookup.</summary>
    private static void EditApp(AppWindow app, SampleData data)
    {
        const string renamed = "Paper Plane";
        AutomationElement edit = OpenEdit(app, SampleData.Updatable);
        app.Shot("open");
        AppWindow.Fill(edit, "NameBox", renamed);
        app.Answer(edit, "Cancel");
        app.WaitUntilReady();
        True(data.ListUnchanged, "cancelling Edit changed wintainium-apps.json");

        edit = OpenEdit(app, SampleData.Updatable);
        AppWindow.Fill(edit, "NameBox", SampleData.UpToDate);
        app.Press(edit, "Save");
        app.Dialog($"Another app is already called {SampleData.UpToDate}.");
        app.Shot("name-taken");

        AppWindow.Fill(edit, "NameBox", renamed);
        app.Press(edit, "Choose the file");
        AutomationElement which = app.Dialog("Which file should updates get?");
        app.Shot("which-file");
        AppWindow.Pick(which, SampleData.WindowsFile);
        app.Press(which, "Confirm");
        app.WaitFor("the picked file to show", () => AppWindow.FieldText(edit, "FileBox") == SampleData.WindowsFile);
        AppWindow.Tick(edit, "download");
        app.Press(edit, "Move download up");
        app.Shot("changed");
        app.Answer(edit, "Save");
        app.WaitForApps([renamed, .. SampleData.InListOrder.Skip(1)]);
        app.WaitUntilReady();
        app.Shot("saved");

        // the row still knows its latest release, so nothing had to be looked up again
        Row(app, renamed, "UPDATE", "v1.2.0", "zip install");
        True(data.Saved(renamed)?["asset"]?.GetValue<string>() == @"^app-win-x64\.zip$", "the file was not saved as a pattern");
        string methods = data.Saved(renamed)!["update"]!.ToJsonString();
        True(methods == """["zip","page","download"]""", $"the update methods were saved as {methods}");

        edit = OpenEdit(app, renamed);
        AppWindow.Fill(edit, "NameBox", SampleData.Updatable);
        app.Answer(edit, "Save");
        app.WaitForApps(SampleData.InListOrder);
        app.WaitUntilReady();
        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    private static AutomationElement OpenEdit(AppWindow app, string name)
    {
        AppWindow.Press(app.RightClick(name)["Edit..."]);
        return app.Dialog($"Edit {name}");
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
