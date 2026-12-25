using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Add app in one window: a link, then a summary with every answer filled in. Install takes it as it
/// is; Edit opens the answers as fields. Nothing is downloaded or saved before Install (or Add) is pressed.
/// </summary>
public partial class AddWindow : BoxWindow
{
    private const int StepLines = 5;

    /// <summary>About the height with every field open; the window grows down to it, and with notes a little past it.</summary>
    private const double FullHeight = 660;

    private readonly AddApp add;
    private readonly WindowLog log;
    private readonly ObservableCollection<LogLine> steps = [];
    private AddPlan? plan;
    private string? offer;
    private CancellationTokenSource? lookup;
    private CancellationTokenSource? work;
    private int checks;
    private bool filling;
    private AppEntry? added;

    private AddWindow(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats)
    {
        InitializeComponent();
        Over(owner);
        LeaveRoomBelow(owner);
        this.log = log;
        add = session.AddApp(new WindowPrompts(this, log), shell, threats, new StepLog(this));
        Steps.ItemsSource = steps;
        DataObject.AddPastingHandler(LinkBox, (_, _) => Dispatcher.BeginInvoke(LookUpIfLink));
        ContentRendered += (_, _) => LinkBox.Focus();
        Activated += (_, _) => ShowOffer(); // a link copied while this window is open is offered too
        SizeChanged += (_, _) => KeepOnScreen();
        Closing += Window_Closing;
    }

    /// <summary>Opens the window. Returns the added entry, or null when nothing was added.</summary>
    public static AppEntry? Run(Window owner, AppSession session, WindowLog log, IShell shell, IThreatInfo threats)
    {
        var w = new AddWindow(owner, session, log, shell, threats);
        w.ShowDialog();
        return w.added;
    }

    /// <summary>
    /// The window starts small and grows down as the summary and fields appear, so it opens where its
    /// full height is centred on the main window, never above that window's top and on the same screen.
    /// </summary>
    private void LeaveRoomBelow(Window owner)
    {
        DpiScale dpi = VisualTreeHelper.GetDpi(owner);
        Point corner = owner.PointToScreen(default);
        double ownerTop = corner.Y / dpi.DpiScaleY;
        double left = (corner.X / dpi.DpiScaleX) + ((owner.ActualWidth - Width) / 2);
        Rect screen = ScreenArea.Of(owner);
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = Math.Max(screen.Left, Math.Min(screen.Right - Width, left));
        Top = Math.Max(screen.Top, Math.Min(screen.Bottom - FullHeight, Math.Max(ownerTop, ownerTop + ((owner.ActualHeight - FullHeight) / 2))));
    }

    /// <summary>Growing past the bottom of its screen moves the window up; taller than the screen, its fields scroll. The buttons stay in view.</summary>
    private void KeepOnScreen()
    {
        Rect screen = ScreenArea.Of(this);
        MaxHeight = screen.Height;
        if (Top + ActualHeight > screen.Bottom)
        {
            Top = Math.Max(screen.Top, screen.Bottom - ActualHeight);
        }
    }

    // ---- the link ----

    /// <summary>Offers a link that is on the clipboard. It is only used when the button is clicked.</summary>
    private void ShowOffer()
    {
        offer = null;
        try
        {
            offer = Clipboard.ContainsText() ? AddApp.LinkIn(Clipboard.GetText()) : null;
        }
        catch (ExternalException)
        {
            // another program holds the clipboard: nothing to offer
        }

        bool show = offer is not null && work is null && offer != LinkBox.Text.Trim();
        OfferText.Text = show ? $"Use the copied link: {offer}" : "";
        OfferButton.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
    }

    private async void Offer_Click(object sender, RoutedEventArgs e)
    {
        if (offer is not null)
        {
            await UseLinkAsync(offer);
        }
    }

    private async void Find_Click(object sender, RoutedEventArgs e) => await LookUpAsync();

