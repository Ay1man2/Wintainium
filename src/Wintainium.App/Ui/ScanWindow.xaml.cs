using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Microsoft.Win32;
using Wintainium.Core.Install;
using Wintainium.Core.Scan;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>Find apps you already have (Show-ScanWindow): runs the PC scan and adds what the user ticks.</summary>
public partial class ScanWindow : Window
{
    private static readonly Brush Amber = (Brush)new BrushConverter().ConvertFromString("#F9E2AF")!;
    private static readonly Brush Card = (Brush)new BrushConverter().ConvertFromString("#1E1E2E")!;
    private static readonly Brush Field = (Brush)new BrushConverter().ConvertFromString("#313244")!;
    private static readonly Brush FieldEdge = (Brush)new BrushConverter().ConvertFromString("#45475A")!;

    private readonly AppSession session;
    private readonly IShell shell;
    private readonly List<ScanPick> others = [];
    private readonly List<string> extraRoots;
    private readonly List<(ScanPick Pick, CheckBox Check, TextBox Name, TextBlock Path, Border Border)> rows = [];
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private CancellationTokenSource? scanCancel;
    private Stopwatch scanClock = new();
    private int hidden;
    private bool settingCheck;

    private ScanWindow(Window owner, AppSession session, IShell shell, List<string> extraRoots)
    {
        InitializeComponent();
        Owner = owner;
        Icon = owner.Icon;
        this.session = session;
        this.shell = shell;
        this.extraRoots = extraRoots;
        timer.Tick += (_, _) => ShowScanning();
        ContentRendered += async (_, _) => await StartScanAsync();
        Closing += (_, _) => scanCancel?.Cancel(); // closing stops the scan (C-01)
    }

    public int Added { get; private set; }

    private void ShowScanning()
    {
        SStatus.Text = $"Scanning your PC... {(int)scanClock.Elapsed.TotalSeconds} s (usually under a minute)";
        SStatus.Foreground = Amber;
    }

    /// <summary>Opens the scan window and returns how many apps were added.</summary>
    /// <param name="extraRoots">Folders added with Scan another folder...; kept for the next scan.</param>
    public static int Run(Window owner, AppSession session, IShell shell, List<string> extraRoots)
    {
        var w = new ScanWindow(owner, session, shell, extraRoots);
        w.ShowDialog();
        return w.Added;
    }

    private async Task StartScanAsync()
    {
        if (scanCancel is not null)
        {
            return;
        }

        SList.Children.Clear();
        rows.Clear();
        others.Clear();
        while (SLinked.Children.Count > 2)
        {
            SLinked.Children.RemoveAt(2);
        }

        foreach (StackPanel group in new[] { SSites, SNoSource })
        {
            while (group.Children.Count > 1)
            {
                group.Children.RemoveAt(1);
            }

            group.Visibility = Visibility.Collapsed;
        }

        SKnown.Visibility = Visibility.Collapsed;
        SLinked.Visibility = Visibility.Collapsed;
        STabs.Visibility = Visibility.Collapsed;
        STrack.IsChecked = true;
        SFolder.IsEnabled = false;
        SHidden.IsEnabled = false;
        SAdd.IsEnabled = false;
        SExtra.Text = "";
        hidden = 0;
        SHidden.Visibility = Visibility.Collapsed;
        using var cancel = new CancellationTokenSource();
        scanCancel = cancel;
        scanClock = Stopwatch.StartNew();
        timer.Start();
        ShowScanning();
        ScanResult? res = null;
        string? why = null;
        try
        {
            res = await session.ScanAsync(extraRoots, AppContext.BaseDirectory, new SelfSetup.InstalledPrograms(), cancel.Token);
        }
        catch (OperationCanceledException)
        {
            return;
        }
#pragma warning disable CA1031 // C-08: any failure is shown in the window
        catch (Exception ex)
#pragma warning restore CA1031
        {
            why = ex.Message;
        }
        finally
        {
            timer.Stop();
            scanCancel = null;
        }

        if (!IsLoaded)
        {
            return;
        }

        SFolder.IsEnabled = true;
        SHidden.IsEnabled = true;
        if (res is null)
        {
            SStatus.Text = $"The scan didn't finish: {why ?? "no results came back"}";
            SStatus.Foreground = Palette.Red;
            return;
        }

        foreach (ScanCandidate c in res.Candidates)
        {
            var pick = new ScanPick(c);
            switch (c.Kind)
            {
                case CandidateKind.Linked:
                    AddAppRow(pick, SLinked);
                    break;
                case CandidateKind.Website or CandidateKind.Unknown:
                    others.Add(pick);
                    break;
                default:
                    AddRow(pick);
                    break;
            }
        }

        hidden = res.Hidden;
        SExtra.Text = ScanPicker.Footer(res.ModCount, extraRoots, res.LeftOut);
        UpdateSummary();
        // with nothing to show in the first list, start with the other one
        SNoTrack.IsChecked = rows.Count == 0 && others.Count > 0;
    }

