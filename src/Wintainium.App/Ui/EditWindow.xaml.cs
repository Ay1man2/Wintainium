using System.IO;
using System.Windows;
using System.Windows.Controls;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Right-click > Edit...: every setting of one app, changed by clicking. Nothing is written before
/// Save; Cancel, Esc and X leave the entry as it was. The rules are in <see cref="EditApp"/>.
/// </summary>
public partial class EditWindow : BoxWindow
{
    private readonly EditApp edit;
    private readonly IReadOnlyList<MethodChoice> methods;
    private readonly CancellationToken closing;
    private EntryForm form;
    private IReadOnlyList<string> offered;
    private ModrinthProject? project;
    private bool ready;
    private bool saved;

    private EditWindow(Window owner, EditApp edit)
    {
        this.edit = edit;
        form = edit.Start;
        InitializeComponent();
        Over(owner);
        Question = $"Edit {form.Name}";
        NameBox.Text = form.Name;
        ExeButton.IsEnabled = edit.NoExe is null;
        ExeButton.ToolTip = edit.NoExe;
        FolderButton.IsEnabled = edit.NoFolder is null;
        FolderButton.ToolTip = edit.NoFolder;
        ReleasesRow.Visibility = Show(edit.HasReleaseKinds);
        FileRow.Visibility = Show(edit.HasFiles);
        GameRow.Visibility = Show(edit.HasGame);
        ExeLabel.Text = edit.HasGame ? "File" : "Program";
        LoaderButton.Visibility = Show(form.Loader.Length > 0);
        GraceRow.Visibility = Show(edit.HasGraceDays);
        (form.Follow switch
        {
            Follow.Tag => TagChoice,
            Follow.Prereleases => PreChoice,
            _ => StableChoice,
        }).IsChecked = true;
        methods = edit.Methods();
        offered = form.Methods;
        MethodList.ItemsSource = methods;
        AlsoRow.Visibility = Show(methods.Count > 1);
        MoreButton.Visibility = Show(methods.Count > 1 || edit.HasGraceDays);
        ready = true;
        ShowForm();
        ContentRendered += async (_, _) =>
        {
            NameBox.Focus();
            NameBox.CaretIndex = NameBox.Text.Length;
            await LookUpFilesAsync();
        };
        var lookups = new CancellationTokenSource();
        closing = lookups.Token;
        Closed += (_, _) => lookups.Cancel();
        SizeChanged += (_, e) =>
        {
            // a note or the tag field makes the window taller: grow both ways, so Save stays on screen
            if (IsLoaded && e.HeightChanged && e.PreviousSize.Height > 0)
            {
                Top -= (e.NewSize.Height - e.PreviousSize.Height) / 2;
            }
        };
    }

    /// <summary>Shows the window; true when changes were saved.</summary>
    public static bool Run(Window owner, AppSession session, Core.Status.AppRow row)
    {
        var w = new EditWindow(owner, new EditApp(session, row));
        w.ShowDialog();
        return w.saved;
    }

    private static Visibility Show(bool on) => on ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Shows what the form says, after any change.</summary>
    private void ShowForm()
    {
        SetPath(ExeBox, AppEntry.Expand(form.Exe));
        SetPath(FolderBox, form.Folder);
        TagPanel.Visibility = Show(form.Follow == Follow.Tag);
        TagBox.Text = form.Tag;
        GameBox.Text = Modrinth.MadeFor(form.GameVersion, form.Loader);
        ReleaseInfo? release = edit.Known(form);
        FileBox.Text = (edit.Files(form, release).FirstOrDefault(f => f.Asset == form.Asset) ?? new FileChoice(form.Asset, form.Asset)).Label;
        FileNote.Text = EditApp.FileNote(form, release);
        string[] also = [.. form.Methods.Skip(1).Select(m => methods.First(c => c.Method == m).Label)];
        AlsoBox.Text = also.Length > 0 ? string.Join(", ", also) : "Nothing else";
        AlsoButton.IsEnabled = form.Methods.Count > 0;
        GraceBox.Text = edit.GraceDays(form).First(g => g.Days == form.GraceDays).Label;
        Problem.Text = "";

        static void SetPath(TextBox box, string path)
        {
            box.Text = path;
            box.ToolTip = path;
        }
    }

