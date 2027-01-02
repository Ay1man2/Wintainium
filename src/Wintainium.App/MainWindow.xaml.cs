using System.IO;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using Wintainium.App.Ui;
using Wintainium.Core;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.SelfInstall;
using Wintainium.Core.Session;
using Wintainium.Core.Status;
using Wintainium.Core.Token;
using Wintainium.Core.VirusTotal;

namespace Wintainium.App;

/// <summary>The main window: toolbar, app grid, a log pane that folds away and status bar (Show-Gui of v0.3.0).</summary>
public partial class MainWindow : Window
{
    private readonly string dataFolder;
    private readonly bool setupFirst;
    private readonly bool justInstalled;
    private readonly OwnUpdate? updated;
    private readonly List<string> scanExtra = [];

    /// <summary>The columns the list is sorted by, first one first; each holds its direction.</summary>
    private readonly List<DataGridColumn> sortedBy = [];
    private readonly WindowLog log;
    private readonly WindowPrompts prompts;
    private readonly UiShell shell;
    private readonly DefenderThreatInfo threats = new();
    private readonly MenuOpener rowMenu;
    private readonly MenuOpener moreMenu;
    private Button[] buttons = [];
    private AppSession? session;
    private bool busy;
    private bool checking; // the busy part is only looking for updates
    private bool closeConfirmed;
    private bool closed;
    private readonly RowFilter filter = new();
    private bool showingTags;
    private bool tagClicked;
    private bool tagsJustClosed;
    private AppTag? menuTag;
    private CancellationTokenSource? updating;
    private System.Windows.Threading.DispatcherTimer? toastTimer;

    /// <param name="setupFirst">--setup: the wizard opens first even when setup was done.</param>
    /// <param name="justInstalled">The install window asked for the shortcuts already.</param>
    /// <param name="updated">A download just updated this installed copy.</param>
    public MainWindow(string dataFolder, bool setupFirst = false, bool justInstalled = false, OwnUpdate? updated = null)
    {
        InitializeComponent();
        Title = $"{AppInfo.Name} {AppInfo.Version}";
        VersionText.Text = $"v{AppInfo.Version}";
        this.dataFolder = dataFolder;
        this.setupFirst = setupFirst;
        this.justInstalled = justInstalled;
        this.updated = updated;
        log = new WindowLog(Dispatcher, LogScroll, StatusText);
        Log.ItemsSource = log.Lines;
        log.Written += Log_Written;
        prompts = new WindowPrompts(this, log);
        shell = new UiShell(new WindowsShell(), Dispatcher);
        rowMenu = new MenuOpener(RowMenu);
        moreMenu = new MenuOpener(MoreMenu);
        buttons = [BtnAll, BtnAdd, BtnGet, BtnScan, BtnRefresh, BtnMore];
        WatchTagPopup();
        PreviewKeyDown += Window_PreviewKeyDown;
        ContentRendered += Window_ContentRendered;
        Closing += Window_Closing;
        Closed += (_, _) =>
        {
            closed = true;
            session?.Dispose();
        };
    }

    /// <summary>The log pane, for errors nothing else caught (App.DispatcherUnhandledException).</summary>
    internal ILog WindowLog => log;

