using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Get apps: tick apps from the built-in list, then Install fetches them one after another. Nothing is
/// looked up or downloaded before that. The window stays open, so each row can say how it went.
/// </summary>
public partial class GetAppsWindow : BoxWindow
{
    private const int StepLines = 4;

    private readonly GetApps get;
    private readonly WindowLog log;
    private readonly IShell shell;
    private readonly List<GetAppsItem> items;
    private readonly ObservableCollection<LogLine> steps = [];
    private CancellationTokenSource? work;
    private int installed;

    private GetAppsWindow(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats)
    {
        InitializeComponent();
        Over(owner);
        this.log = log;
        this.shell = shell;
        get = session.GetApps(new WindowPrompts(this, log), shell, threats, new StepLog(this));
        items = [.. get.Rows().Select(r => new GetAppsItem(r))];
        Apps.ItemsSource = items;
        Steps.ItemsSource = steps;
        FolderNote.Text = $"Installs the latest release into {session.InstallRoot}";
        ContentRendered += (_, _) => SearchBox.Focus();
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
        List<GetAppsItem> found = [.. items.Where(i => GetApps.Matches(i.Row.App, SearchBox.Text))];
        Apps.ItemsSource = found;
        Nothing.Visibility = When(found.Count == 0);
        Scroll.ScrollToTop();
    }

    /// <summary>Not Click, which a screen reader's toggle doesn't raise. The row may not have the new value yet.</summary>
    private void Tick_Changed(object sender, RoutedEventArgs e)
    {
        if (sender is CheckBox { DataContext: GetAppsItem item } box)
        {
            item.Ticked = box.IsChecked == true;
            ShowCount();
        }
    }

    /// <summary>Counts ticks the search hides too, so the button always says what it will install.</summary>
    private void ShowCount()
    {
        int n = items.Count(i => i.CanTick && i.Ticked);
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
        GetAppsItem[] todo = [.. items.Where(i => i.CanTick && i.Ticked)];
        if (work is not null || todo.Length == 0)
        {
            return;
        }

        DoubleClickGuard.ButtonPressed(); // a question may open under the mouse
        using var mine = new CancellationTokenSource();
        work = mine;
        SearchBox.Text = "";
        Apps.IsEnabled = false;
        CancelButton.Content = "Cancel";
        GoButton.IsEnabled = false;
        FolderNote.Visibility = Visibility.Collapsed;
        ProgressText.Visibility = Visibility.Visible;
        foreach (GetAppsItem i in todo)
        {
            i.Show("Waiting", Palette.Muted);
        }

        try
        {
            foreach (GetAppsItem i in todo)
            {
                if (mine.IsCancellationRequested)
                {
                    i.Show("", Palette.Muted);
                    continue;
                }

                steps.Clear();
                ProgressText.Text = "";
                log.StartPromptContext();
                i.Show("Installing...", Palette.Amber);
                GetResult r = await Task.Run(() => get.InstallAsync(i.Row.App, mine.Token));
                if (r.Added is not null)
                {
                    installed++;
                    i.Installed();
                }
                else if (r.Problem.Length > 0)
                {
                    i.Show("Not installed", Palette.Red, r.Problem);
                }
                else
                {
                    i.Show("", Palette.Muted);
                }
            }
        }
        finally
        {
            work = null;
            Apps.IsEnabled = true;
            ProgressText.Visibility = Visibility.Collapsed;
            CancelButton.Content = installed > 0 ? "Close" : "Cancel";
            ShowCount();
        }
    }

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
internal sealed class GetAppsItem(GetRow row) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public GetRow Row { get; } = row;

    public string Name => Row.App.Name;

    public string About => Row.App.About;

    public string Page => Row.App.Page;

    public bool OpensPage => Row.State == GetState.Page;

    public bool CanTick { get; private set; } = row.State == GetState.Ready;

    public bool Ticked { get; set; }

    public string State { get; private set; } = row.State is GetState.Listed or GetState.OnThisPc ? row.Note : "";

    public Brush StateBrush { get; private set; } = row.State == GetState.Listed ? Palette.Green : Palette.Muted;

    public string Note { get; private set; } = row.State == GetState.Page ? row.Note : "";

    public Brush NoteBrush { get; private set; } = Palette.Muted;

    public void Show(string state, Brush brush, string problem = "")
    {
        State = state;
        StateBrush = brush;
        Note = problem;
        NoteBrush = Palette.Amber;
        Changed();
    }

    public void Installed()
    {
        CanTick = Ticked = false;
        Show("Installed", Palette.Green);
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(null));
}
