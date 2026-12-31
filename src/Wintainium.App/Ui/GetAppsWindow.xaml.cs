using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Get apps: tick apps from the built-in list, one by one or by pack, then Install fetches them one after another. Nothing is
/// looked up or downloaded before that. The window stays open, so each row can say how it went.
/// </summary>
public partial class GetAppsWindow : BoxWindow
{
    private const int StepLines = 4;
    private const string Choose = "Select the apps you want to install";
    private const string ChooseMissing = "Which apps do you want to install now?";

    private readonly GetApps get;
    private readonly bool missing;
    private readonly WindowLog log;
    private readonly IShell shell;
    private readonly PackChoice choice;
    private readonly List<GetAppsItem> items;
    private readonly List<GetAppsPack> packs;
    private readonly string root;
    private readonly ObservableCollection<LogLine> steps = [];
    private CancellationTokenSource? work;
    private int installed;
    private bool showing;

    private GetAppsWindow(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats, IReadOnlyList<AppEntry>? install = null)
    {
        InitializeComponent();
        missing = install is not null;
        Question = missing ? ChooseMissing : Choose;
        Over(owner);
        this.log = log;
        this.shell = shell;
        var ask = new WindowPrompts(this, log);
        get = install is null ? session.GetApps(ask, shell, threats, new StepLog(this)) : session.GetMissing(install, ask, shell, threats, new StepLog(this));
        IReadOnlyList<GetRow> rows = get.Rows();
        choice = new PackChoice(missing ? [] : Catalog.LoadPacks(), rows);
        items = [.. rows.Select(r => new GetAppsItem(r, choice))];
        packs = [.. choice.Packs.Select(p => new GetAppsPack(p, choice))];
        Packs.ItemsSource = packs;
        Apps.ItemsSource = items;
        Steps.ItemsSource = steps;
        root = session.InstallRoot;
        FolderNote.Text = choice.Summary(root);
        if (missing)
        {
            Title = "Import app list";
            CancelButton.Content = "Not now";
            MoreButton.Visibility = Visibility.Collapsed;
            SelectAll(true);
            ShowChoice();
        }

        ContentRendered += (_, _) => (missing ? GoButton : (UIElement)SearchBox).Focus();
        SizeChanged += (_, _) => KeepOnScreen();
        Closing += Window_Closing;
    }

    /// <summary>Opens the window. Returns how many apps were installed and added.</summary>
    public static int Run(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats)
    {
        var w = new GetAppsWindow(owner, session, log, shell, threats);
        w.ShowDialog();
        return w.installed;
    }

    /// <summary>The second step of an import: offers to install apps that are in the list but not on this PC.</summary>
    public static void RunMissing(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats, IReadOnlyList<AppEntry> apps) =>
        new GetAppsWindow(owner, session, log, shell, threats, apps).ShowDialog();

    private void SelectAll(bool on)
    {
        foreach (GetAppsItem i in items.Where(i => i.CanTick && (!on || i.Row.App.Replaces is not null)))
        {
            choice.Select(i.Name, on);
        }

        ShowCount();
    }

    private bool AllSelected => items.All(i => !i.CanTick || i.Row.App.Replaces is null || i.Ticked);

    private void All_Click(object sender, RoutedEventArgs e) => SelectAll(!AllSelected);

    /// <summary>The progress lines make the window grow; it moves up when it would pass the bottom of its screen.</summary>
    private void KeepOnScreen()
    {
        Rect screen = ScreenArea.Of(this);
        MaxHeight = screen.Height;
        if (Top + ActualHeight > screen.Bottom)
        {
            Top = Math.Max(screen.Top, screen.Bottom - ActualHeight);
        }
    }

    private void Search_TextChanged(object sender, TextChangedEventArgs e)
    {
        SearchHint.Visibility = When(SearchBox.Text.Length == 0);
        PackArea.Visibility = When(!missing && string.IsNullOrWhiteSpace(SearchBox.Text));
        ShowRows();
    }

    /// <summary>What the search leaves: the apps being installed in their order, else those of the selected packs first, with 7-Zip when they need it.</summary>
    private void ShowRows(params GetAppsItem[] installing)
    {
        List<GetAppsItem> found =
        [
            .. installing,
            .. items.Except(installing).Where(i => GetApps.Matches(i.Row.App, SearchBox.Text)).OrderBy(i => choice.ComesFirst(i.Name) ? 0 : 1),
        ];
        Apps.ItemsSource = found;
        Nothing.Visibility = When(found.Count == 0);
        Scroll.ScrollToTop();
    }