    /// <summary>Gets the files of the release the form follows, when they aren't known yet.</summary>
    private async Task LookUpFilesAsync()
    {
        EntryForm asked = form;
        if (!edit.HasFiles || edit.Known(asked) is not null || (asked.Follow == Follow.Tag && asked.Tag.Length == 0))
        {
            return;
        }

        FileNote.Text = "Reading the release files...";
        try
        {
            (_, string? problem) = await Task.Run(() => edit.LookUpAsync(asked, closing));
            if (closing.IsCancellationRequested || asked.Follow != form.Follow || asked.Tag != form.Tag)
            {
                // closed, or something else is followed by now
                return;
            }

            string shown = Problem.Text;
            ShowForm();
            Problem.Text = shown;
            if (problem is not null)
            {
                FileNote.Text = $"Could not read the release files: {problem}";
            }
        }
        catch (OperationCanceledException)
        {
            // the window was closed
        }
    }

    /// <summary>Asks with the usual choice box. Its second click must not land on this window.</summary>
    private int? Choose(string title, IReadOnlyList<string> items, int selected)
    {
        int? pick = ChoiceDialog.Ask(this, "", title, items, selected < 0 ? null : selected);
        DoubleClickGuard.ButtonPressed();
        return pick;
    }

    private void Exe_Click(object sender, RoutedEventArgs e)
    {
        if (Pickers.Exe(this, $"Pick the program for {edit.Start.Name}", ExeBox.Text) is string picked)
        {
            Take(edit.WithExe(form, picked));
        }
    }

    private void Folder_Click(object sender, RoutedEventArgs e)
    {
        if (Pickers.Folder(this, $"Pick {edit.Start.Name}'s own folder", form.Folder) is string picked)
        {
            Take(edit.WithFolder(form, picked));
        }
    }

    private void Take((EntryForm Form, string? Problem) answer)
    {
        form = answer.Form;
        ShowForm();
        Problem.Text = answer.Problem ?? "";
    }

    private async void Follow_Checked(object sender, RoutedEventArgs e)
    {
        if (!ready)
        {
            return;
        }

        form = form with { Follow = TagChoice.IsChecked == true ? Follow.Tag : PreChoice.IsChecked == true ? Follow.Prereleases : Follow.Stable };
        TagNote.Text = "";
        ShowForm();
        await LookUpFilesAsync();
    }

    private async void Tag_Click(object sender, RoutedEventArgs e)
    {
        TagButton.IsEnabled = false;
        TagNote.Text = "Reading the tags...";
        try
        {
            (IReadOnlyList<string> tags, string? problem) = await Task.Run(() => edit.TagsAsync(closing));
            if (closing.IsCancellationRequested)
            {
                return;
            }

            TagNote.Text = problem is null ? "" : $"Could not read the tags: {problem}";
            if (tags.Count > 0 && form.Follow == Follow.Tag && Choose("Which tag?", tags, tags.ToList().IndexOf(form.Tag)) is int i)
            {
                form = form with { Tag = tags[i] };
                ShowForm();
            }
        }
        catch (OperationCanceledException)
        {
            // the window was closed
            return;
        }
        finally
        {
            TagButton.IsEnabled = true;
        }

        await LookUpFilesAsync();
    }

    private async void Game_Click(object sender, RoutedEventArgs e)
    {
        if (await ProjectAsync() is ModrinthProject p
            && Choose("Which Minecraft version?", p.GameVersions, p.GameVersions.ToList().IndexOf(form.GameVersion)) is int i)
        {
            form = EditApp.WithGameVersion(form, p, p.GameVersions[i]);
            ShowForm();
        }
    }