    private async void LinkBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || e.IsRepeat)
        {
            return;
        }

        e.Handled = true;
        if (plan is null)
        {
            await LookUpAsync();
        }
        else if (GoButton.IsEnabled)
        {
            // Enter right after pasting must not install: it only moves on to the button
            GoButton.Focus();
        }
    }

    private void LinkBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        // the summary belongs to the link it was looked up for
        lookup?.Cancel();
        plan = null;
        steps.Clear();
        ShowPlan();
        Say("", Palette.Muted);
        ShowOffer();
    }

    private async void LookUpIfLink()
    {
        if (plan is null && AddApp.ParseSource(LinkBox.Text) is not null)
        {
            await LookUpAsync();
        }
    }

    private void Window_PreviewDragOver(object sender, DragEventArgs e)
    {
        e.Effects = work is null && DroppedLink(e) is not null ? e.AllowedEffects & (DragDropEffects.Copy | DragDropEffects.Link) : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Window_PreviewDrop(object sender, DragEventArgs e)
    {
        e.Handled = true;
        if (work is null && DroppedLink(e) is string link)
        {
            await UseLinkAsync(link);
        }
    }

    private static string? DroppedLink(DragEventArgs e)
    {
        try
        {
            return AddApp.LinkIn(e.Data.GetData(DataFormats.UnicodeText, autoConvert: true) as string);
        }
        catch (ExternalException)
        {
            return null;
        }
    }

    private async Task UseLinkAsync(string link)
    {
        LinkBox.Text = link;
        LinkBox.CaretIndex = link.Length;
        await LookUpAsync();
    }

    private async Task LookUpAsync()
    {
        AddSource? source = AddApp.ParseSource(LinkBox.Text);
        if (source is null)
        {
            Say(
                LinkBox.Text.Trim().Length == 0
                    ? "Paste a link first."
                    : AddApp.WhyNotFollowed(LinkBox.Text)
                        ?? "That doesn't look like a link Wintainium can follow. Open the app's page on GitHub, GitLab, Codeberg, itch.io or Modrinth and copy its address.",
                Palette.Amber);
            LinkBox.Focus();
            return;
        }

        AddPlan? found = null;
        if (await LookingUpAsync(async c => found = await add.PlanAsync(source, cancel: c)))
        {
            plan = found;

            // an itch.io game needs its program, so the fields are open from the start
            ShowPlan(edit: plan!.InstalledOnly);
            await CheckAsync();
        }
    }

    /// <summary>Runs a lookup off the window's thread. False when a newer one, a changed link or closing took over.</summary>
    private async Task<bool> LookingUpAsync(Func<CancellationToken, Task> run)
    {
        lookup?.Cancel();
        using var mine = new CancellationTokenSource();
        lookup = mine;
        checks++; // an earlier check's answer no longer counts
        GoButton.IsEnabled = false;
        Say("Looking up the latest release...", Palette.Muted);
        try
        {
            await Task.Run(() => run(mine.Token), mine.Token);
            return lookup == mine && !mine.IsCancellationRequested;
        }
        catch (OperationCanceledException) when (mine.IsCancellationRequested)
        {
            return false;
        }
#pragma warning disable CA1031 // every error ends up in the window and the log
        catch (Exception ex)
#pragma warning restore CA1031
        {
            log.Write($"Error: {ex.Message}", LogColor.Red);
            if (lookup == mine)
            {
                Say(ex.Message, Palette.Red);
            }

            return false;
        }
        finally
        {
            if (lookup == mine)
            {
                lookup = null;
            }
        }
    }

    // ---- the summary and its fields ----

    private void Edit_Click(object sender, RoutedEventArgs e)
    {
        ShowPlan(edit: true);
        NameBox.Focus();
        NameBox.SelectAll();
    }

    /// <summary>Shows the plan's answers, as a summary or as fields.</summary>
    private void ShowPlan(bool edit = false)
    {
        AddPlan? p = plan;
        Card.Visibility = p is null ? Visibility.Collapsed : Visibility.Visible;
        if (p is null)
        {
            GoButton.IsEnabled = false;
            return;
        }

        filling = true;
        try
        {
            SummaryPanel.Visibility = When(!edit);
            EditPanel.Visibility = When(edit);
            ReleaseInfo? r = p.Release.Latest;
            ModPlan? mod = p.Mod;
            string date = r?.Date is DateTime d ? $"  (released {d.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)})" : "";
            string version = r is null ? "" : r.Tag + date;

            SName.Text = p.AppName;
            InstallSummary.Visibility = When(r is not null || mod is not null);
            SVersionHead.Visibility = SVersion.Visibility = SFileHead.Visibility = When(r is not null);
            string made = mod is null ? "" : Modrinth.MadeFor(mod.GameVersion, mod.Loader);
            SMade.Text = made;
            MadePanel.Visibility = When(mod is not null);
            // while an instance still has to be picked, the version shown would only be a guess
            SMadeHead.Visibility = SMadePanel.Visibility = When(mod is not null && (r is not null || mod.Fitting.Count == 0));
            SPickLoader.Visibility = When(mod is { NeedsLoader: true, Loader.Length: 0, Loaders.Count: > 0, Fitting.Count: 0 });
            EGame.Content = mod is null ? "" : $"Minecraft {mod.GameVersion}...";
            ELoader.Content = mod is null ? "" : mod.Loader.Length > 0 ? $"{Modrinth.LoaderName(mod.Loader)}..." : "Choose mod loader...";
            ELoader.Visibility = When(mod is { NeedsLoader: true, Loaders.Count: > 0 });
            SPickPlace.Visibility = EPickPlace.Visibility = When(mod is not null);
            SPickPlace.Content = EPickPlace.Content = mod?.Instances.Count > 0 ? "Choose Prism instance..." : "Choose folder...";
            EPickPlace.Visibility = When(mod?.Instances.Count > 0); // Browse is there already
            AskMain.Visibility = PackCheck.Visibility = When(mod is null);
            EPickFile.Visibility = When(mod is null);
            BrowseExe.Content = mod is null ? "Pick program..." : "Pick file...";
            SVersion.Text = version;
            SFile.Text = p.File?.Name ?? "";
            SFile.Visibility = When(p.File is not null);
            SPickFile.Visibility = When(p.File is null && p.Release.Files.Count > 0);
            SFolder.Text = Place(p);
            SFolder.Visibility = When(SFolder.Text.Length > 0);

            EVersion.Text = r is null ? "" : $"Latest version: {version}";
            EVersion.Visibility = When(r is not null);
            NameBox.Text = p.Name.Length > 0 ? p.Name : p.Source.ShortName;
            PreCheck.IsChecked = p.Prerelease;
            PreCheck.Visibility = When(p.Source.Source == "github" || mod is not null);
            HavePanel.Visibility = When(!p.InstalledOnly);
            InstallNow.IsChecked = !p.AlreadyInstalled;
            HaveIt.IsChecked = p.AlreadyInstalled;
            InstallFields.Visibility = When(!p.AlreadyInstalled);
            HaveFields.Visibility = When(p.AlreadyInstalled);
            FolderBox.Text = p.Folder;
            EFile.Text = p.File?.Name ?? (r is null ? "No release found" : p.Release.Files.Count > 0 ? "Not picked yet" : "No Windows download");
            EPickFile.IsEnabled = p.Release.Files.Count > 1;
            AskMain.IsChecked = p.AskMainProgram;
            PackCheck.IsChecked = p.PackWithoutProgram;
            HaveHead.Text = p.InstalledOnly ? "The game's .exe on this PC" : mod is not null ? "The file in your game's folder" : "The app's .exe, or a mod's folder";
            HaveBox.Text = p.InstalledPath;
            BrowseMod.Visibility = When(!p.InstalledOnly && mod is null);
            IsLatest.IsChecked = p.FolderIsLatest;
            IsLatest.Content = r is null ? "" : $"This folder has the latest release ({r.Tag})";
            IsLatest.Visibility = Visibility.Collapsed;
            GoButton.Content = p.AlreadyInstalled ? "Add" : "Install";
        }
        finally
        {
            filling = false;
        }
    }

    /// <summary>
    /// Checks the answers (files and folders are looked at off the window's thread) and says what is
    /// missing or worth knowing. Only the newest check counts.
    /// </summary>
    private async Task CheckAsync()
    {
        if (plan is not AddPlan p || lookup is not null)
        {
            return;
        }

        int mine = ++checks;
        (string? missing, bool folder, bool inUse, string? listed) = await Task.Run(() =>
            (p.Missing(), p.AlreadyInstalled && p.IsFolder, !p.AlreadyInstalled && p.FolderInUse, add.AlreadyListed(p)));
        if (mine != checks || work is not null)
        {
            return;
        }

        GoButton.IsEnabled = missing is null;
        IsLatest.Visibility = When(folder && p.Release.Latest is not null);
        Say(string.Join("\n", new[]
        {
            missing,
            listed is null ? null : $"{listed} is already in your list. This adds another entry.",
            missing is null && !p.AlreadyInstalled && p.Mod?.Needs(p.Prerelease) is { Length: > 0 } needs ? $"Works only together with: {needs}. Add it the same way if you don't have it yet." : null,
            missing is null && inUse ? "The install folder already has files in it. You will be asked before anything is replaced." : null,
        }.Where(t => t is not null)), Palette.Amber);
    }

    /// <summary>Shows a message: under the link while there is no summary yet, else under the summary.</summary>
    private void Say(string text, Brush brush)
    {
        bool top = Card.Visibility != Visibility.Visible;
        LinkNote.Text = top ? text : "";
        Note.Text = top ? "" : text;
        LinkNote.Foreground = Note.Foreground = brush;
    }

    /// <summary>A field was changed by the person: keep the answer, then check again.</summary>
    private async void Changed(Action<AddPlan> keep)
    {
        if (!filling && plan is AddPlan p)
        {
            keep(p);
            steps.Clear();
            await CheckAsync();
        }
    }

    private void NameBox_TextChanged(object sender, TextChangedEventArgs e) => Changed(p =>
    {
        p.Name = NameBox.Text;
        if (p.InstallDir.Length == 0)
        {
            // the default folder follows the name
            filling = true;
            FolderBox.Text = p.Folder;
            filling = false;
        }
    });

    private void FolderBox_TextChanged(object sender, TextChangedEventArgs e) => Changed(p =>
        p.InstallDir = FolderBox.Text == p.DefaultFolder ? "" : FolderBox.Text);

    private void HaveBox_TextChanged(object sender, TextChangedEventArgs e) => Changed(p => p.InstalledPath = HaveBox.Text);

    private void Answer_Changed(object sender, RoutedEventArgs e) => Changed(p =>
    {
        p.AskMainProgram = AskMain.IsChecked == true;
        p.PackWithoutProgram = PackCheck.IsChecked == true;
        p.FolderIsLatest = IsLatest.IsChecked == true;
    });

    private void Have_Checked(object sender, RoutedEventArgs e) => Changed(p =>
    {
        p.AlreadyInstalled = HaveIt.IsChecked == true;
        ShowPlan(edit: true);
    });

    /// <summary>With or without pre-releases is another release, so it is looked up again; the other answers stay.</summary>
    private async void PreCheck_Changed(object sender, RoutedEventArgs e)
    {
        if (filling || plan is not AddPlan p)
        {
            return;
        }

        steps.Clear();
        bool pre = PreCheck.IsChecked == true;
        if (p.Mod is not null)
        {
            ModChanged(p, pre);
            return;
        }

        AddRelease? found = null;
        if (await LookingUpAsync(async c => found = await add.LookUpAsync(p.Source, pre, c)) && plan == p)
        {
            p.Take(found!);
            ShowPlan(edit: true);
            await CheckAsync();
        }
    }

    // ---- a Modrinth file: what it is for and where it goes ----

    /// <summary>"mods of My Instance" says more than its long path.</summary>
    private static string Place(AddPlan p) =>
        p.Mod is { Instance: PrismInstance i } mod && p.Folder == mod.Folder ? $"{Path.GetFileName(mod.Folder)} folder of {i.Name} (Prism Launcher)" : p.Folder;

    private async void ModChanged(AddPlan p, bool prerelease)
    {
        p.ModChanged(prerelease);
        steps.Clear();
        ShowPlan(edit: EditPanel.Visibility == Visibility.Visible);
        await CheckAsync();
    }

    private void PickGame_Click(object sender, RoutedEventArgs e)
    {
        if (plan is { Mod: ModPlan mod } p
            && ChoiceDialog.Ask(this, "", "Which Minecraft version?", mod.Project.GameVersions, IndexOf(mod.Project.GameVersions, mod.GameVersion)) is int pick)
        {
            mod.SetGameVersion(mod.Project.GameVersions[pick]);
            ModChanged(p, p.Prerelease);
        }
    }

    private void PickLoader_Click(object sender, RoutedEventArgs e)
    {
        if (plan is { Mod: ModPlan mod } p
            && ChoiceDialog.Ask(this, "", "Which mod loader does your game use?", [.. mod.Loaders.Select(Modrinth.LoaderName)], IndexOf(mod.Loaders, mod.Loader)) is int pick)
        {
            mod.SetLoader(mod.Loaders[pick]);
            ModChanged(p, p.Prerelease);
        }
    }

    /// <summary>A Prism instance answers the version, the loader and the folder at once.</summary>
    private void PickPlace_Click(object sender, RoutedEventArgs e)
    {
        if (plan is not { Mod: ModPlan mod } p)
        {
            return;
        }

        if (mod.Instances.Count == 0)
        {
            BrowseFolder_Click(sender, e);
            return;
        }

        IReadOnlyList<PrismInstance> fit = mod.Fitting;
        int others = mod.Instances.Count - fit.Count;
        string about = others == 0 ? "" : $"{others} more can't use it: {mod.Project.Title} has no version for their Minecraft version and mod loader.";
        string[] items = [.. fit.Select(i => $"{i.Name}  ({Modrinth.MadeFor(i.GameVersion, i.Loader)})"), "Another folder..."];
        int now = mod.Instance is PrismInstance used ? IndexOf(fit, used) ?? -1 : -1;
        if (ChoiceDialog.Ask(this, about, "Which Prism instance is it for?", items, now < 0 ? null : now) is not int pick)
        {
            return;
        }

        if (pick == fit.Count)
        {
            BrowseFolder_Click(sender, e);
            return;
        }

        mod.Use(fit[pick]);
        p.InstallDir = "";
        ModChanged(p, p.Prerelease);
    }

    private static int? IndexOf<T>(IReadOnlyList<T> list, T item)
    {
        int i = list.ToList().IndexOf(item);
        return i < 0 ? null : i;
    }

    private void PickFile_Click(object sender, RoutedEventArgs e)
    {
        if (plan is not AddPlan p)
        {
            return;
        }

        IReadOnlyList<ReleaseAsset> files = p.Release.Files;
        string[] names = [.. files.Select(f => f == p.Release.Suggested ? f.Name + AssetPicker.SuggestedMark : f.Name)];
        int now = p.File is ReleaseAsset f ? files.ToList().IndexOf(f) : -1;
        if (ChoiceDialog.Ask(this, "", "Which file?", names, now < 0 ? null : now) is int pick)
        {
            Changed(q =>
            {
                q.File = files[pick];
                ShowPlan(edit: EditPanel.Visibility == Visibility.Visible);
            });
        }
    }

    private void BrowseFolder_Click(object sender, RoutedEventArgs e)
    {
        if (plan is AddPlan p && PickFolder("Folder to install into", p.Folder.Length > 0 ? p.Folder : p.Mod?.Instances.Count > 0 ? p.Mod.Instances[0].GameFolder : "") is string dir)
        {
            if (p.Mod is ModPlan mod)
            {
                mod.UseFolder(dir);
                p.InstallDir = dir;
                ModChanged(p, p.Prerelease);
                return;
            }

            FolderBox.Text = dir;
        }
    }

    private void BrowseMod_Click(object sender, RoutedEventArgs e)
    {
        if (PickFolder("The mod's folder", HaveBox.Text) is string dir)
        {
            HaveBox.Text = dir;
        }
    }

    private void BrowseExe_Click(object sender, RoutedEventArgs e)
    {
        bool mod = plan?.Mod is not null;
        var pick = new OpenFileDialog
        {
            Title = mod ? "Pick the file" : "Pick the program",
            Filter = mod ? "Mods and packs|*.jar;*.zip;*.jar.disabled;*.zip.disabled|All files|*.*" : "Programs (*.exe)|*.exe|All files|*.*",
            DereferenceLinks = true,
            CheckFileExists = true,
        };
        if (StartFolder(HaveBox.Text) is string start)
        {
            pick.InitialDirectory = start;
        }

        if (pick.ShowDialog(this) == true)
        {
            HaveBox.Text = pick.FileName;
        }
    }

    private string? PickFolder(string title, string from)
    {
        var pick = new OpenFolderDialog { Title = title, Multiselect = false };
        if (StartFolder(from) is string start)
        {
            pick.InitialDirectory = start;
        }

        return pick.ShowDialog(this) == true ? pick.FolderName : null;
    }

    private static string? StartFolder(string typed) => Pickers.StartFolder(AppEntry.Expand(typed.Trim().Trim('"')));

    // ---- Install (or Add) ----

    /// <summary>Holding Enter in the link box moves on to this button; the key's repeats must not press it.</summary>
    private void Go_PreviewKeyDown(object sender, KeyEventArgs e) => e.Handled = e.IsRepeat;

    private async void Go_Click(object sender, RoutedEventArgs e)
    {
        if (plan is not AddPlan p || work is not null)
        {
            return;
        }

        DoubleClickGuard.ButtonPressed();
        using var mine = new CancellationTokenSource();
        work = mine;
        checks++;
        steps.Clear();
        log.StartPromptContext(); // not the lines of an earlier lookup or try
        Say("", Palette.Muted);
        SetWorking(true);
        try
        {
            added = await Task.Run(() => add.CarryOutAsync(p, mine.Token));
        }
#pragma warning disable CA1031 // every error ends up in the window and the log, as in RunBusyAsync
        catch (Exception ex)
#pragma warning restore CA1031
        {
            WriteStep($"Error: {ex.Message}", LogColor.Red);
        }
        finally
        {
            work = null;
            SetWorking(false);
        }

        if (added is not null)
        {
            Answered();
            return;
        }

        // the reason stays on screen, with the answers, so it can be tried again
        await CheckAsync();
    }

    private void SetWorking(bool on)
    {
        LinkBox.IsEnabled = !on;
        FindButton.IsEnabled = !on;
        Card.IsEnabled = !on;
        GoButton.IsEnabled = false;
        ProgressText.Text = "";
        ShowOffer();
    }

    /// <summary>Cancel, Esc or X while installing stops it and takes away what it installed; otherwise the window closes.</summary>
    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        lookup?.Cancel();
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

    /// <summary>Everything goes to the main window's log; while installing, the last lines show here too.</summary>
    private sealed class StepLog(AddWindow window) : ILog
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
