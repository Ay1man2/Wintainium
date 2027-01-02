using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Windows.Automation;

namespace Wintainium.WindowTest;

/// <summary>A step didn't find what it expected.</summary>
internal sealed class StepFailedException(string message) : Exception(message);

/// <summary>
/// The running app, as a user sees it. Toolbar buttons and fields are found by their x:Name;
/// dialog buttons and menu items by their text. Everything waits up to <see cref="Patience"/>.
/// </summary>
internal sealed class AppWindow : IDisposable
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(30);

    private readonly Process process;
    private readonly TcpListener proxy = new(IPAddress.Loopback, 0);
    private readonly Stopwatch sinceStart = Stopwatch.StartNew();
    private IntPtr main;
    private System.Windows.Point clicked;

    public AppWindow(string exe, string dataFolder)
    {
        var start = new ProcessStartInfo(exe) { UseShellExecute = false };
        start.ArgumentList.Add("--data");
        start.ArgumentList.Add(dataFolder);

        // Nothing may reach the network: no token, and a proxy that isn't there. A lookup that
        // tries anyway shows up in the list as a failed one.
        foreach (string token in new[] { "GITHUB_TOKEN", "GH_TOKEN" })
        {
            start.Environment.Remove(token);
        }

        proxy.Start();
        var address = (IPEndPoint)proxy.LocalEndpoint; // a free port, where nothing answers from here on
        proxy.Stop();
        foreach (string name in new[] { "HTTP_PROXY", "HTTPS_PROXY", "ALL_PROXY" })
        {
            start.Environment[name] = $"http://{address}";
        }

        start.Environment.Remove("NO_PROXY");
        process = Process.Start(start) ?? throw new StepFailedException($"{exe} did not start");
    }

    /// <summary>From here on every request waits for an answer that never comes, as on a very slow network.</summary>
    public void MakeNetworkHang() => proxy.Start();

    /// <summary>Takes a screenshot named after the current step; false when it is blank.</summary>
    public Func<string, bool> OnShot { get; set; } = _ => true;

    public TimeSpan SinceStart => sinceStart.Elapsed;

    /// <summary>The log pane's lines. Only while the log is open.</summary>
    public IReadOnlyList<string> Log => Texts(ById("LogScroll"));

    /// <summary>The app names in the list, top to bottom.</summary>
    public IReadOnlyList<string> Apps => [.. Rows().Select(NameIn).OfType<string>()];

    public void Shot(string part = "")
    {
        if (!OnShot(part))
        {
            throw new StepFailedException("the screenshot is blank");
        }
    }

    /// <summary>Waits for the main window, makes it fill the screen and keeps it on top.</summary>
    public void WaitForMainWindow()
    {
        main = Wait("the main window", () => Native.VisibleWindows(process.Id)
            .FirstOrDefault(w => w.Title.StartsWith("Wintainium", StringComparison.Ordinal)).Handle);
        Native.KeepOnTop(main);
        ((WindowPattern)Main.GetCurrentPattern(WindowPattern.Pattern)).SetWindowVisualState(WindowVisualState.Maximized);
    }

    /// <summary>Waits until nothing is running: the status bar says Ready and the buttons are back.</summary>
    public void WaitUntilReady() => WaitFor("the window to be ready", () => TextOf("StatusText") == "Ready" && ById("BtnRefresh").Current.IsEnabled);

    public void WaitForApps(params string[] expected) =>
        WaitFor($"the list to show [{string.Join(", ", expected)}]", () => Apps.SequenceEqual(expected), () => $"it shows [{string.Join(", ", Apps)}]");

    public string TextOf(string id) => ById(id).Current.Name;

    /// <summary>All texts in an app's row: name, status, versions, date, update method.</summary>
    public IReadOnlyList<string> RowTexts(string appName) => Texts(Row(appName));

    public void Select(string appName) => ((SelectionItemPattern)Row(appName).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

    public bool IsSelected(string appName) => ((SelectionItemPattern)Row(appName).GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected;

    public void DoubleClick(string appName) => Native.DoubleClick(NameOf(appName));

    /// <summary>Clicks a column's header.</summary>
    public void SortBy(string header) => Press(All(Main, ControlType.HeaderItem).First(h => h.Current.Name == header));

    /// <summary>Presses a button of the main window by its x:Name.</summary>
    public void Click(string id) => Press(ById(id));

    public void Type(string id, string text) => ((ValuePattern)ById(id).GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    public void Toggle(string id) => ((TogglePattern)ById(id).GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    /// <summary>Opens the list under the Tags button.</summary>
    public AutomationElement OpenTags()
    {
        Click("BtnTags");
        return Wait("the list of tags", () => OtherWindows(titled: false).FirstOrDefault(w => TagButtons(w).Any()));
    }

    /// <summary>The tags in that list, by their names for screen readers.</summary>
    public static IReadOnlyList<string> TagFilters(AutomationElement tags) => [.. TagButtons(tags).Select(b => b.Current.Name)];

    /// <summary>Picks a tag in that list, or lets go of it.</summary>
    public static void ToggleTag(AutomationElement tags, string tag) =>
        ((TogglePattern)TagButtons(tags).First(b => b.Current.Name == "Filter by " + tag).GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    /// <summary>Lets go of every tag, which closes the list.</summary>
    public void ClearTags(AutomationElement tags)
    {
        Press(tags, "Clear filter");
        WaitFor("the list of tags to close", () => !TagsAreOpen);
    }

    /// <summary>Opens something, makes another program's window the active one, and comes back.</summary>
    public void SwitchAway(string what, Action open, Func<bool> isOpen)
    {
        using var other = new System.Windows.Forms.Form { Text = "Another program", Width = 300, Height = 200 };
        WaitFor("Wintainium to be the active window", () => Native.Activate(main));
        open();
        if (!Native.IsActive(main) || !isOpen())
        {
            throw new StepFailedException($"{what} is not open in the active window");
        }

        other.Show();
        WaitFor("the other program to be the active window", () => Native.Activate(other.Handle));
        WaitFor($"{what} to close when another program is active", () => !isOpen());
        other.Close();
        WaitFor("Wintainium to be the active window again", () => Native.Activate(main));
    }

    public bool TagsAreOpen => OtherWindows(titled: false).Any(w => TagButtons(w).Any());

    public bool MenuIsOpen => OtherWindows(titled: false).Any(w => All(w, ControlType.MenuItem).Any());

    /// <summary>Lets go of a picked tag with its button next to the Tags button.</summary>
    public void DropTag(string tag) => Press(Main, "Stop filtering by " + tag);

    private static IEnumerable<AutomationElement> TagButtons(AutomationElement tags) =>
        All(tags, ControlType.Button).Where(b => b.Current.Name.StartsWith("Filter by ", StringComparison.Ordinal));

    /// <summary>Right-clicks a button in a row and returns the menu's items by text.</summary>
    public IReadOnlyDictionary<string, AutomationElement> RightClickRowButton(string name)
    {
        Native.RightClick(Middle(RowButtonElements().First(b => b.Current.Name == name)));
        return OpenMenu("Remove from list...");
    }

    /// <summary>Waits for a dialog that has this text and is drawn on screen.</summary>
    public AutomationElement Dialog(string text)
    {
        AutomationElement d = Wait($"a dialog that says \"{text}\"", () => OtherWindows(titled: true)
            .FirstOrDefault(w => Texts(w).Any(t => t.Contains(text, StringComparison.Ordinal))));
        WaitFor($"the dialog that says \"{text}\" to be drawn", () => Native.IsPainted(d.Current.BoundingRectangle));
        return d;
    }

    /// <summary>Answers Windows' own Open or Save window: types the file's path and presses its main button.</summary>
    public void PickFile(string title, string file)
    {
        AutomationElement picker = Wait($"Windows' \"{title}\" window", () => Native.VisibleWindows(process.Id)
            .Where(w => w.Title == title).Select(w => AutomationElement.FromHandle(w.Handle)).FirstOrDefault());

        // the name box is 1001 when saving and 1148 when opening; the main button is 1 in both
        AutomationElement name = Wait("the file name box", () => All(picker, ControlType.Edit)
            .FirstOrDefault(e => e.Current.AutomationId is "1001" or "1148" && e.Current.IsEnabled));
        var box = (ValuePattern)name.GetCurrentPattern(ValuePattern.Pattern);

        // real keys: the window ignores a value that is only set, and keeps the name it suggested
        name.SetFocus();
        WaitFor("the file name box to have the keyboard", () => name.Current.HasKeyboardFocus);
        Native.TypeOver(file);
        WaitFor("the path to be typed", () => box.Current.Value == file, () => $"the box says \"{box.Current.Value}\"");
        Press(Wait("the main button", () => picker.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.AutomationIdProperty, "1"))));
        WaitFor($"Windows' \"{title}\" window to close", () => !Native.VisibleWindows(process.Id).Any(w => w.Title == title));
    }

    /// <summary>True while a dialog that has this text is there.</summary>
    public bool IsOpen(string text) => OtherWindows(titled: true).Any(w => Texts(w).Any(t => t.Contains(text, StringComparison.Ordinal)));

    /// <summary>Presses a dialog's button by its text and waits until every dialog is gone.</summary>
    public void Answer(AutomationElement dialog, string button)
    {
        Press(dialog, button);
        WaitForNoDialog();
    }

    /// <summary>Presses a dialog's button by its text, when another dialog may follow.</summary>
    public void Press(AutomationElement dialog, string button) =>
        Press(Wait($"the {button} button", () => All(dialog, ControlType.Button).FirstOrDefault(b => b.Current.Name == button)));

    /// <summary>Turns a dialog's button that stays on, on or off.</summary>
    public void Toggle(AutomationElement dialog, string button) => ToggleButton(dialog, button).Toggle();

    public bool IsToggledOn(AutomationElement dialog, string button) => ToggleButton(dialog, button).Current.ToggleState == ToggleState.On;

    private TogglePattern ToggleButton(AutomationElement dialog, string button) =>
        (TogglePattern)Wait($"the {button} button", () => All(dialog, ControlType.Button).FirstOrDefault(b => b.Current.Name == button)).GetCurrentPattern(TogglePattern.Pattern);

    /// <summary>Fills in a dialog's text box by its x:Name.</summary>
    public void Type(AutomationElement dialog, string id, string text) =>
        ((ValuePattern)Wait($"the {id} box", () => Part(dialog, id)).GetCurrentPattern(ValuePattern.Pattern)).SetValue(text);

    /// <summary>What a dialog's text box holds, by its x:Name.</summary>
    public string ValueOf(AutomationElement dialog, string id) =>
        ((ValuePattern)Wait($"the {id} box", () => Part(dialog, id)).GetCurrentPattern(ValuePattern.Pattern)).Current.Value;

    /// <summary>Picks one of a few choices side by side (a radio button) by its text.</summary>
    public void Pick(AutomationElement dialog, string choice) => Radio(dialog, choice).Select();

    public bool IsPicked(AutomationElement dialog, string choice) => Radio(dialog, choice).Current.IsSelected;

    private SelectionItemPattern Radio(AutomationElement dialog, string choice) => (SelectionItemPattern)Wait($"the choice {choice}", () =>
        All(dialog, ControlType.RadioButton).FirstOrDefault(r => r.Current.Name == choice)).GetCurrentPattern(SelectionItemPattern.Pattern);

    /// <summary>True when a dialog's button can be pressed.</summary>
    public static bool IsOn(AutomationElement dialog, string button) =>
        All(dialog, ControlType.Button).Any(b => b.Current.Name == button && b.Current.IsEnabled);

    /// <summary>True when a dialog's button can be seen. Collapsed ones are still listed, but off screen.</summary>
    public static bool IsShown(AutomationElement dialog, string button) =>
        All(dialog, ControlType.Button).Any(b => b.Current.Name == button && !b.Current.IsOffscreen);

    /// <summary>The Scan window's list of apps it can't track, offered when the scan is done and found any app.</summary>
    public static bool HasCantTrack(AutomationElement scan) => CantTrack(scan) is AutomationElement e && !e.Current.BoundingRectangle.IsEmpty;

    public static void OpenCantTrack(AutomationElement scan) => ((SelectionItemPattern)CantTrack(scan)!.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

    private static AutomationElement? CantTrack(AutomationElement scan) =>
        All(scan, ControlType.RadioButton).FirstOrDefault(b => b.Current.Name.StartsWith("Can't track updates", StringComparison.Ordinal));

    public void WaitForText(AutomationElement dialog, string text) =>
        WaitFor($"\"{text}\"", () => Texts(dialog).Any(t => t.Contains(text, StringComparison.Ordinal)));

    /// <summary>The rows of a choice, top to bottom.</summary>
    public static IReadOnlyList<string> Choices(AutomationElement dialog) => [.. All(dialog, ControlType.ListItem).Select(i => i.Current.Name)];

    /// <summary>The selected row of a choice, or null.</summary>
    public static string? Selected(AutomationElement dialog) => All(dialog, ControlType.ListItem)
        .FirstOrDefault(i => ((SelectionItemPattern)i.GetCurrentPattern(SelectionItemPattern.Pattern)).Current.IsSelected)?.Current.Name;

    /// <summary>True when a dialog's button can be pressed.</summary>
    public static bool IsEnabled(AutomationElement dialog, string button) =>
        All(dialog, ControlType.Button).First(b => b.Current.Name == button).Current.IsEnabled;

    /// <summary>Double-clicks a row of a choice with the real mouse.</summary>
    public static void DoubleClickRow(AutomationElement dialog, string row) =>
        Native.DoubleClick(Middle(All(dialog, ControlType.ListItem).First(i => i.Current.Name == row)), TimeSpan.FromMilliseconds(300));

    /// <summary>Double-clicks a dialog's button with the real mouse, slowly enough for a next dialog to open in between.</summary>
    public void DoubleClick(AutomationElement dialog, string button)
    {
        AutomationElement b = Wait($"the {button} button", () => All(dialog, ControlType.Button).FirstOrDefault(x => x.Current.Name == button));
        Native.DoubleClick(Middle(b), TimeSpan.FromMilliseconds(300));
    }

    /// <summary>The names of the buttons in the list's rows.</summary>
    public IReadOnlyList<string> RowButtons() => [.. RowButtonElements().Select(b => b.Current.Name)];

    /// <summary>Presses a button in a row, when a dialog follows.</summary>
    public void PressRowButton(string name) => Press(RowButtonElements().First(b => b.Current.Name == name));

    /// <summary>Double-clicks a button in a row with the real mouse.</summary>
    public void DoubleClickRowButton(string name) =>
        Native.DoubleClick(Middle(RowButtonElements().First(b => b.Current.Name == name)), TimeSpan.FromMilliseconds(300));

    /// <summary>True while the main window shows the part with this x:Name.</summary>
    public bool Has(string id) => Main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id)) is AutomationElement e && !e.Current.IsOffscreen;

    /// <summary>The rows of a tick list, top to bottom.</summary>
    public static IReadOnlyList<(string Name, bool Ticked)> Ticks(AutomationElement dialog) => [.. All(dialog, ControlType.CheckBox)
        .Select(c => (c.Current.Name, ((TogglePattern)c.GetCurrentPattern(TogglePattern.Pattern)).Current.ToggleState == ToggleState.On))];

    /// <summary>True when a check box has a place in the dialog, also scrolled out of sight. Collapsed ones are still listed, but have no size.</summary>
    public static bool HasTick(AutomationElement dialog, string box) =>
        All(dialog, ControlType.CheckBox).Any(b => b.Current.Name == box && b.Current.BoundingRectangle.Width > 0);

    /// <summary>Ticks or unticks a dialog's check box by its text.</summary>
    public static void Tick(AutomationElement dialog, string box) =>
        ((TogglePattern)All(dialog, ControlType.CheckBox).First(b => b.Current.Name == box).GetCurrentPattern(TogglePattern.Pattern)).Toggle();

    /// <summary>Selects a row of a choice.</summary>
    public static void PickRow(AutomationElement dialog, string row) =>
        ((SelectionItemPattern)All(dialog, ControlType.ListItem).First(i => i.Current.Name == row).GetCurrentPattern(SelectionItemPattern.Pattern)).Select();

    public void WaitForNoDialog() => WaitFor("the dialog to close", () => !OtherWindows(titled: true).Any());

    /// <summary>Right-clicks an app and returns its menu's items by text.</summary>
    public IReadOnlyDictionary<string, AutomationElement> RightClick(string appName)
    {
        Native.RightClick(NameOf(appName));
        return OpenMenu("Remove from list...");
    }

    /// <summary>Picks from an app's right-click menu, for items that a dialog or a change in the list follows.</summary>
    public void PickFromMenu(string appName, string item) => Press(RightClick(appName)[item]);

    /// <summary>Opens the menu of the button at the end of an app's row and returns its items by text.</summary>
    public IReadOnlyDictionary<string, AutomationElement> RowMenu(string appName)
    {
        Press(RowButtonElements().First(b => b.Current.Name == $"More for {appName}"));
        return OpenMenu("Remove from list...");
    }

    /// <summary>Opens the toolbar's More menu and returns its items by text.</summary>
    public IReadOnlyDictionary<string, AutomationElement> MoreMenu()
    {
        Click("BtnMore");
        return OpenMenu("Setup");
    }

    /// <summary>Waits for a menu until its last item is there: a menu that is still opening can miss items.</summary>
    private Dictionary<string, AutomationElement> OpenMenu(string last)
    {
        Dictionary<string, AutomationElement> items = [];
        WaitFor($"the menu with \"{last}\"", () =>
        {
            items = [];
            foreach (AutomationElement i in OtherWindows(titled: false).SelectMany(w => All(w, ControlType.MenuItem)))
            {
                items[i.Current.Name] = i;
            }

            return items.ContainsKey(last);
        }, () => $"the open menus have [{string.Join(", ", items.Keys)}], the last click on an app was at {clicked}");
        return items;
    }

    public void WaitForNoMenu() => WaitFor("the menu to close", () => !MenuIsOpen);

    public static void Press(AutomationElement e) => ((InvokePattern)e.GetCurrentPattern(InvokePattern.Pattern)).Invoke();

    /// <summary>Asks the main window to close, as its X does, without waiting: a question may follow.</summary>
    public void AskToClose() => Native.AskToClose(main);

    /// <summary>Closes the main window and returns the exit code.</summary>
    public int Close()
    {
        AskToClose();
        if (!process.WaitForExit(Patience))
        {
            throw new StepFailedException("Wintainium is still running after its window was closed");
        }

        return process.ExitCode;
    }

    /// <summary>What is on screen, for the build log when a step fails.</summary>
    public string Describe()
    {
        try
        {
            process.Refresh();
            return process.HasExited
                ? $"Wintainium has exited with code {process.ExitCode}."
                : string.Join("\n", Native.VisibleWindows(process.Id).Select(w =>
                    $"Window \"{w.Title}\":\n  " + string.Join("\n  ", Texts(AutomationElement.FromHandle(w.Handle)))));
        }
#pragma warning disable CA1031 // only extra help for a failure that is already reported
        catch (Exception ex)
#pragma warning restore CA1031
        {
            return $"(the windows could not be read: {ex.Message})";
        }
    }

    public void Dispose()
    {
        if (!process.HasExited)
        {
            process.Kill();
            process.WaitForExit(Patience);
        }

        process.Dispose();
        proxy.Dispose();
    }

    public void WaitFor(string what, Func<bool> done, Func<string>? now = null) => Wait(what, () => done() ? "yes" : null, now);

    private T Wait<T>(string what, Func<T?> find, Func<string>? now = null)
    {
        var waited = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                if (find() is T found && !EqualityComparer<T>.Default.Equals(found, default))
                {
                    return found;
                }
            }
            catch (Exception ex) when (ex is ElementNotAvailableException or StepFailedException && waited.Elapsed < Patience)
            {
                // the window is redrawing: look again
            }

            if (process.HasExited)
            {
                throw new StepFailedException($"Wintainium exited with code {process.ExitCode} while waiting for {what}");
            }

            if (waited.Elapsed > Patience)
            {
                throw new StepFailedException($"waited {Patience.TotalSeconds:0} s for {what}{(now is null ? "" : "; " + now())}");
            }

            Thread.Sleep(100);
        }
    }

    private AutomationElement Main => AutomationElement.FromHandle(main);

    private AutomationElement ById(string id) =>
        Main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id))
        ?? throw new StepFailedException($"the window has no \"{id}\"");

    private static AutomationElement? Part(AutomationElement dialog, string id) =>
        dialog.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, id));

    /// <summary>The list's own rows: the tags inside a row are data items too.</summary>
    private IEnumerable<AutomationElement> Rows() => All(ById("Grid"), ControlType.DataItem, TreeScope.Children);

    private IEnumerable<AutomationElement> RowButtonElements() => Rows().SelectMany(r => All(r, ControlType.Button)).Where(b => !b.Current.IsOffscreen);

    /// <summary>The app a row is for, or null while the row is still being drawn.</summary>
    private static string? NameIn(AutomationElement row) => Texts(row).FirstOrDefault();

    private AutomationElement Row(string appName) =>
        Rows().FirstOrDefault(r => NameIn(r) == appName) ?? throw new StepFailedException($"{appName} is not in the list");

    /// <summary>
    /// A point on the app's name, scrolled into view and at rest. It is measured from the row: after the filter
    /// hid a row and showed it again, UI Automation can hand out the texts of the row's old cells, which have
    /// no place on screen, and a click there lands in the corner of the window instead.
    /// </summary>
    private System.Windows.Point NameOf(string appName)
    {
        System.Windows.Rect at = System.Windows.Rect.Empty;
        WaitFor($"{appName} to be on screen", () =>
        {
            AutomationElement row = Row(appName);
            if (row.TryGetCurrentPattern(ScrollItemPattern.Pattern, out object scroll))
            {
                ((ScrollItemPattern)scroll).ScrollIntoView();
            }

            System.Windows.Rect before = at;
            at = row.Current.BoundingRectangle;
            return at == before && !at.IsEmpty && ById("Grid").Current.BoundingRectangle.Contains(OnName(at));
        }, () => $"the list is at [{ById("Grid").Current.BoundingRectangle}] and its rows are at {string.Join(" ", Rows().Select(r => $"[{r.Current.BoundingRectangle}]"))}");
        clicked = OnName(at);
        return clicked;

        // the name is the first thing in the row
        static System.Windows.Point OnName(System.Windows.Rect row) => new(row.X + 40, row.Y + (row.Height / 2));
    }

    private static System.Windows.Point Middle(AutomationElement e)
    {
        System.Windows.Rect r = e.Current.BoundingRectangle;
        return new System.Windows.Point(r.X + (r.Width / 2), r.Y + (r.Height / 2));
    }

    /// <summary>The app's other windows: dialogs have a title, menus have none.</summary>
    private IEnumerable<AutomationElement> OtherWindows(bool titled) => Native.VisibleWindows(process.Id)
        .Where(w => w.Handle != main && w.Title.Length > 0 == titled)
        .Select(w => AutomationElement.FromHandle(w.Handle));

    public static List<string> Texts(AutomationElement e) => [.. All(e, ControlType.Text).Select(t => t.Current.Name).Where(t => t.Length > 0)];

    private static IEnumerable<AutomationElement> All(AutomationElement e, ControlType type, TreeScope scope = TreeScope.Descendants)
    {
        // the raw view: texts inside list rows are left out of the default one
        var raw = new CacheRequest { TreeFilter = Automation.RawViewCondition };
        using (raw.Activate())
        {
            return e.FindAll(scope, new PropertyCondition(AutomationElement.ControlTypeProperty, type)).Cast<AutomationElement>();
        }
    }
}