    /// <summary>Closing mid-update would cut a download or unpack short: ask first. A check for updates can just stop.</summary>
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (busy && !checking && !closeConfirmed)
        {
            closeConfirmed = prompts.Confirm($"Wintainium is still working ({StatusText.Text}). Closing now stops it part-way. Close anyway?");
            e.Cancel = !closeConfirmed;
        }
    }

    /// <summary>
    /// Runs a quick row action (launch, open a folder or page, gold). Windows can refuse (a UAC
    /// "No", a missing program): that lands in the log instead of closing the app. Ignored while busy.
    /// </summary>
    private void Quick(Action<AppRow> action)
    {
        if (busy)
        {
            return;
        }

        AppRow? r = RequireSelected();
        if (r is null)
        {
            return;
        }

        LastLine.Text = "";
        ShowLastLine();
        try
        {
            action(r);
        }
#pragma warning disable CA1031 // every error ends up in the log, as in v0.3.0
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
        }
    }

    private AppRow? Selected => Grid.SelectedItem as AppRow;

    private async void Window_ContentRendered(object? sender, EventArgs e)
    {
        try
        {
            AppSession opened = await Task.Run(() => AppSession.Open(
                dataFolder, log, SecretProtector.ForCurrentUser(), self: new StatusEngine.SelfInfo(AppContext.BaseDirectory, AppInfo.Version), installed: new SelfSetup.InstalledPrograms(), shortcuts: new SelfSetup.AppShortcuts()));
            if (closed)
            {
                opened.Dispose();
                return;
            }

            session = opened;
        }
        catch (Exception ex) when (ex is AppListLoadException or IOException or UnauthorizedAccessException)
        {
            if (closed)
            {
                return;
            }

            MessageBox.Show(this, ex.Message, AppInfo.Name, MessageBoxButton.OK, MessageBoxImage.Error);
            Close();
            return;
        }

        // M-13: the setup wizard comes first when setup was never done (or with --setup)
        if (setupFirst || !session.Settings.SetupDone)
        {
            ShowSetup(justInstalled);
            if (closed)
            {
                return; // signing out of Windows closes everything, Setup too
            }
        }

        // the list is checked meanwhile, behind the box
        Task check = RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));
        if (updated is not null && Environment.ProcessPath is string ownExe && UpdatedDialog.Tell(this, updated, ownExe) && !closed)
        {
            ShowToast("File deleted", updated.File, show: false);
        }

        await check;
    }

    /// <summary>Invoke-Busy: one action at a time, buttons off meanwhile, errors to the log.</summary>
    private async Task RunBusyAsync(string label, Func<Task> action)
    {
        if (busy || session is null)
        {
            return;
        }

        log.StartPromptContext();
        SetBusy(true, label);
        try
        {
            await action();
        }
#pragma warning disable CA1031 // every error ends up in the log, as in v0.3.0
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
        }
        finally
        {
            SetBusy(false, "");
        }
    }

    private void SetBusy(bool on, string label)
    {
        busy = on;
        checking = false;
        foreach (Button b in buttons)
        {
            b.IsEnabled = !on;
        }

        // the row menu, double-click, F5 and Delete are ignored too while busy
        RowMenu.IsEnabled = !on;
        ManageTags.IsEnabled = !on;

        log.SetStatus(on ? label : "Ready");
        if (on)
        {
            LastLine.Text = ""; // it belongs to the action before
        }

        ShowLastLine();
    }

    /// <summary>The log opens by itself when something goes wrong.</summary>
    private void Log_Written(LogLine line, LogColor color)
    {
        LastLine.Text = line.Text.Trim();
        LastLine.Foreground = line.Brush;
        if (color == LogColor.Red)
        {
            BtnLog.IsChecked = true;
        }

        ShowLastLine();
    }

    /// <summary>Only with the log folded away, and not next to the progress of a running action.</summary>
    private void ShowLastLine() =>
        LastLine.Visibility = busy || BtnLog.IsChecked == true || LastLine.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;

    private void BtnLog_Changed(object sender, RoutedEventArgs e)
    {
        LogPane.Visibility = BtnLog.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        LogScroll.ScrollToEnd();
        ShowLastLine();
    }

    private void LastLine_Click(object sender, MouseButtonEventArgs e) => BtnLog.IsChecked = true;

    /// <summary>
    /// Update-Grid: shows the saved answers at once, then looks everything up and changes the rows
    /// in place. They are sorted once, at the end; the selected app stays selected.
    /// </summary>
    /// <param name="updatedRow">
    /// Set after a row's Update button: no row moves or disappears, so no other app's button ends up under the mouse.
    /// </param>
    private async Task RefreshGridAsync(bool force, AppRow? updatedRow = null)
    {
        checking = true; // always the last part of an action; SetBusy ends it
        AppSession s = session!;
        filter.Refreshing(updatedRow?.App);
        IReadOnlyList<AppRow>? keepOrder = updatedRow is null ? null : [.. Grid.Items.OfType<AppRow>()];
        var display = new GridDisplay(this, sort: updatedRow is null);
        IReadOnlyList<AppRow> rows;
        try
        {
            rows = await Task.Run(() => s.RefreshAsync(force, new DirectProgress(log.Progress), display, keepOrder));
        }
        catch
        {
            // the caller logs the error; the list keeps what it shows
            Summary.Text = StatusSummary.Stopped(s.Rows);
            Summary.Foreground = Palette.Red;
            RefreshView();
            throw;
        }

        if (Grid.ItemsSource is IReadOnlyList<AppRow> shown && shown.SequenceEqual(rows))
        {
            // same order: only the filter may have something to add or hide
            RefreshView();
        }
        else
        {
            SetRows(rows, sort: updatedRow is null);
        }

        (string text, StatusSummary.Tone tone) = StatusSummary.For(rows, DateTime.Now);
        Summary.Text = text;
        Summary.Foreground = tone switch
        {
            StatusSummary.Tone.Good => Palette.Green,
            StatusSummary.Tone.Updates => Palette.Amber,
            _ => Palette.Red,
        };
        s.WriteLookupNotes();
    }

    /// <summary>Puts rows in the grid; the selected app stays selected and the list stays scrolled where it was.</summary>
    /// <param name="sort">
    /// Sort them by the columns the user picked. False leaves them in the order given, so that none moves; the next
    /// refresh sorts again.
    /// </param>
    private void SetRows(IReadOnlyList<AppRow> rows, bool sort)
    {
        string? keep = Selected?.App;
        (DataGridColumn Column, ListSortDirection? Direction)[] picked = [.. sortedBy.Select(c => (c, c.SortDirection))];
        Grid.ItemsSource = rows;
        ICollectionView view = CollectionViewSource.GetDefaultView(Grid.ItemsSource);
        ShowTags(rows);
        view.Filter = o => o is AppRow r && filter.Shows(r);

        // new rows make the grid forget its sorting
        foreach ((DataGridColumn column, ListSortDirection? direction) in picked)
        {
            column.SortDirection = direction;
        }

        if (sort && picked.Length > 0)
        {
            SortRows();
        }

        if (keep is not null)
        {
            Grid.SelectedItem = rows.FirstOrDefault(r => r.App == keep);
        }
    }

    private static bool IsVersion(DataGridColumn column) => column.SortMemberPath is nameof(AppRow.InstalledCell) or nameof(AppRow.LatestCell);

    /// <summary>A click on a header sorts by it, a second one the other way round; Shift adds it to the columns already sorted by.</summary>
    private void Grid_Sorting(object sender, DataGridSortingEventArgs e)
    {
        e.Handled = true;
        ListSortDirection direction = e.Column.SortDirection == ListSortDirection.Ascending ? ListSortDirection.Descending : ListSortDirection.Ascending;
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            sortedBy.ForEach(c => c.SortDirection = null);
            sortedBy.Clear();
        }

        e.Column.SortDirection = direction;
        if (!sortedBy.Contains(e.Column))
        {
            sortedBy.Add(e.Column);
        }

        SortRows();
    }

    /// <summary>
    /// Apps that are the same in the picked columns sort by name. Installed and Latest: apps without a version
    /// number stay below the others in both directions.
    /// </summary>
    private void SortRows()
    {
        using (Grid.Items.DeferRefresh())
        {
            Grid.Items.SortDescriptions.Clear();
            foreach (DataGridColumn column in sortedBy)
            {
                if (IsVersion(column))
                {
                    Grid.Items.SortDescriptions.Add(new SortDescription($"{column.SortMemberPath}.{nameof(VersionCell.Kind)}", ListSortDirection.Ascending));
                }

                Grid.Items.SortDescriptions.Add(new SortDescription(column.SortMemberPath, column.SortDirection ?? ListSortDirection.Ascending));
            }

            if (!sortedBy.Any(c => c.SortMemberPath == nameof(AppRow.App)))
            {
                Grid.Items.SortDescriptions.Add(new SortDescription(nameof(AppRow.App), ListSortDirection.Ascending));
            }
        }
    }

    private void ShowChecking(IReadOnlyList<AppRow> rows)
    {
        Summary.Text = StatusSummary.Checking(rows);
        Summary.Foreground = Palette.Muted;
    }

    /// <summary>Shows a refresh in the grid while it runs, on the window's thread.</summary>
    private sealed class GridDisplay(MainWindow window, bool sort) : IRowsDisplay
    {
        private IReadOnlyList<AppRow> rows = [];

        public void Show(IReadOnlyList<AppRow> rows) => window.Dispatcher.Invoke(() =>
        {
            this.rows = rows;
            foreach (AppRow r in rows)
            {
                window.session!.VirusTotal.Show(r);
            }
            window.SetRows(rows, sort);
            window.ShowChecking(rows);
        });

        public void Update(AppRow shown, AppRow fresh) => window.Dispatcher.Invoke(() =>
        {
            shown.Take(fresh);
            window.session!.VirusTotal.Show(shown);
            window.ShowChecking(rows);
        });
    }

    private void RefreshView()
    {
        if (Grid.ItemsSource is not null)
        {
            CollectionViewSource.GetDefaultView(Grid.ItemsSource).Refresh();
        }
    }

    private AppRow? RequireSelected() => RowActions.Require(Selected, log);

    /// <summary>
    /// Runs updates off the window's thread with the progress bar and Cancel in the status bar, then
    /// refreshes the list. For use inside <see cref="RunBusyAsync"/>.
    /// </summary>
    private async Task RunUpdateAsync(Func<Updater, CancellationToken, Task> update, AppRow? rowButton = null)
    {
        Updater updater = session!.Updater(prompts, shell, threats, new ProgressDisplay(this));
        using var cancel = new CancellationTokenSource();
        updating = cancel;
        try
        {
            await Task.Run(() => update(updater, cancel.Token));
        }
        finally
        {
            updating = null;
            UpdateProgress.IsIndeterminate = false;
            UpdateProgress.Visibility = BtnCancel.Visibility = Visibility.Collapsed;
        }

        log.SetStatus("Checking...");
        await RefreshGridAsync(force: false, rowButton);
    }

    /// <summary>Not before the first update starts: a question may come first.</summary>
    private void ShowProgress() => UpdateProgress.Visibility = BtnCancel.Visibility = Visibility.Visible;

    private void ShowWorking(bool canCancel)
    {
        ShowProgress();
        UpdateProgress.IsIndeterminate = true;
        BtnCancel.IsEnabled = canCancel && updating is { IsCancellationRequested: false };
        BtnCancel.ToolTip = canCancel ? null : "The app's files are being replaced. This can't be stopped half-way.";
        if (!canCancel)
        {
            log.SetStatus("Installing...");
        }
    }

    /// <summary>Shows an update's progress in the status bar, on the window's thread.</summary>
    private sealed class ProgressDisplay(MainWindow window) : IUpdateProgress
    {
        public void Downloading(long received, long? total) => window.Dispatcher.Invoke(() =>
        {
            window.ShowProgress();
            window.UpdateProgress.IsIndeterminate = total is null;
            window.UpdateProgress.Value = total is long t ? (double)received / t : 0;
        });

        // Invoke, not BeginInvoke: Cancel must be off before the update goes on
        public void Working(bool canCancel) => window.Dispatcher.Invoke(() => window.ShowWorking(canCancel));
    }

    private void BtnCancel_Click(object sender, RoutedEventArgs e)
    {
        BtnCancel.IsEnabled = false;
        log.SetStatus("Cancelling...");
        updating?.Cancel();
    }

    /// <summary>The UPDATE status of a row, which is a button: starts at once, with the app's first method.</summary>
    private async void RowUpdate_Click(object sender, RoutedEventArgs e)
    {
        if (busy || (sender as FrameworkElement)?.DataContext is not AppRow { Status: Statuses.Update } r)
        {
            return;
        }

        DoubleClickGuard.ButtonPressed(); // a box may open under the mouse
        Grid.SelectedItem = r;
        await RunBusyAsync($"Updating {r.App}...", () => RunUpdateAsync((u, cancel) => u.UpdateNowAsync(r, cancel), rowButton: r));
    }

    /// <summary>The second click of a double-click must not start the update again.</summary>
    private void RowUpdate_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e) => e.Handled = e.ClickCount > 1;

    /// <summary>Check in the VirusTotal column. It only reads, so it also works while something else is running.</summary>
    private async void RowCheck_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.DataContext is AppRow { VirusTotal.Kind: VirusTotalCellKind.Check } r)
        {
            await CheckOnVirusTotalAsync(r);
        }
    }

    /// <summary>A score or "no report yet": its details.</summary>
    private async void RowReport_Click(object sender, RoutedEventArgs e)
    {
        if (session is null || (sender as FrameworkElement)?.DataContext is not AppRow r || session.VirusTotal.Known(ReportFiles.Of(r)) is not var (file, report))
        {
            return;
        }

        DoubleClickGuard.ButtonPressed();
        Grid.SelectedItem = r;
        switch (VirusTotalBox.Ask(this, VirusTotalBoxText.For(report, file, r.App, r.LatestCell.Text)))
        {
            case VirusTotalBox.Answer.OpenReport:
                OpenReport(file);
                break;
            case VirusTotalBox.Answer.Extra:
                await CheckOnVirusTotalAsync(r);
                break;
        }
    }

    /// <summary>Shows the file's score in its row, or a box that says why there is none and offers the report in the browser.</summary>
    private async Task CheckOnVirusTotalAsync(AppRow r)
    {
        IReadOnlyList<ReportFile> files = ReportFiles.Of(r);
        if (session is null || files.Count == 0)
        {
            return;
        }

        DoubleClickGuard.ButtonPressed();
        Grid.SelectedItem = r;
        ReportFile file = files[0];
        if (files.Count > 1)
        {
            if (ChoiceDialog.Ask(this, "", "Which file?", [.. files.Select(f => f.Name)], null) is not int pick)
            {
                return;
            }

            file = files[pick];
        }

        string version = r.LatestCell.Text;
        bool again = true;
        while (again)
        {
            again = false;
            VirusTotalCheck check;
            try
            {
                check = await session.VirusTotal.CheckAsync(file, files, ShowReports);
            }
#pragma warning disable CA1031 // every error ends up in the log, as in v0.3.0
            catch (Exception ex)
#pragma warning restore CA1031
            {
                log.Write($"Error: {ex.Message}", LogColor.Red);
                return;
            }

            if (closed || check.Answer == VirusTotalAnswer.Report)
            {
                return;
            }

            VirusTotalBoxText text = VirusTotalBoxText.For(check, r.App, version, DateTimeOffset.UtcNow);
            switch (VirusTotalBox.Ask(this, text))
            {
                case VirusTotalBox.Answer.OpenReport:
                    OpenReport(file);
                    break;
                case VirusTotalBox.Answer.Extra:
                    again = text.Extra == VirusTotalExtra.CheckAgain || SetupWizard.RunKeys(this, session, shell);
                    break;
            }
        }
    }

    /// <summary>The rows shown now: a refresh may have replaced them since the check began.</summary>
    private void ShowReports()
    {
        foreach (AppRow r in Grid.Items.SourceCollection.OfType<AppRow>())
        {
            session!.VirusTotal.Show(r);
        }
    }

    private void OpenReport(ReportFile file)
    {
        try
        {
            WebPage.Open(VirusTotalReports.PageOf(file), shell, log);
        }
#pragma warning disable CA1031 // Windows can refuse: that lands in the log, as in Quick
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
        }
    }

    private async Task UpdateSelectedAsync()
    {
        if (busy)
        {
            return;
        }

        AppRow? r = RequireSelected();
        if (r is null || session is null)
        {
            return;
        }

        await RunBusyAsync($"Updating {r.App}...", async () =>
        {
            if (RowActions.ConfirmUpdate(r, prompts))
            {
                await RunUpdateAsync((u, cancel) => u.UpdateAppAsync(r, cancel));
            }
        });
    }

    private async Task RemoveSelectedAsync()
    {
        if (busy)
        {
            return;
        }

        AppRow? r = RequireSelected();
        if (r is null || session is null)
        {
            return;
        }

        await RunBusyAsync("Removing...", async () =>
        {
            if (RowActions.Remove(r, session, prompts))
            {
                await RefreshGridAsync(force: false);
            }
        });
    }

    private async void MenuUpdate_Click(object sender, RoutedEventArgs e) => await UpdateSelectedAsync();

    private async void BtnAll_Click(object sender, RoutedEventArgs e)
    {
        DoubleClickGuard.ButtonPressed();
        await RunBusyAsync("Updating all outdated apps...", () =>
        {
            IReadOnlyList<AppRow> rows = session!.Rows;
            return RunUpdateAsync((u, cancel) => u.UpdateAllAsync(rows, cancel));
        });
    }

    private void MenuNotes_Click(object sender, RoutedEventArgs e) => Quick(r => new NotesWindow(this, RowViews.Notes(r), shell, log).ShowDialog());

    private void MenuLaunch_Click(object sender, RoutedEventArgs e) => Quick(r => RowActions.Launch(r, shell, log));

    private async void BtnAdd_Click(object sender, RoutedEventArgs e) =>
        await RunBusyAsync("Adding an app...", async () =>
        {
            if (AddWindow.Run(this, session!, log, shell, threats) is not null)
            {
                filter.Tags.Clear(); // or the new app could be hidden
                await RefreshGridAsync(force: false);
            }
        });

    private async void BtnGet_Click(object sender, RoutedEventArgs e) =>
        await RunBusyAsync("Getting apps...", async () =>
        {
            if (GetAppsWindow.Run(this, session!, log, shell, threats) > 0)
            {
                filter.Tags.Clear();
                await RefreshGridAsync(force: false);
            }
        });

    private void BtnMore_Click(object sender, RoutedEventArgs e) => moreMenu.Open(BtnMore);

    // M-14: a refresh after Setup; after Scan only when something was added
    private async void BtnScan_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null)
        {
            return;
        }

        if (ScanWindow.Run(this, session, shell, scanExtra) > 0)
        {
            filter.Tags.Clear();
            await RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));
        }
    }

    private async void MenuSetup_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null)
        {
            return;
        }

        ShowSetup();
        await RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));
    }

    private void MenuExport_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null)
        {
            return;
        }

        if (ListExport.Apps(session.List).Count == 0)
        {
            log.Write("There are no apps in your list to export yet.", LogColor.Yellow);
            return;
        }

        if (Pickers.SaveList(this, ListExport.FileName(DateTime.Now)) is not string file)
        {
            return;
        }

        try
        {
            ListExport.Save(session, file);
            ShowToast("App list exported", file, show: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"The list was not exported: {ex.Message}", LogColor.Red);
        }
    }

    /// <summary>A short message about a file. It stays while the mouse is on it.</summary>
    /// <param name="show">A click shows the file in its folder; otherwise it only hides the message.</param>
    private void ShowToast(string title, string file, bool show)
    {
        Toast.Tag = show ? file : null;
        Toast.ToolTip = show ? "Show the file in its folder" : null;
        ToastTitle.Text = title;
        ToastFile.Text = Path.GetFileName(file);
        ToastFolder.Text = Path.GetDirectoryName(file);
        System.Windows.Automation.AutomationProperties.SetName(Toast, $"{title}: {file}");
        Toast.Visibility = Visibility.Visible;
        System.Windows.Automation.Peers.UIElementAutomationPeer.CreatePeerForElement(Toast)?.RaiseAutomationEvent(System.Windows.Automation.Peers.AutomationEvents.LiveRegionChanged);
        toastTimer?.Stop();
        toastTimer = new System.Windows.Threading.DispatcherTimer { Interval = TimeSpan.FromSeconds(6) };
        toastTimer.Tick += (_, _) =>
        {
            if (!Toast.IsMouseOver)
            {
                HideToast();
            }
        };
        toastTimer.Start();
    }

    private void HideToast()
    {
        toastTimer?.Stop();
        Toast.Visibility = Visibility.Collapsed;
    }

    private void Toast_Click(object sender, RoutedEventArgs e)
    {
        HideToast();
        if (Toast.Tag is not string file)
        {
            return;
        }

        try
        {
            shell.ShowInExplorer(file);
        }
#pragma warning disable CA1031 // Windows can refuse: that lands in the log, as in Quick
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
        }
    }

    private async void MenuImport_Click(object sender, RoutedEventArgs e) =>
        await RunBusyAsync("Importing a list...", async () =>
        {
            if (await ImportAsync(this) > 0)
            {
                await RefreshGridAsync(force: false);
            }
        });

    /// <summary>Asks for an exported list, adds what is picked from it, and offers to install what isn't on this PC. Returns how many apps were added.</summary>
    private async Task<int> ImportAsync(Window owner)
    {
        IReadOnlyList<ImportItem> added = await ImportDialog.RunAsync(owner, session!);
        if (added.Count > 0)
        {
            filter.Tags.Clear(); // or the new apps could be hidden
        }

        if (added.Any(i => !i.Here))
        {
            GetAppsWindow.RunMissing(owner, session!, log, shell, threats, [.. added.Where(i => !i.Here).Select(i => i.Entry)]);
        }

        return added.Count;
    }

    private void ShowSetup(bool shortcutsAsked = false) => SetupWizard.Run(
        this,
        session!,
        shell,
        (owner, extra) =>
        {
            foreach (string f in extra.Where(f => !scanExtra.Contains(f)))
            {
                scanExtra.Add(f);
            }

            int added = ScanWindow.Run(owner, session!, shell, scanExtra);
            if (added > 0)
            {
                filter.Tags.Clear();
            }

            return added;
        },
        ImportAsync,
        shortcutsAsked ? null : new SelfSetup.OwnShortcuts(log));

    private async void BtnRefresh_Click(object sender, RoutedEventArgs e) =>
        await RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));

    private async void MenuForce_Click(object sender, RoutedEventArgs e) =>
        await RunBusyAsync("Re-checking every release source...", () => RefreshGridAsync(force: true));

    private void Filter_Changed(object sender, RoutedEventArgs e)
    {
        filter.Change(Search.Text, OnlyUpdates.IsChecked == true);
        SearchHint.Visibility = string.IsNullOrEmpty(Search.Text) ? Visibility.Visible : Visibility.Collapsed;
        RefreshView();
    }

    /// <summary>Fills the Tags button's list with the tags in use.</summary>
    private void ShowTags(IEnumerable<AppRow> rows)
    {
        TagColors.Current.Use(session!); // a refresh reads the settings again
        session!.KeepTags();
        IReadOnlyList<TagCount> offer = filter.Tags.Offer(rows, session!.OwnTags);
        if (!offer.SequenceEqual(TagToggles.Select(b => (TagCount)b.Tag)))
        {
            SourceTags.Children.Clear();
            OwnTags.Children.Clear();
            foreach (TagCount c in offer)
            {
                var b = new ToggleButton
                {
                    Style = (Style)FindResource("TagToggle"),
                    DataContext = c.Tag,
                    Tag = c,
                    Content = $"{c.Tag.Text}  {c.Apps}",
                    ToolTip = c.Tag.IsSource ? "Right-click to change its color" : "Right-click to change its color or delete it",
                };
                System.Windows.Automation.AutomationProperties.SetName(b, $"Filter by {c.Tag.Text}");
                TagColorMenu.Add(b, c.Tag, c.Tag.IsSource ? null : () => DeleteTagAsync(c.Tag, prompts, () => { }));
                b.Checked += TagToggle_Changed;
                b.Unchecked += TagToggle_Changed;
                (c.Tag.IsSource ? SourceTags : OwnTags).Children.Add(b);
            }

            NoOwnTags.Visibility = OwnTags.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        MarkPickedTags();
    }

    private IEnumerable<ToggleButton> TagToggles => SourceTags.Children.OfType<ToggleButton>().Concat(OwnTags.Children.OfType<ToggleButton>());

    private void MarkPickedTags()
    {
        IReadOnlyList<AppTag> picked = [.. filter.Tags.Picked];
        showingTags = true;
        foreach (ToggleButton b in TagToggles)
        {
            b.IsChecked = picked.Contains(((TagCount)b.Tag).Tag);
        }

        showingTags = false;
        ClearTags.IsEnabled = picked.Count > 0;

        PickedTags.Children.Clear();
        foreach (AppTag tag in picked)
        {
            PickedTags.Children.Add(PickedTag(tag));
        }

        PickedTags.Visibility = picked.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Hint.Visibility = picked.Count > 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    private void ShowPickedTags()
    {
        filter.TagsChanged();
        MarkPickedTags();
        RefreshView();
    }

    private void ToggleTag(AppTag tag)
    {
        filter.Tags.Toggle(tag);
        ShowPickedTags();
    }

    private void BtnTags_Click(object sender, RoutedEventArgs e)
    {
        // the press on the button closed the open list already
        if (!tagsJustClosed)
        {
            TagPopup.IsOpen = true;
            TagToggles.FirstOrDefault()?.Focus();
        }

        tagsJustClosed = false;
    }

    /// <summary>As in <see cref="MenuOpener"/>: a press on the button while its list is open only closes it.</summary>
    private void WatchTagPopup()
    {
        DependencyPropertyDescriptor.FromProperty(Popup.IsOpenProperty, typeof(Popup)).AddValueChanged(TagPopup, (_, _) =>
            tagsJustClosed = !TagPopup.IsOpen && Mouse.LeftButton == MouseButtonState.Pressed && new Rect(BtnTags.RenderSize).Contains(Mouse.GetPosition(BtnTags)));
        BtnTags.MouseLeave += (_, _) => tagsJustClosed = false;
    }

    private void TagPopup_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            e.Handled = true;
            TagPopup.IsOpen = false;
            BtnTags.Focus();
        }
    }

    private void TagToggle_Changed(object sender, RoutedEventArgs e)
    {
        if (!showingTags)
        {
            ToggleTag(((TagCount)((ToggleButton)sender).Tag).Tag);
        }
    }

    /// <summary>Apart from this list, which filters: there one tag is selected at a time.</summary>
    private void ManageTags_Click(object sender, RoutedEventArgs e)
    {
        TagPopup.IsOpen = false;
        new ManageTagsWindow(this, TagToggles.Select(b => (TagCount)b.Tag), log, CreateTags, DeleteTagAsync).ShowDialog();
    }

    /// <summary>Saves new own tags and offers them under Tags too.</summary>
    private IReadOnlyList<string> CreateTags(string typed)
    {
        IReadOnlyList<string> names = session!.CreateTags(typed);
        ShowTags(Grid.ItemsSource as IReadOnlyList<AppRow> ?? []);
        return names;
    }

    /// <summary>Deletes an own tag for good, after asking in the window it was chosen in.</summary>
    private async void DeleteTagAsync(AppTag tag, IUserPrompts ask, Action deleted)
    {
        TagPopup.IsOpen = false;
        await RunBusyAsync("Deleting...", async () =>
        {
            if (DeleteTag.Run(session!, tag, ask))
            {
                deleted(); // before the refresh, which can take a while
                await RefreshGridAsync(force: false);
            }
        });
    }

    private void ClearTags_Click(object sender, RoutedEventArgs e)
    {
        filter.Tags.Clear();
        ShowPickedTags();
        TagPopup.IsOpen = false;
    }

    /// <summary>A picked tag next to the Tags button; a click lets go of it.</summary>
    private Button PickedTag(AppTag tag)
    {
        var b = new Button
        {
            Style = (Style)FindResource("TagButton"),
            DataContext = tag,
            Content = $"{tag.Text}  ×",
            Padding = new Thickness(9, 5, 9, 5),
            MaxWidth = double.PositiveInfinity, // a cut-off text would lose its ×
            ToolTip = "Click to stop filtering by this tag",
        };
        System.Windows.Automation.AutomationProperties.SetName(b, $"Stop filtering by {tag.Text}");
        b.Click += (_, _) => ToggleTag(tag);
        return b;
    }

    /// <summary>A tag in a row filters by it too.</summary>
    private void RowTag_Click(object sender, RoutedEventArgs e)
    {
        tagClicked = true;
        ToggleTag((AppTag)((FrameworkElement)sender).DataContext);
    }

    /// <summary>After a click on a tag another row may be under the mouse: a second quick click must not update it.</summary>
    private void Grid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount == 1)
        {
            tagClicked = false;
        }
        else if (tagClicked)
        {
            e.Handled = true;
        }
    }

    private async void Grid_MouseDoubleClick(object sender, MouseButtonEventArgs e)
    {
        // a double-click on a column header, the scroll bar or a row's Update button is not an update
        if (Selected is not null && Under<DataGridRow>(e.OriginalSource) is not null && Under<Button>(e.OriginalSource) is null)
        {
            await UpdateSelectedAsync();
        }
    }

    // K-04: right-click selects the row under the mouse, then the menu opens
    private void Grid_PreviewMouseRightButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (Under<DataGridRow>(e.OriginalSource) is DataGridRow row)
        {
            row.IsSelected = true;
            menuTag = Under<Button>(e.OriginalSource)?.DataContext as AppTag;
        }
    }

    /// <summary>The nearest <typeparamref name="T"/> that holds what was clicked.</summary>
    private static T? Under<T>(object source)
        where T : DependencyObject
    {
        DependencyObject? d = source as DependencyObject;
        while (d is not null and not T)
        {
            d = d is Visual or System.Windows.Media.Media3D.Visual3D ? VisualTreeHelper.GetParent(d) : null;
        }

        return d as T;
    }

    /// <summary>The button at the end of a row: opens the right-click menu below it.</summary>
    private void RowMore_Click(object sender, RoutedEventArgs e)
    {
        if (busy || sender is not Button { DataContext: AppRow r } button)
        {
            return;
        }

        Grid.SelectedItem = r;
        rowMenu.Open(button);
    }

    private async void RowMenu_Opened(object sender, RoutedEventArgs e)
    {
        AppRow? r = RequireSelected();
        Visibility show = r is not null && r.Self ? Visibility.Visible : Visibility.Collapsed;
        GoldSep.Visibility = show;
        GoldItem.Visibility = show;
        GoldItem.IsChecked = session?.Settings.GoldSelf ?? true;
        TagColorItem.Tag = menuTag;
        TagColorItem.Visibility = menuTag is null ? Visibility.Collapsed : Visibility.Visible;
        TagColorItem.Header = $"Change color of {menuTag?.Text.Replace("_", "__", StringComparison.Ordinal)}..."; // one _ marks a shortcut key
        menuTag = null;
        PageItem.Header = r?.Status == Statuses.CantTrack ? "Open page" : "Open release page";
        ShowSkipItem(r);
        ShowPauseItem(r);
        await ShowUndoItemAsync(r);
    }

    /// <summary>One item: skips the update the row shows, or stops skipping it. Hidden when there is neither.</summary>
    private void ShowSkipItem(AppRow? r)
    {
        bool skipped = r?.Status == Statuses.Skipped;
        SkipItem.Visibility = skipped || r?.Status == Statuses.Update ? Visibility.Visible : Visibility.Collapsed;
        if (r is null)
        {
            return;
        }

        string? why = skipped ? null : SkippedVersion.CannotSkip(r.Entry, r.LatestTag);
        SkipItem.Header = skipped ? "Stop skipping" : "Skip this version";
        SkipItem.IsEnabled = why is null;
        SkipItem.ToolTip = why ?? (skipped ? $"Offer {r.LatestTag} as an update again" : $"Don't offer {r.LatestTag}. The next version shows as UPDATE again.");
    }

    /// <summary>One item: pauses the app's updates, or resumes them.</summary>
    private void ShowPauseItem(AppRow? r)
    {
        PauseItem.Visibility = r is not null && RowActions.CanPause(r) ? Visibility.Visible : Visibility.Collapsed;
        bool paused = r?.Entry.Paused == true;
        PauseItem.Header = paused ? "Resume updates" : "Pause updates";
        PauseItem.ToolTip = paused ? "Offer new versions of this app again" : "Stay on the version you have. No new version is offered until you resume updates.";
    }

    /// <summary>Off until the backups were looked at, which happens away from the window's thread.</summary>
    private async Task ShowUndoItemAsync(AppRow? r)
    {
        UndoItem.IsEnabled = false;
        UndoItem.ToolTip = null;
        if (r is null)
        {
            return;
        }

        (UndoUpdate? undo, string whyNot) = await Task.Run(() => (UndoUpdate.Find(r.Entry, out string why), why));
        if (ReferenceEquals(r, Selected))
        {
            UndoItem.IsEnabled = undo is not null;
            UndoItem.ToolTip = undo is null ? whyNot : $"Go back from {undo.Versions.To} to {undo.Versions.From}, from the backup made before the update";
        }
    }

    private async void MenuSkip_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null || RequireSelected() is not AppRow r)
        {
            return;
        }

        AppSession s = session;
        await RunBusyAsync("Saving...", async () =>
        {
            if (r.Status == Statuses.Skipped ? RowActions.StopSkipping(r, s) : RowActions.Skip(r, s))
            {
                await RefreshGridAsync(force: false);
            }
        });
    }

    private async void MenuPause_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null || RequireSelected() is not AppRow r)
        {
            return;
        }

        AppSession s = session;
        await RunBusyAsync("Saving...", async () =>
        {
            if (RowActions.PauseOrResume(r, s))
            {
                await RefreshGridAsync(force: false);
            }
        });
    }

    private async void MenuUndo_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null || RequireSelected() is not AppRow r)
        {
            return;
        }

        await RunBusyAsync($"Undoing the update of {r.App}...", () => RunUpdateAsync((u, _) =>
        {
            u.Undo(r);
            return Task.CompletedTask;
        }));
    }

    private async void MenuEdit_Click(object sender, RoutedEventArgs e)
    {
        if (busy || session is null || RequireSelected() is not AppRow r)
        {
            return;
        }

        if (EditWindow.Run(this, session, r))
        {
            await RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));
        }
    }

    private void TagColor_Click(object sender, RoutedEventArgs e)
    {
        if (!busy && TagColorItem.Tag is AppTag tag)
        {
            TagColors.Current.Change(this, tag);
        }
    }

    private void MenuPage_Click(object sender, RoutedEventArgs e) => Quick(r => RowActions.OpenPage(r, shell, log));

    private void MenuFolder_Click(object sender, RoutedEventArgs e) => Quick(r => RowActions.OpenFolder(r, shell, log));

    private async void MenuRemove_Click(object sender, RoutedEventArgs e) => await RemoveSelectedAsync();

    private void GoldItem_Click(object sender, RoutedEventArgs e) => Quick(_ =>
    {
        if (session is not null)
        {
            RowActions.SetGold(session, GoldItem.IsChecked);
            RefreshView();
        }
    });

    private async void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F5)
        {
            e.Handled = true;
            await RunBusyAsync("Checking...", () => RefreshGridAsync(force: false));
        }
        else if (e.Key == Key.Delete && Grid.IsKeyboardFocusWithin)
        {
            e.Handled = true;
            await RemoveSelectedAsync();
        }
    }
}
