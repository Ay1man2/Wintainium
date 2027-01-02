using System.IO;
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
        ("row update button", RowUpdateButton),
        ("update all", UpdateAll),
        ("files alike", FilesAlike),
        ("whats new", WhatsNew),
        ("add app", AddApp),
        ("get apps", GetApps),
        ("scan", Scan),
        ("right-click menu", RightClickMenu),
        ("skip a version", SkipVersion),
        ("pause updates", PauseUpdates),
        ("font choice", FontChoice),
        ("virustotal", VirusTotal),
        ("edit app", EditApp),
        ("single exe", SingleExe),
        ("setup or app", SetupOrApp),
        ("tags", Tags),
        ("menus and log", MenusAndLog),
        ("export and import", ExportAndImport),
        ("switch away", SwitchAway),
        ("sorting", Sorting), // stays sorted, so it goes last
        ("close while updating", CloseWhileUpdating),
        ("close", Close),
    ];

    private static void List(AppWindow app, SampleData data)
    {
        app.WaitForMainWindow();
        app.WaitForApps(SampleData.InListOrder);
        Console.WriteLine($"      list shown {app.SinceStart.TotalSeconds:0.0} s after start");
        app.WaitUntilReady();
        app.Shot();
        Row(app, SampleData.Updatable, "UPDATE", "1.0.0", "1.2.0", "2026-01-15", "zip install");
        Row(app, SampleData.UpToDate, "up to date", "3.1.0", "zip install");
        Row(app, SampleData.Missing, "exe not found");
        Row(app, SampleData.Manual, "can't track");
        Contains(app.TextOf("Summary"), "1 update available  -  1 needs attention  -  5 apps");
        True(System.Text.RegularExpressions.Regex.IsMatch(app.TextOf("VersionText"), @"^v\d+\.\d+\.\d+$"), $"no version under the title: \"{app.TextOf("VersionText")}\"");
        True(!app.Has("LogScroll"), "the log should start folded away");
        app.Toggle("BtnLog"); // the other steps read it
        app.WaitFor("the log to open", () => app.Has("LogScroll"));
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
        app.PickFromMenu(SampleData.UpToDate, "Update");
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

    /// <summary>Only the outdated app has the button; it skips the method question, and a double-click starts once.</summary>
    private static void RowUpdateButton(AppWindow app, SampleData data)
    {
        IReadOnlyList<string> buttons = [.. app.RowButtons().Where(b => b.StartsWith("Update ", StringComparison.Ordinal))];
        True(buttons.SequenceEqual([$"Update {SampleData.Updatable}"]), $"the list has these buttons: {string.Join(" | ", buttons)}");
        app.Select(SampleData.UpToDate);
        app.DoubleClickRowButton($"Update {SampleData.Updatable}");
        AutomationElement which = app.Dialog("Which file?");
        Thread.Sleep(1000); // time for a wrong second click to be handled
        app.Shot();
        True(app.IsSelected(SampleData.Updatable), "the button did not select its row");
        app.Answer(which, "Cancel");
        app.WaitUntilReady();
        True(!app.Has("BtnCancel"), "Cancel is still shown after the update ended");
        Row(app, SampleData.Updatable, "UPDATE");
    }

    private static void UpdateAll(AppWindow app, SampleData data)
    {
        app.Click("BtnAll");
        AutomationElement list = app.Dialog("Which apps do you want to update?");
        app.Shot("ticked");
        IReadOnlyList<(string Name, bool Ticked)> rows = AppWindow.Ticks(list);
        True(rows.SequenceEqual([($"{SampleData.Updatable}  (v1.0.0 to v1.2.0, zip install)", true)]), $"the tick list shows {string.Join(" | ", rows)}");
        app.Press(list, "Deselect all");
        app.WaitFor("the app to be unticked", () => !AppWindow.Ticks(list)[0].Ticked);
        True(!AppWindow.IsEnabled(list, "Confirm"), "Confirm should be off with nothing ticked");
        app.Shot("unticked");
        app.Press(list, "Select all");
        app.WaitFor("Confirm to be on", () => AppWindow.IsEnabled(list, "Confirm"));
        app.Press(list, "Confirm");
        app.Answer(app.Dialog("Which file?"), "Cancel");
        app.WaitUntilReady();
        True(app.Log.Any(l => l.Contains($"Not updated (see above): {SampleData.Updatable}", StringComparison.Ordinal)), "the log has no summary");

        app.Click("BtnAll");
        app.Answer(app.Dialog("Which apps do you want to update?"), "Cancel");
        app.WaitUntilReady();
    }

    /// <summary>Files that fit equally well: none is suggested, and Confirm waits for a pick.</summary>
    private static void FilesAlike(AppWindow app, SampleData data)
    {
        app.PickFromMenu(SampleData.UpToDate, "Update");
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
        app.PickFromMenu(SampleData.Updatable, "What's new");
        app.Dialog("you have v1.0.0");
        app.Shot();
        Native.PressEscape();
        app.WaitForNoDialog();
    }

    /// <summary>Without a network the lookup fails, so this goes through the fields up to Add, then cancels.</summary>
    private static void AddApp(AppWindow app, SampleData data)
    {
        app.Click("BtnAdd");
        AutomationElement add = app.Dialog("Paste or drop a link to an app");
        app.Shot("empty");
        True(!AppWindow.IsOn(add, "Install"), "Install is on before there is a link");
        app.Type(add, "LinkBox", "just words");
        app.Press(add, "Look up");
        app.WaitForText(add, "That doesn't look like a link");

        app.Type(add, "LinkBox", "https://github.com/example/tin-whistle");
        app.Press(add, "Look up");
        app.WaitForText(add, "Could not read the releases");
        True(!AppWindow.IsOn(add, "Install"), "Install is on without a release");
        app.Shot("no-release");
        app.Press(add, "Edit");
        True(app.ValueOf(add, "NameBox") == "tin-whistle", $"the name should be filled in, not \"{app.ValueOf(add, "NameBox")}\"");
        True(app.ValueOf(add, "FolderBox").EndsWith("tin-whistle", StringComparison.Ordinal), $"the folder is \"{app.ValueOf(add, "FolderBox")}\"");
        app.Shot("fields");
        // ticked the way a screen reader does it; the choice after it shows every answer again
        const string Pre = "Include pre-releases and nightlies";
        AppWindow.Tick(add, Pre);
        app.Pick(add, "I already have it");
        app.WaitFor("pre-releases to stay ticked", () => AppWindow.Ticks(add).Any(t => t.Name == Pre && t.Ticked));
        True(!AppWindow.IsOn(add, "Add"), "Add is on before the program is picked");
        app.Type(add, "HaveBox", data.AnyProgram);
        app.WaitFor("Add to be on", () => AppWindow.IsOn(add, "Add"));
        True(app.ValueOf(add, "NameBox") == "tin-whistle", $"a program without a name of its own changed the name to \"{app.ValueOf(add, "NameBox")}\"");
        app.Shot("have-it");
        // Windows' own Notepad: its product name is Windows, its description fits its file name
        app.Type(add, "HaveBox", Path.Combine(Environment.SystemDirectory, "notepad.exe"));
        app.WaitFor("the program's own name", () => app.ValueOf(add, "NameBox") == "Notepad");
        app.Type(add, "NameBox", "My whistle");
        app.Type(add, "HaveBox", data.AnyProgram);
        app.WaitFor("Add to be on again", () => AppWindow.IsOn(add, "Add"));
        True(app.ValueOf(add, "NameBox") == "My whistle", $"a typed name was replaced by \"{app.ValueOf(add, "NameBox")}\"");
        app.Answer(add, "Cancel");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
        True(data.ListUnchanged, "cancelling Add app changed wintainium-apps.json");
    }

    /// <summary>Search, tick, and an install that fails without a network: the row says so and nothing is added.</summary>
    private static void GetApps(AppWindow app, SampleData data)
    {
        const string wanted = "melonDS";
        app.Click("BtnGet");
        AutomationElement get = app.Dialog("Select the apps you want to install");
        app.Shot("open");
        True(AppWindow.Ticks(get).Count > 3 && AppWindow.Ticks(get).All(t => !t.Ticked), "apps should be offered, none ticked");
        True(!AppWindow.IsOn(get, "Install"), "Install is on with nothing ticked");
        AppWindow.Tick(get, "PC gaming pack");
        app.WaitFor("the pack to select its apps", () => AppWindow.IsOn(get, "Install 5 apps"));
        True(AppWindow.Ticks(get).Where(t => t.Ticked).Select(t => t.Name).Order(StringComparer.Ordinal).SequenceEqual(["Heroic Games Launcher", "Moonlight", "PC gaming pack", "Playnite", "Prism Launcher", "Sunshine"]), "the pack should select its apps");
        app.WaitForText(get, "3 apps open their own setup");
        app.Shot("pack");
        AppWindow.Tick(get, "Moonlight");
        app.WaitForText(get, "4 of 5 selected");
        AppWindow.Tick(get, "PC gaming pack");
        app.WaitFor("the pack to let go of its apps", () => AppWindow.Ticks(get).All(t => !t.Ticked) && !AppWindow.IsOn(get, "Install"));
        app.Type(get, "SearchBox", "no such app");
        app.WaitFor("the search to leave nothing", () => !AppTicks(get).Any());
        app.Type(get, "SearchBox", "MELON");
        app.WaitFor("the search to leave one app", () => AppTicks(get).SequenceEqual([wanted]));
        AppWindow.Tick(get, wanted);
        app.WaitFor("Install to be on", () => AppWindow.IsOn(get, "Install"));
        app.Shot("ticked");
        app.Press(get, "Install");
        app.WaitForText(get, "Not installed");
        app.WaitForText(get, "Could not read the releases");
        app.WaitForText(get, "Nothing was installed");
        app.Shot("no-network");
        app.Press(get, "More apps");
        app.WaitFor("Install to be back", () => AppWindow.IsOn(get, "Install"));
        app.Answer(get, "Cancel");
        app.WaitUntilReady();
        True(data.ListUnchanged, "a failed install changed wintainium-apps.json");
    }

    /// <summary>The apps that can be ticked. A search hides the packs, but UI Automation still finds them.</summary>
    private static IEnumerable<string> AppTicks(AutomationElement get) => AppWindow.Ticks(get).Select(t => t.Name).Where(n => !n.EndsWith(" pack", StringComparison.Ordinal));

    /// <summary>The toolbar's Scan opens the scan window; it lists what Windows says is installed, and closing it adds nothing.</summary>
    private static void Scan(AppWindow app, SampleData data)
    {
        app.Click("BtnScan");
        AutomationElement scan = app.Dialog("Find apps you already have");
        app.WaitFor("the scan to finish and list this PC's installed apps", () => AppWindow.HasCantTrack(scan));
        app.Shot("found");
        AppWindow.OpenCantTrack(scan);
        app.WaitFor("a place to paste a link", () => AppWindow.IsShown(scan, "Add link..."));
        app.Shot("cannot track");
        app.Answer(scan, "Close");
        app.WaitUntilReady();
        True(data.ListUnchanged, "closing Scan changed wintainium-apps.json");
    }

    private static void RightClickMenu(AppWindow app, SampleData data)
    {
        app.Select(SampleData.Updatable);
        IReadOnlyDictionary<string, AutomationElement> menu = app.RightClick(SampleData.UpToDate);
        app.Shot();
        True(app.IsSelected(SampleData.UpToDate), "right-click did not select the app under the mouse");
        foreach (string item in new[] { "Update", "Pause updates", "Undo last update...", "What's new", "Launch", "Open release page", "Open folder", "Edit...", "Remove from list..." })
        {
            True(menu.ContainsKey(item), $"the menu has no \"{item}\"; it has: {string.Join(", ", menu.Keys)}");
        }

        True(!menu.ContainsKey("Change exe path...") && !menu.ContainsKey("Switch to zip install..."), "the menu still has what moved to Edit");
        True(!menu.TryGetValue("Skip this version", out AutomationElement? skip) || skip.Current.IsOffscreen, "an app without an update has \"Skip this version\"");
        True(!menu["Undo last update..."].Current.IsEnabled, "\"Undo last update...\" is on without an update to undo");

        AppWindow.Press(menu["Remove from list..."]);
        AutomationElement remove = app.Dialog($"Remove {SampleData.UpToDate} from the list?");
        app.Shot("remove");
        app.Answer(remove, "No");
        app.WaitForNoMenu();
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>A skipped version is no update any more; Stop skipping brings it back.</summary>
    private static void SkipVersion(AppWindow app, SampleData data)
    {
        AppWindow.Press(app.RightClick(SampleData.Updatable)["Skip this version"]);
        app.WaitForNoMenu();
        app.WaitFor("the row to say skipped", () => app.RowTexts(SampleData.Updatable).Contains("skipped"));
        app.WaitUntilReady();
        app.Shot("skipped");
        True((string?)data.Saved(SampleData.Updatable)!["skipTag"] == "v1.2.0", "the skipped version is not saved");
        Contains(app.TextOf("Summary"), "1 skipped");

        AppWindow.Press(app.RightClick(SampleData.Updatable)["Stop skipping"]);
        app.WaitForNoMenu();
        app.WaitFor("the row to say UPDATE again", () => app.RowTexts(SampleData.Updatable).Contains("UPDATE"));
        app.WaitUntilReady();
        True(!data.Saved(SampleData.Updatable)!.ContainsKey("skipTag"), "the skipped version is still saved");
        data.RestoreList();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>A paused app is no update any more; Resume updates brings it back.</summary>
    private static void PauseUpdates(AppWindow app, SampleData data)
    {
        AppWindow.Press(app.RightClick(SampleData.Updatable)["Pause updates"]);
        app.WaitForNoMenu();
        app.WaitFor("the row to say paused", () => app.RowTexts(SampleData.Updatable).Contains("paused"));
        app.WaitUntilReady();
        app.Shot("paused");
        True((bool?)data.Saved(SampleData.Updatable)!["paused"] == true, "the pause is not saved");
        Contains(app.TextOf("Summary"), "1 paused");

        AppWindow.Press(app.RightClick(SampleData.Updatable)["Resume updates"]);
        app.WaitForNoMenu();
        app.WaitFor("the row to say UPDATE again", () => app.RowTexts(SampleData.Updatable).Contains("UPDATE"));
        app.WaitUntilReady();
        True(!data.Saved(SampleData.Updatable)!.ContainsKey("paused"), "the pause is still saved");
        data.RestoreList();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>Setup's first step: a click on a font saves it, without Finish.</summary>
    private static void FontChoice(AppWindow app, SampleData data)
    {
        AppWindow.Press(app.MoreMenu()["Setup"]);
        AutomationElement setup = app.Dialog("Welcome to Wintainium");
        True(app.IsPicked(setup, "Montserrat"), "Montserrat should be picked at first");
        app.Pick(setup, "Segoe UI");
        app.WaitFor("Segoe UI to be saved", () => data.SavedFont == "Segoe UI");
        app.Shot("segoe");
        app.Pick(setup, "Montserrat");
        app.WaitFor("Montserrat to be saved", () => data.SavedFont == "Montserrat");
        app.Shot("montserrat");
        app.Answer(setup, "Cancel");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>Check without a key offers one; Setup opens on the keys, and a key that can't be tried isn't saved.</summary>
    private static void VirusTotal(AppWindow app, SampleData data)
    {
        string check = $"Check {SampleData.Updatable} on VirusTotal";
        True(app.RowButtons().Where(b => b.EndsWith(" on VirusTotal", StringComparison.Ordinal)).SequenceEqual([check]), "only a file with a SHA-256 can be checked");
        app.PressRowButton(check);
        AutomationElement box = app.Dialog("To see the score here in the main window");
        app.Shot("no-key");
        app.Press(box, "Add a key");
        AutomationElement keys = app.Dialog("Free keys (both optional)");
        True(AppWindow.IsShown(keys, "Done") && !AppWindow.IsShown(keys, "Back"), "only the step with the keys should open");
        app.Type(keys, "KeyBox", new string('0', 64));
        app.Press(keys, "Check and save the VirusTotal key");
        app.WaitForText(keys, "Could not reach VirusTotal");
        app.Shot("key");
        app.Answer(keys, "Cancel");
        True(!File.Exists(Path.Combine(data.Folder, "wintainium-virustotal.xml")), "a key that wasn't accepted was saved");
        True(app.RowButtons().Contains(check), "Check should still be there");
        app.WaitUntilReady();
    }

    /// <summary>Cancel changes nothing; Save writes the name, file and methods, and keeps the saved lookup.</summary>
    private static void EditApp(AppWindow app, SampleData data)
    {
        const string renamed = "Paper Plane";
        AutomationElement edit = OpenEdit(app, SampleData.Updatable);
        app.Shot("open");
        app.Type(edit, "NameBox", renamed);
        app.Answer(edit, "Cancel");
        app.WaitUntilReady();
        True(data.ListUnchanged, "cancelling Edit changed wintainium-apps.json");

        edit = OpenEdit(app, SampleData.Updatable);
        app.Type(edit, "NameBox", SampleData.UpToDate);
        app.Press(edit, "Save");
        app.Dialog($"Another app is already called {SampleData.UpToDate}.");
        app.Shot("name-taken");

        app.Type(edit, "NameBox", renamed);
        app.Press(edit, "Choose the file");
        AutomationElement which = app.Dialog("Which file should updates get?");
        app.Shot("which-file");
        AppWindow.PickRow(which, SampleData.WindowsFile);
        app.Press(which, "Confirm");
        app.WaitFor("the picked file to show", () => app.ValueOf(edit, "FileBox") == SampleData.WindowsFile);
        True(!AppWindow.IsShown(edit, "Choose what else to offer"), "the extra options should start hidden");
        app.Press(edit, "More options");
        app.WaitFor("the extra options", () => AppWindow.IsShown(edit, "Choose what else to offer"));
        app.Press(edit, "Choose what else to offer");
        AutomationElement also = app.Dialog("Which other ways should be offered?");
        AppWindow.Tick(also, "download");
        app.Shot("also-offer");
        app.Press(also, "Confirm");
        app.WaitFor("the other ways to show", () => app.ValueOf(edit, "AlsoBox") == "release page, download");
        app.Pick(edit, "release page");
        app.WaitFor("the first way to move behind", () => app.ValueOf(edit, "AlsoBox") == "zip install, download");
        app.Pick(edit, "zip install");
        app.Shot("changed");
        app.Answer(edit, "Save");
        app.WaitForApps([renamed, .. SampleData.InListOrder.Skip(1)]);
        app.WaitUntilReady();
        app.Shot("saved");

        // the row still knows its latest release, so nothing had to be looked up again
        Row(app, renamed, "UPDATE", "1.2.0", "zip install");
        True(data.Saved(renamed)?["asset"]?.GetValue<string>() == @"^app-win-x64\.zip$", "the file was not saved as a pattern");
        string methods = data.Saved(renamed)!["update"]!.ToJsonString();
        True(methods == """["zip","page","download"]""", $"the update methods were saved as {methods}");

        edit = OpenEdit(app, renamed);
        app.Type(edit, "NameBox", SampleData.Updatable);
        app.Answer(edit, "Save");
        app.WaitForApps(SampleData.InListOrder);
        app.WaitUntilReady();
        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>A release's .exe that is called differently from the program could be its setup: that is asked, and Cancel changes nothing.</summary>
    private static void SetupOrApp(AppWindow app, SampleData data)
    {
        data.AddSingleExe("whistle.exe");
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps([SampleData.Updatable, SampleData.Single, .. SampleData.InListOrder.Skip(1)]);
        string before = data.Saved(SampleData.Single)!.ToJsonString();
        app.PickFromMenu(SampleData.Single, "Update");
        AutomationElement how = app.Dialog($"How do you want to update {SampleData.Single}?");
        True(AppWindow.Selected(how) == "download", $"the first way should be download, not \"{AppWindow.Selected(how)}\"");
        app.Press(how, "Confirm");
        AutomationElement setup = app.Dialog("Is this file a setup?");
        True(app.IsPicked(setup, "Yes, it's a setup"), "Yes should be selected at first");
        app.Shot("asked");
        app.Pick(setup, "No, it's the app itself");
        app.WaitFor("No to be selected", () => app.IsPicked(setup, "No, it's the app itself"));
        app.Answer(setup, "Cancel");
        app.WaitUntilReady();
        True(data.Saved(SampleData.Single)!.ToJsonString() == before, "cancelling the question changed the app");
        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>The first update of a single .exe asks for its name; Cancel changes nothing. Edit has the same choice.</summary>
    private static void SingleExe(AppWindow app, SampleData data)
    {
        data.AddSingleExe();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps([SampleData.Updatable, SampleData.Single, .. SampleData.InListOrder.Skip(1)]);
        string before = data.Saved(SampleData.Single)!.ToJsonString();
        app.PickFromMenu(SampleData.Single, "Update");
        AutomationElement how = app.Dialog($"How do you want to update {SampleData.Single}?");
        True(AppWindow.Selected(how) == "replace file", $"the first way should be replace file, not \"{AppWindow.Selected(how)}\"");
        app.Press(how, "Confirm");
        AutomationElement name = app.Dialog("What should the file be called after an update?");
        app.WaitForText(name, $"It stays {SampleData.SingleFile}.");
        app.WaitForText(name, "For example tin-whistle-1.3.exe.");
        app.Shot("first-update");
        app.Pick(name, "Use the new version's name");
        app.Shot("new-name");
        app.Answer(name, "Cancel");
        app.WaitUntilReady();
        True(data.Saved(SampleData.Single)!.ToJsonString() == before, "cancelling the first update changed the app");

        const string Rename = "Rename the file with each new version";
        AutomationElement edit = OpenEdit(app, SampleData.Single);
        True(app.IsPicked(edit, "replace file"), "Edit should show what an update will do");
        app.Pick(edit, "download");
        app.WaitFor("the rename tick to go", () => !AppWindow.HasTick(edit, Rename));
        app.Pick(edit, "replace file");
        app.WaitFor("the rename tick", () => AppWindow.HasTick(edit, Rename));
        AppWindow.Tick(edit, Rename);
        app.WaitFor("the rename tick to be on", () => AppWindow.Ticks(edit).Any(t => t.Name == Rename && t.Ticked));
        app.Shot("edit");
        app.Answer(edit, "Save");
        app.WaitUntilReady();
        System.Text.Json.Nodes.JsonObject saved = data.Saved(SampleData.Single)!;
        True(saved["renameFile"]?.GetValue<bool>() == true && saved["update"]!.ToJsonString() == """["replace","page"]""", $"Edit saved {saved.ToJsonString()}");
        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>A tag made in Edit shows in the row and under the Tags button; tags filter, a double-click on one never updates, and colors are saved.</summary>
    private static void Tags(AppWindow app, SampleData data)
    {
        const string tag = "Night Shift";
        AutomationElement tags = app.OpenTags();
        app.Shot("open");
        IReadOnlyList<string> filters = AppWindow.TagFilters(tags);
        True(filters.SequenceEqual(["Filter by GitHub", "Filter by Manual"]), $"the tags to pick are {string.Join(" | ", filters)}");
        AppWindow.ToggleTag(tags, "Manual");
        app.WaitForApps(SampleData.Manual);
        AppWindow.ToggleTag(tags, "GitHub"); // an app has one source, so this takes its place
        app.WaitForApps(SampleData.Updatable, SampleData.Missing, SampleData.AlsoUpToDate, SampleData.UpToDate);
        app.Shot("picked");
        app.ClearTags(tags);
        app.WaitForApps(SampleData.InListOrder);

        foreach (string name in new[] { SampleData.Updatable, SampleData.UpToDate })
        {
            AutomationElement edit = OpenEdit(app, name);
            True(AppWindow.Texts(edit).Contains("GitHub"), "Edit doesn't show the source tag");
            app.Type(edit, "NewBox", name == SampleData.Updatable ? tag : "night  shift");
            app.Press(edit, "Add tag");
            app.Shot("edit");
            app.Answer(edit, "Save");
            app.WaitUntilReady();
            True(data.Saved(name)!["tags"]?.ToJsonString() == $"[\"{tag}\"]", $"{name}'s tags were saved as {data.Saved(name)!["tags"]?.ToJsonString()}");
        }

        Row(app, SampleData.UpToDate, "GitHub", tag);
        app.DoubleClickRowButton(tag);
        Thread.Sleep(1000); // time for a wrong second click to be handled
        app.WaitForNoDialog();
        app.WaitForApps(SampleData.Updatable, SampleData.UpToDate);
        app.Shot("filtered");
        app.DropTag(tag);
        app.WaitForApps(SampleData.InListOrder);

        foreach (string t in new[] { tag, "GitHub" })
        {
            if (t == tag)
            {
                AppWindow.Press(app.RightClickRowButton(t)[$"Change color of {t}..."]);
            }
            else
            {
                tags = app.OpenTags();
                app.Press(tags, "Manage tags");
                AutomationElement manage = app.Dialog("Which tag do you want to change?");
                app.Pick(manage, t);
                app.Shot("manage");
                True(!AppWindow.IsOn(manage, "Delete tag"), "a source tag can be deleted");
                app.Press(manage, "Change color");
            }

            AutomationElement color = app.Dialog($"Which color for {t}?");
            app.Pick(color, "Green");
            app.Shot("color");
            app.Press(color, "Confirm");
            app.WaitFor("the colors to close", () => !app.IsOpen($"Which color for {t}?"));
            app.WaitForNoMenu();
        }

        app.WaitForApps(SampleData.InListOrder); // nothing in Manage tags filters
        app.Answer(app.Dialog("Which tag do you want to change?"), "Close");

        True(data.SavedColors == """{"Night Shift":"green"} {"GitHub":"green"}""", $"the colors were saved as {data.SavedColors}");
        app.Shot("green");

        // no app has it any more: it stays to pick from until it is deleted
        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        tags = app.OpenTags();
        True(AppWindow.TagFilters(tags).Contains("Filter by " + tag), $"the unused tag is gone: {string.Join(" | ", AppWindow.TagFilters(tags))}");
        app.Shot("unused");
        app.Press(tags, "Manage tags");
        AutomationElement tagWindow = app.Dialog("Which tag do you want to change?");
        app.Pick(tagWindow, tag);
        app.Toggle(tagWindow, "Add tag"); // shows the row to type in
        app.Type(tagWindow, "NewBox", "Left out");
        app.Toggle(tagWindow, "Add tag"); // puts it away with what was typed
        app.Toggle(tagWindow, "Add tag");
        True(app.IsToggledOn(tagWindow, "Add tag"), "Add tag isn't on while its box is shown");
        True(app.ValueOf(tagWindow, "NewBox").Length == 0, "the typed name is still in the box");
        app.Type(tagWindow, "NewBox", "Arcade");
        app.Press(tagWindow, "Add");
        app.WaitFor("the new tag to be selected", () => app.IsPicked(tagWindow, "Arcade"));
        True(!app.IsToggledOn(tagWindow, "Add tag"), "Add tag is still on after adding");
        app.Shot("new");
        app.Pick(tagWindow, tag);
        app.Press(tagWindow, "Delete tag");
        AutomationElement delete = app.Dialog($"Delete the tag \"{tag}\"?");
        app.Shot("delete");
        app.Press(delete, "Yes");
        app.WaitFor("the question to close", () => !app.IsOpen($"Delete the tag \"{tag}\"?"));
        app.WaitUntilReady();
        app.Answer(app.Dialog("Which tag do you want to change?"), "Close");
        True(data.SavedColors.Trim() == """{"GitHub":"green"}""", $"after deleting, the colors are {data.SavedColors}");
        IReadOnlyList<string> left = AppWindow.TagFilters(app.OpenTags());
        True(!left.Contains("Filter by " + tag), "the deleted tag is still there");
        True(!left.Contains("Filter by Left out"), "the name typed before Add tag was turned off was added");
        True(left.Contains("Filter by Arcade"), $"the new tag isn't there: {string.Join(" | ", left)}");
        Native.PressEscape();
        app.WaitFor("the list of tags to close", () => !app.TagsAreOpen);
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps(SampleData.InListOrder);
    }

    /// <summary>Open lists and menus are drawn above every program, so they close when another one is active.</summary>
    private static void SwitchAway(AppWindow app, SampleData data)
    {
        app.SwitchAway("the list of tags", () => app.OpenTags(), () => app.TagsAreOpen);
        app.SwitchAway("the More menu", () => app.MoreMenu(), () => app.MenuIsOpen);
        app.SwitchAway("a row's menu", () => app.RowMenu(SampleData.UpToDate), () => app.MenuIsOpen);
    }

    private static void Sorting(AppWindow app, SampleData data)
    {
        string[] sorted = [.. SampleData.InListOrder.Order(StringComparer.CurrentCultureIgnoreCase)];
        True(!sorted.Reverse().SequenceEqual(SampleData.InListOrder), "the list looks the same sorted and unsorted, so this step shows nothing");
        app.SortBy("App");
        app.WaitForApps(sorted);
        app.SortBy("App");
        app.WaitForApps([.. sorted.Reverse()]);

        // a refresh and a saved edit put new rows in the list
        app.Click("BtnRefresh");
        app.WaitUntilReady();
        app.WaitForApps([.. sorted.Reverse()]);
        AutomationElement edit = OpenEdit(app, SampleData.Updatable);
        app.Type(edit, "NewBox", "Sorted");
        app.Press(edit, "Add tag");
        app.Answer(edit, "Save");
        app.WaitUntilReady();
        app.WaitForApps([.. sorted.Reverse()]);
        app.Shot("after-edit");
        data.RestoreList();
        app.SortBy("App");
        app.WaitForApps(sorted);
    }

    private static AutomationElement OpenEdit(AppWindow app, string name)
    {
        AppWindow.Press(app.RightClick(name)["Edit..."]);
        return app.Dialog($"Edit {name}");
    }

    /// <summary>The menus of a row's button and of the toolbar, and a log that opens by itself on an error.</summary>
    private static void MenusAndLog(AppWindow app, SampleData data)
    {
        app.Toggle("BtnLog");
        app.WaitFor("the log to fold away", () => !app.Has("LogScroll"));
        app.Shot("folded");

        IReadOnlyDictionary<string, AutomationElement> more = app.MoreMenu();
        app.Shot("more");
        True(more.Keys.SequenceEqual(["Re-check all", "Export app list...", "Import app list...", "Setup"]), $"More has: {string.Join(", ", more.Keys)}");
        Native.PressEscape();
        app.WaitForNoMenu();

        app.Select(SampleData.Updatable);
        IReadOnlyDictionary<string, AutomationElement> row = app.RowMenu(SampleData.Missing);
        app.Shot("row-button");
        True(app.IsSelected(SampleData.Missing), "the button did not select its row");
        AppWindow.Press(row["Launch"]);
        app.WaitForNoMenu();
        app.WaitFor("the log to open by itself", () => app.Has("LogScroll"));
        True(app.Log.Any(l => l.Contains("Not found:", StringComparison.Ordinal)), "the log doesn't say what is missing");
        app.Shot("opened");

        app.Toggle("BtnLog");
        app.WaitFor("the newest log line to show below the list", () => app.Has("LastLine") && app.TextOf("LastLine").StartsWith("Not found:", StringComparison.Ordinal));
        app.Toggle("BtnLog");
        app.WaitFor("the log to open again", () => app.Has("LogScroll"));
    }

    /// <summary>
    /// The exported file is confirmed at the top right. Importing asks what to add, then what to install, and
    /// leaves the apps in the list alone.
    /// </summary>
    private static void ExportAndImport(AppWindow app, SampleData data)
    {
        string file = Path.Combine(data.Folder, "my apps.json");
        AppWindow.Press(app.MoreMenu()["Export app list..."]);
        app.PickFile("Export your app list", file);
        app.WaitFor("the message about the export", () => app.Has("Toast"));
        app.Shot("exported");
        True(app.TextOf("ToastFile") == "my apps.json" && app.TextOf("ToastFolder") == data.Folder, "the message doesn't say where the file is");
        True(File.Exists(file), "nothing was exported");
        app.WaitFor("the message to go away by itself", () => !app.Has("Toast"));

        const string added = "Silver Thimble";
        SampleData.AddToExport(file, added);
        AppWindow.Press(app.MoreMenu()["Import app list..."]);
        app.PickFile("Import an app list", file);
        AutomationElement first = app.Dialog("Which apps do you want to add to your list?");
        app.Shot("step-1");
        app.WaitForText(first, "Step 1 of 2");
        app.WaitForText(first, "Already in your list (5)");
        True(AppWindow.Ticks(first).SequenceEqual([(added, true)]), "only the new app should be offered, selected");
        app.Press(first, "Add to list (1)");
        AutomationElement second = app.Dialog("Which apps do you want to install now?");
        app.Shot("step-2");
        app.WaitForText(second, "Step 2 of 2");
        True(AppWindow.Ticks(second).SequenceEqual([(added, true)]), "the app that isn't on this PC should be offered, selected");
        app.Answer(second, "Not now");
        app.WaitFor("the new app to be in the list", () => app.Apps.Count == 6 && app.Apps.Contains(added));
        app.WaitUntilReady();
        True(data.Saved(added) is not null, "the new app is not saved");

        data.RestoreList();
        app.Click("BtnRefresh");
        app.WaitForApps(SampleData.InListOrder);
        app.WaitUntilReady();
    }

    /// <summary>During a download, closing asks first, and No keeps it going.</summary>
    private static void CloseWhileUpdating(AppWindow app, SampleData data)
    {
        app.MakeNetworkHang();
        app.PickFromMenu(SampleData.Updatable, "Update");
        app.Press(app.Dialog($"How do you want to update {SampleData.Updatable}?"), "Confirm");
        app.Answer(app.Dialog("Which file?"), "Confirm");
        app.WaitFor("the download to start", () => app.Has("BtnCancel"));
        app.AskToClose();
        AutomationElement question = app.Dialog("Wintainium is still working");
        app.Shot();
        app.Answer(question, "No");
        True(app.Has("BtnCancel"), "the download stopped although closing was answered with No");
        app.Click("BtnCancel");
        app.WaitUntilReady();
        Row(app, SampleData.Updatable, "UPDATE");
    }

    /// <summary>Closes during a check for updates, which needs no question. A missing program is already shown as missing then.</summary>
    private static void Close(AppWindow app, SampleData data)
    {
        app.Shot();
        IReadOnlyList<string> errors = [.. app.Log.Where(l => l.StartsWith("Error", StringComparison.Ordinal))];
        True(errors.Count == 0, $"the log shows: {string.Join(" / ", errors)}");
        AppWindow.Press(app.MoreMenu()["Re-check all"]);
        app.WaitForNoMenu();
        app.WaitFor("the check to start", () => app.RowTexts(SampleData.Missing).Contains("exe not found ..."));
        app.Shot("checking");
        int code = app.Close();
        True(code == 0, $"Wintainium exited with code {code}");
        True(data.TempFiles.Count == 0, $"the data folder still has: {string.Join(", ", data.TempFiles)}");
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