    private void AddRow(ScanPick pick)
    {
        var border = new Border { Background = Card, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var check = new CheckBox { Style = (Style)FindResource("BoxTickOnly"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 5, 12, 0), IsChecked = pick.Checked };
        Grid.SetColumn(check, 0);
        var stack = new StackPanel();
        Grid.SetColumn(stack, 1);
        var nameBox = new TextBox
        {
            Text = pick.Name,
            Background = Field,
            Foreground = Palette.Default,
            BorderBrush = FieldEdge,
            CaretBrush = Palette.Default,
            Padding = new Thickness(5, 3, 5, 3),
            FontWeight = FontWeights.SemiBold,
            MaxWidth = 360,
            MinWidth = 220,
            HorizontalAlignment = HorizontalAlignment.Left,
            ToolTip = "Name shown in your list",
        };
        nameBox.TextChanged += (_, _) => pick.Name = nameBox.Text;
        stack.Children.Add(nameBox);
        TextBlock Line(string text, Brush color, double size)
        {
            var t = new TextBlock { Text = text, Foreground = color, FontSize = size, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
            stack.Children.Add(t);
            return t;
        }

        Line(pick.Candidate.From, Palette.Muted, 12);
        TextBlock path;
        if (!pick.NeedsLocate)
        {
            path = Line(pick.Exe, Palette.Dim, 11);
            if (pick.Candidate.Note.Length > 0)
            {
                Line(pick.Candidate.Note, Palette.Dim, 11);
            }
        }
        else
        {
            // needs one more step: an amber edge and an amber line that says what to do
            border.BorderBrush = Amber;
            border.BorderThickness = new Thickness(3, 0, 0, 0);
            path = Line(ScanPicker.NotFoundYet, Amber, 11);
            if (pick.Candidate.Note.Length > 0)
            {
                Line(ScanPicker.LocateNote(pick.Candidate.Note), Palette.Dim, 11);
            }

            check.ToolTip = "Pick the installed program first (this opens Locate .exe...)";
        }

        var row = (pick, check, nameBox, path, border);
        check.Checked += (_, _) =>
        {
            if (settingCheck)
            {
                return;
            }

            // ticking an entry whose program wasn't found opens the Locate picker
            if (pick.NeedsLocate && !Locate(row))
            {
                settingCheck = true;
                check.IsChecked = false;
                settingCheck = false;
            }

            pick.Checked = check.IsChecked == true;
            UpdateCount();
        };
        check.Unchecked += (_, _) =>
        {
            pick.Checked = false;
            UpdateCount();
        };

        if (pick.Candidate.Kind == CandidateKind.Download)
        {
            var buttons = new StackPanel { Margin = new Thickness(12, 0, 0, 0) };
            var locate = new Button { Style = (Style)FindResource("Primary"), Content = "Locate .exe...", ToolTip = "Pick the program you installed from this download" };
            locate.Click += (_, _) => Locate(row);
            buttons.Children.Add(locate);
            if (pick.Candidate.Key.Length > 0)
            {
                var hide = new Button
                {
                    Style = (Style)FindResource("Btn"),
                    Content = "Don't show again",
                    Margin = new Thickness(0, 6, 0, 0),
                    ToolTip = "Leave this out of future scans (Show hidden brings it back)",
                };
                hide.Click += (_, _) => Hide(row);
                buttons.Children.Add(hide);
            }

            Grid.SetColumn(buttons, 2);
            grid.Children.Add(buttons);
        }

        grid.Children.Add(check);
        grid.Children.Add(stack);
        border.Child = grid;
        SList.Children.Add(border);
        rows.Add(row);
    }

    /// <summary>Shows one of the two lists. The apps without a source can be a hundred rows, so they are made when they are first shown.</summary>
    private void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (!IsInitialized)
        {
            return;
        }

        bool cant = SNoTrack.IsChecked == true;
        if (cant && SSites.Children.Count + SNoSource.Children.Count == 2)
        {
            foreach (ScanPick p in others)
            {
                StackPanel group = p.Candidate.Kind == CandidateKind.Website ? SSites : SNoSource;
                group.Visibility = Visibility.Visible;
                AddAppRow(p, group);
            }
        }

        STrackPage.Visibility = cant ? Visibility.Collapsed : Visibility.Visible;
        SNoTrackPage.Visibility = cant ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>
    /// X-39: an installed app without a source Wintainium knows. Its own link is shown to look at and to
    /// accept, or one can be pasted. Nothing is ticked and nothing is asked on the network before that.
    /// </summary>
    private void AddAppRow(ScanPick pick, StackPanel list)
    {
        ScanCandidate c = pick.Candidate;
        var border = new Border { Background = Card, CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8, 10, 8), Margin = new Thickness(0, 0, 0, 6) };
        var grid = new Grid();
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        // a row of one line is level with its button
        int top = c.Link.Length > 0 ? 0 : 6;
        var check = new CheckBox { Style = (Style)FindResource("BoxTickOnly"), VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, top + 1, 12, 0) };
        System.Windows.Automation.AutomationProperties.SetName(check, c.Name);
        var stack = new StackPanel { Margin = new Thickness(0, top, 0, 0) };
        Grid.SetColumn(stack, 1);
        // their buttons go below the text, so a long link keeps its line
        bool below = c.Kind == CandidateKind.Linked;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Margin = below ? new Thickness(-8, 8, 0, 0) : new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
        Grid.SetColumn(buttons, 2);

        TextBlock Line(string text, Brush color)
        {
            var t = new TextBlock { Text = text, Foreground = color, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0), Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed };
            stack.Children.Add(t);
            return t;
        }