    /// <summary>
    /// Not Click, which a screen reader's toggle doesn't raise. The row may not have the new value yet. A row that turns into plain
    /// text drops its tick, which is no click either.
    /// </summary>
    private void Tick_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: GetAppsItem { CanTick: true } item } box && item.Ticked != (box.IsChecked == true))
        {
            Select(() => choice.Select(item.Name, box.IsChecked == true));
        }
    }

    private void Pack_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: GetAppsPack pack } box && pack.Ticked != (box.IsChecked == true))
        {
            Select(() =>
            {
                choice.SelectPack(pack.Pack, box.IsChecked == true);
                ShowRows();
            });
        }
    }

    /// <summary>Showing the new state moves other ticks too, and those must not count as clicks.</summary>
    private void Select(Action change)
    {
        if (showing)
        {
            return;
        }

        change();
        ShowCount();
    }

    /// <summary>Counts ticks the search hides too, so the button always says what it will install.</summary>
    private void ShowCount()
    {
        showing = true;
        items.ForEach(i => i.Changed());
        packs.ForEach(p => p.Changed());
        showing = false;
        FolderNote.Text = choice.Summary(root);
        FolderNote.Foreground = Palette.Muted;
        int n = choice.Count;
        AllButton.Content = AllSelected ? "Deselect all" : "Select all";
        GoButton.IsEnabled = n > 0 && work is null;
        GoButton.Content = n > 1 ? $"Install {n} apps" : "Install";
    }

    private void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is GetAppsItem item)
        {
            try
            {
                WebPage.Open(item.Page, shell, log);
            }
#pragma warning disable CA1031 // Windows can refuse; that lands in the log, as in the main window
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log.Write($"Error: {ex.Message}", LogColor.Red);
            }
        }
    }

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        GetAppsItem[] todo = [.. choice.ToInstall().Select(name => items.First(i => i.Name == name))];
        if (work is not null || todo.Length == 0)
        {
            return;
        }

        DoubleClickGuard.ButtonPressed(); // a question may open under the mouse
        using var mine = new CancellationTokenSource();
        work = mine;
        ShowChoice();
        Question = todo.Length > 1 ? $"Installing {todo.Length} apps" : $"Installing {todo[0].Name}";
        SearchBox.Text = "";
        ShowRows(todo);
        Apps.IsEnabled = Packs.IsEnabled = AllButton.IsEnabled = false;
        SearchBox.IsReadOnly = true; // a search would lose the order of the rows
        CancelButton.Content = "Cancel";
        GoButton.IsEnabled = false;
        FolderNote.Visibility = Visibility.Collapsed;
        ProgressText.Visibility = Visibility.Visible;
        foreach (GetAppsItem i in todo)
        {
            i.Show("Waiting", Palette.Muted);
        }

        var added = new List<string>();
        try
        {
            for (int n = 0; n < todo.Length; n++)
            {
                GetAppsItem i = todo[n];
                if (mine.IsCancellationRequested)
                {
                    i.Show("Not installed", Palette.Muted);
                    continue;
                }

                steps.Clear();
                ProgressText.Text = "";
                GoButton.Content = $"Installing {n + 1} of {todo.Length}";
                log.StartPromptContext();
                i.Show("Installing...", Palette.Amber);
                BringIntoView(i);
                string step = GetApps.SetupStep(todo.Select(t => t.Row.App), i.Row.App);
                GetResult r = await Task.Run(() => get.InstallAsync(i.Row.App, step, mine.Token));
                if (r.Added is not null)
                {
                    installed++;
                    added.Add(i.Name);
                    choice.Installed(i.Name);
                    i.Installed();
                }
                else if (r.Problem.Length > 0)
                {
                    i.Show("Not installed", Palette.Red, r.Problem);
                }
                else if (mine.IsCancellationRequested)
                {
                    i.Show("Not installed", Palette.Muted);
                }
                else
                {
                    i.Show("Skipped", Palette.Muted);
                }
            }
        }
        finally
        {
            work = null;
            steps.Clear();
            Apps.IsEnabled = Packs.IsEnabled = AllButton.IsEnabled = true;
            SearchBox.IsReadOnly = false;
            ProgressText.Visibility = Visibility.Collapsed;
            CancelButton.Content = installed > 0 ? "Close" : "Cancel";
            ShowCount();
            ShowDone(todo, added, mine.IsCancellationRequested);
            Activate();
        }
    }

    /// <summary>The end of an install: how it went, with only the apps it was about.</summary>
    private void ShowDone(GetAppsItem[] todo, List<string> added, bool cancelled)
    {
        string[] missed = [.. todo.Select(t => t.Name).Except(added)];
        (DoneTitle.Text, DoneText.Text) = GetApps.Outcome(added, missed, cancelled);
        DoneTitle.Foreground = added.Count > 0 ? Palette.Green : Palette.Amber;
        DoneTick.Visibility = When(added.Count > 0);
        StepText = "";
        DoneText.Visibility = When(DoneText.Text.Length > 0);
        AgainButton.Visibility = When(missed.Length > 0);
        Question = "";
        SwitchTo(done: true);
        Array.ForEach(todo, i => i.Finish(true));
        Apps.ItemsSource = todo;
        Scroll.ScrollToTop();
        DoubleClickGuard.ButtonPressed(); // the buttons changed, maybe under the mouse
        DoneButton.Focus();
    }

    /// <summary>Back to all apps. What wasn't installed is still selected.</summary>
    private void ShowChoice()
    {
        Question = missing ? ChooseMissing : Choose;
        StepText = missing ? SetupSteps.StepLabel(2, 2) : "";
        items.ForEach(i => i.Finish(false));
        SwitchTo(done: false);
    }

    private void SwitchTo(bool done)
    {
        DoneArea.Visibility = DoneButtons.Visibility = When(done);
        FolderNote.Visibility = ChooseButtons.Visibility = When(!done);
        SearchArea.Visibility = PackArea.Visibility = When(!done && !missing);
        MissingNote.Visibility = AllButton.Visibility = When(!done && missing);
    }

    private void More_Click(object sender, RoutedEventArgs e)
    {
        DoubleClickGuard.ButtonPressed();
        ShowChoice();
        ShowRows([.. items.Where(i => i.Ticked)]);
        SearchBox.Focus();
    }

    private void BringIntoView(GetAppsItem item) => (Apps.ItemContainerGenerator.ContainerFromItem(item) as FrameworkElement)?.BringIntoView();

    /// <summary>Cancel, Esc or X while installing stops it and leaves the rest alone; otherwise the window closes.</summary>
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (work is not null)
        {
            e.Cancel = true;
            work.Cancel();
            ProgressText.Text = "Cancelling...";
        }
    }

    private void WriteStep(string text, LogColor color)
    {
        log.Write(text, color);
        if (work is null || text.Trim().Length == 0)
        {
            return;
        }

        steps.Add(new LogLine(text.Trim(), Palette.For(color)));
        while (steps.Count > StepLines)
        {
            steps.RemoveAt(0);
        }

        ProgressText.Text = "";
    }

    private static Visibility When(bool show) => show ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Everything goes to the main window's log; the last lines show here too.</summary>
    private sealed class StepLog(GetAppsWindow window) : ILog
    {
        public void Write(string text, LogColor color = LogColor.Default) => window.Dispatcher.Invoke(() => window.WriteStep(text ?? "", color));

        public void Progress(string text) => window.Dispatcher.Invoke(() =>
        {
            window.log.Progress(text);
            if (window.work is { IsCancellationRequested: false })
            {
                window.ProgressText.Text = (text ?? "").Trim();
            }
        });
    }
}