    private async void Loader_Click(object sender, RoutedEventArgs e)
    {
        if (await ProjectAsync() is ModrinthProject p)
        {
            List<string> loaders = [.. p.LoadersFor(form.GameVersion)];
            if (loaders.Count > 0 && Choose("Which mod loader does your game use?", [.. loaders.Select(Modrinth.LoaderName)], loaders.IndexOf(form.Loader)) is int i)
            {
                form = form with { Loader = loaders[i] };
                ShowForm();
            }
        }
    }

    /// <summary>Reads the Modrinth project once, saying so while it takes; null when it can't be read or the window closed.</summary>
    private async Task<ModrinthProject?> ProjectAsync()
    {
        if (project is not null)
        {
            return project;
        }

        GameButton.IsEnabled = LoaderButton.IsEnabled = false;
        GameNote.Text = "Reading the versions...";
        try
        {
            (project, string? problem) = await Task.Run(() => edit.ProjectAsync(closing));
            GameNote.Text = problem is null ? "" : $"Could not read the versions: {problem}";
            return closing.IsCancellationRequested ? null : project;
        }
        catch (OperationCanceledException)
        {
            // the window was closed
            return null;
        }
        finally
        {
            GameButton.IsEnabled = LoaderButton.IsEnabled = true;
        }
    }

    private void File_Click(object sender, RoutedEventArgs e)
    {
        List<FileChoice> files = [.. edit.Files(form, edit.Known(form))];
        if (Choose("Which file should updates get?", [.. files.Select(f => f.Label)], files.FindIndex(f => f.Asset == form.Asset)) is int i)
        {
            form = form with { Asset = files[i].Asset };
            ShowForm();
        }
    }

    private void Grace_Click(object sender, RoutedEventArgs e)
    {
        List<GraceChoice> days = [.. edit.GraceDays(form)];
        if (Choose("How much newer must a release be?", [.. days.Select(d => d.Label)], days.FindIndex(d => d.Days == form.GraceDays)) is int i)
        {
            form = form with { GraceDays = days[i].Days };
            ShowForm();
        }
    }

    private void Method_Checked(object sender, RoutedEventArgs e)
    {
        if (!ready)
        {
            return;
        }

        var picked = (MethodChoice)((RadioButton)sender).DataContext;
        form = form with { Methods = EditApp.PutFirst(offered, picked.Method) };
        ShowForm();
    }

    /// <summary>Shows or hides the settings most apps never need.</summary>
    private void More_Click(object sender, RoutedEventArgs e)
    {
        bool more = !MorePanel.IsVisible;
        MorePanel.Visibility = Show(more);
        MoreButton.Content = more ? "Fewer options" : "More options";
        if (more)
        {
            // on a small screen they are below the edge
            UpdateLayout();
            MorePanel.BringIntoView();
        }
    }

    private void Also_Click(object sender, RoutedEventArgs e)
    {
        List<MethodChoice> others = [.. methods.Where(m => m.Method != form.Methods[0])];
        int[] ticked = [.. Enumerable.Range(0, others.Count).Where(i => form.Methods.Contains(others[i].Method))];
        IReadOnlyList<int>? picks = TickDialog.Ask(this, "", "Which other ways should be offered?", [.. others.Select(m => m.Label)], ticked);
        DoubleClickGuard.ButtonPressed(); // its second click must not pick a row behind it
        if (picks is not null)
        {
            offered = EditApp.Offer(form.Methods, [.. picks.Select(i => others[i].Method)]);
            form = form with { Methods = offered };
            ShowForm();
        }
    }

    private void Save_Click(object sender, RoutedEventArgs e)
    {
        form = form with { Name = NameBox.Text };
        if (edit.Check(form) is string why)
        {
            Problem.Text = why;
            return;
        }

        try
        {
            saved = edit.Save(form);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Problem.Text = $"Could not save: {ex.Message}";
            return;
        }

        Answered();
    }
}