        static void Say(TextBlock line, string text, Brush color)
        {
            line.Text = text;
            line.Foreground = color;
            line.Visibility = text.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        }

        Button Add(string text, string style, string tip, RoutedEventHandler click)
        {
            var b = new Button { Style = (Style)FindResource(style), Content = text, ToolTip = tip, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Top };
            b.Click += click;
            buttons.Children.Add(b);
            return b;
        }

        var title = new TextBlock { TextWrapping = TextWrapping.Wrap };
        title.Inlines.Add(new System.Windows.Documents.Run(c.Name) { FontWeight = FontWeights.SemiBold });
        title.Inlines.Add(new System.Windows.Documents.Run("   " + (c.Version.Length > 0 ? c.Version : "version unknown")) { Foreground = Palette.Muted });
        title.ToolTip = string.Join("\n", new[] { c.Publisher, c.Exe }.Where(t => t.Length > 0)) is { Length: > 0 } tip ? tip : null;
        stack.Children.Add(title);
        TextBlock from = Line(c.Link.Length > 0 ? $"{c.From}: {c.Link}" : "", Palette.Muted);
        TextBlock result = Line("", Palette.Muted);

        // the box to paste a link into, shown by Add link...
        var linkBox = new TextBox { Style = (Style)FindResource("BoxInput"), VerticalContentAlignment = VerticalAlignment.Center };
        System.Windows.Automation.AutomationProperties.SetName(linkBox, "Link for " + c.Name);
        var useTyped = new Button { Style = (Style)FindResource("Primary"), Content = "Use this link", Margin = new Thickness(8, 0, 0, 0) };
        DockPanel.SetDock(useTyped, Dock.Right);
        var typed = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Visibility = Visibility.Collapsed };
        typed.Children.Add(useTyped);
        typed.Children.Add(linkBox);
        stack.Children.Add(typed);

        string page = c.Link;
        Button? addLink = null;
        Button? hide = null;
        Button? open = null;
        var row = (pick, check, linkBox, from, border);

        void Tick(bool on)
        {
            settingCheck = true;
            check.IsChecked = on;
            settingCheck = false;
            pick.Checked = on;
            UpdateCount();
        }

        // the program is asked for when Windows didn't say which it is
        bool HasProgram()
        {
            if (!pick.NeedsLocate)
            {
                return true;
            }

            if (PickProgram(pick.Name) is not string exe)
            {
                return false;
            }

            pick.Locate(exe);
            return true;
        }

        // selects the app when its program is known, and says what it will do, or what is missing
        void TickIfComplete()
        {
            bool complete = HasProgram();
            string text = pick.Link is LinkCheck link ? ScanPicker.LinkResult(link) : ScanPicker.CantTrackNote;
            Say(result, complete ? text : $"{text}\n{ScanPicker.ProgramNeeded}", complete && !pick.CantTrack ? Palette.Green : Amber);
            Tick(complete);
        }

        async Task UseAsync(string link)
        {
            grid.IsEnabled = false;
            Say(result, "Checking that page for releases...", Amber);
            LinkCheck got;
            try
            {
                got = await session.CheckLinkAsync(link, CancellationToken.None);
            }
            finally
            {
                grid.IsEnabled = true;
            }

            if (!grid.IsLoaded)
            {
                return;
            }

            if (got.Problem.Length > 0)
            {
                Say(result, got.Problem, Palette.Red);
                Tick(false);
                addLink!.Visibility = Visibility.Visible; // another page may be the right one
                if (typed.IsVisible)
                {
                    linkBox.Focus();
                }

                return;
            }

            page = got.Page;
            pick.Use(got);
            Say(from, $"{(link == c.Link ? c.From : "Your link")}: {page}", Palette.Muted);
            typed.Visibility = Visibility.Collapsed;
            foreach (Button? b in new[] { addLink, hide })
            {
                if (b is not null)
                {
                    b.Visibility = Visibility.Collapsed;
                }
            }

            if (open is not null)
            {
                open.Visibility = Visibility.Visible;
            }

            TickIfComplete();
            check.Focus();
        }

        void ShowLinkBox()
        {
            typed.Visibility = Visibility.Visible;
            linkBox.Focus();
        }

        open = Add("Open page", "Btn", "Look at the page in your browser", (_, _) => WebPage.Open(page, shell, session.Log));
        open.Visibility = page.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (c.Kind == CandidateKind.Linked)
        {
            hide = Add("Don't show again", "Btn", "Leave this out of future scans (Show hidden brings it back)", (_, _) => Hide(row));
        }

        addLink = Add("Add link...", "Btn", "Paste the app's GitHub, GitLab, Codeberg or itch.io page", (_, _) => ShowLinkBox());
        addLink.Visibility = c.Kind == CandidateKind.Linked ? Visibility.Collapsed : Visibility.Visible;

        useTyped.Click += async (_, _) => await UseAsync(linkBox.Text);
        linkBox.KeyDown += async (_, e) =>
        {
            if (e.Key == System.Windows.Input.Key.Enter)
            {
                e.Handled = true;
                await UseAsync(linkBox.Text);
            }
        };
        check.Checked += async (_, _) =>
        {
            if (settingCheck)
            {
                return;
            }

            // ticking accepts the link shown, which is checked first; without a link it asks for one
            if (pick.NeedsLink)
            {
                Tick(false);
                if (c.Kind == CandidateKind.Linked)
                {
                    await UseAsync(c.Link);
                }
                else
                {
                    ShowLinkBox();
                }

                return;
            }

            TickIfComplete();
        };
        check.Unchecked += (_, _) =>
        {
            if (!settingCheck)
            {
                pick.Checked = false;
                UpdateCount();
            }
        };

        grid.Children.Add(check);
        grid.Children.Add(stack);
        (below ? (Panel)stack : grid).Children.Add(buttons);
        border.Child = grid;
        list.Children.Add(border);
        rows.Add(row);
    }

    private string? PickProgram(string app)
    {
        var d = new OpenFileDialog
        {
            Title = $"Where is {app} installed? Pick its program (.exe)",
            Filter = "Programs (*.exe)|*.exe|All files (*.*)|*.*",
        };
        return d.ShowDialog(this) == true ? d.FileName : null;
    }

    /// <summary>Asks where a downloaded app was installed; true once a program is picked (Invoke-ScanLocate).</summary>
    private bool Locate((ScanPick Pick, CheckBox Check, TextBox Name, TextBlock Path, Border Border) r)
    {
        if (PickProgram(r.Name.Text) is not string exe)
        {
            return false;
        }

        r.Pick.Locate(exe);
        r.Path.Text = exe;
        r.Path.Foreground = Palette.Dim;
        r.Border.BorderThickness = new Thickness(0);
        r.Check.ToolTip = null;
        settingCheck = true;
        r.Check.IsChecked = true;
        settingCheck = false;
        UpdateSummary();
        return true;
    }

    private void Hide((ScanPick Pick, CheckBox Check, TextBox Name, TextBlock Path, Border Border) r)
    {
        ScanPicker.Hide(r.Pick, session.Settings);
        ((Panel)r.Border.Parent).Children.Remove(r.Border);
        rows.Remove(r);
        hidden++;
        UpdateSummary();
    }

    private void UpdateSummary()
    {
        // apps without a source get their rows late, so they are counted from their own list
        ScanPick[] track = [.. rows.Select(r => r.Pick).Except(others)];
        (string text, bool good) = ScanPicker.Summary([.. track, .. others]);
        STabs.Visibility = track.Length + others.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        STrack.Content = ScanPicker.TrackLabel(track.Length);
        SNoTrack.Content = ScanPicker.CantTrackLabel(others.Count);
        SKnown.Visibility = track.Any(p => p.Candidate.Kind != CandidateKind.Linked) ? Visibility.Visible : Visibility.Collapsed;
        SLinked.Visibility = rows.Exists(r => r.Pick.Candidate.Kind == CandidateKind.Linked) ? Visibility.Visible : Visibility.Collapsed;
        SStatus.Text = text;
        SStatus.Foreground = good ? Palette.Green : Amber;
        SHidden.Visibility = hidden > 0 ? Visibility.Visible : Visibility.Collapsed;
        SHidden.Content = $"Show hidden ({hidden})";
        UpdateCount();
    }

    private void UpdateCount()
    {
        int n = rows.Count(r => r.Pick.Checked);
        SAdd.Content = ScanPicker.AddLabel(n);
        SAdd.IsEnabled = n > 0 && scanCancel is null;
    }

    private void SAdd_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Added += ScanPicker.AddSelected(rows.Select(r => r.Pick), session.List, session.Log);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // nothing was added; the window stays open so the user can try again
            SStatus.Text = $"Could not save the app list: {ex.Message}";
            SStatus.Foreground = Palette.Red;
            return;
        }

        Close();
    }

    private async void SHidden_Click(object sender, RoutedEventArgs e)
    {
        ScanPicker.ShowHidden(session.Settings);
        await StartScanAsync();
    }

    private async void SFolder_Click(object sender, RoutedEventArgs e)
    {
        var d = new OpenFolderDialog { Title = "Pick a folder where you keep apps, emulators or games" };
        if (d.ShowDialog(this) == true && !extraRoots.Contains(d.FolderName))
        {
            extraRoots.Add(d.FolderName);
            await StartScanAsync();
        }
    }

    private void SClose_Click(object sender, RoutedEventArgs e) => Close();
}