/// <summary>A row of Get apps.</summary>
internal sealed class GetAppsItem(GetRow row, PackChoice choice) : INotifyPropertyChanged
{
    private string? state;
    private bool ready = row.State == GetState.Ready;
    private bool finished;

    public event PropertyChangedEventHandler? PropertyChanged;

    public GetRow Row { get; } = row;

    public string Name => Row.App.Name;

    /// <summary>For an imported app the page it comes from, which is what the import showed too.</summary>
    public string About => Row.App.Replaces is null ? Row.App.About : Row.App.Page.Replace("https://", "", StringComparison.Ordinal);

    public string Page => Row.App.Page;

    public bool OpensPage => Row.State == GetState.Page && Page.Length > 0;

    public bool CanTick => ready && !finished;

    /// <summary>One way only: the window hands clicks to the choice.</summary>
    public bool Ticked => choice.IsSelected(Name);

    public string State
    {
        get => state ?? (Row.State == GetState.Page || (Row.NeedsSevenZip && !choice.NeedsSevenZip(Name)) ? "" : Row.Note);
        private set => state = value;
    }

    public Brush StateBrush { get; private set; } = row.State == GetState.Listed ? Palette.Green : Palette.Muted;

    public string Note { get; private set; } = row.State == GetState.Page ? row.Note : "";

    public Brush NoteBrush { get; private set; } = Palette.Muted;

    public void Show(string text, Brush brush, string problem = "")
    {
        State = text;
        StateBrush = brush;
        Note = problem;
        NoteBrush = Palette.Amber;
        Changed();
    }

    /// <summary>At the end of an install the row only says how it went.</summary>
    public void Finish(bool on)
    {
        finished = on;
        Changed();
    }

    public void Installed()
    {
        ready = false;
        Show("Installed", Palette.Green);
    }

    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}

/// <summary>A pack in Get apps.</summary>
internal sealed class GetAppsPack(AppPack pack, PackChoice choice) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public AppPack Pack { get; } = pack;

    public string Name => Pack.Name;

    public string Contents => string.Join(", ", Pack.Apps);

    public bool CanTick => View.CanSelect;

    /// <summary>One way only: the window hands clicks to the choice.</summary>
    public bool Ticked => View.Selected;

    public string State => View.State;

    public string Note => View.Note;

    public Brush StateBrush => View.Selected ? Palette.Accent : View.CanSelect ? Palette.Muted : Palette.Green;

    private PackView View => choice.View(Pack);

    public void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
