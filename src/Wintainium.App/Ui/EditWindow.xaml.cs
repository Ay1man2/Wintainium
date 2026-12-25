using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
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
    private readonly ObservableCollection<MethodRow> methods;
    private readonly CancellationToken closing;
    private EntryForm form;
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
        GraceRow.Visibility = Show(edit.HasGraceDays);
        (form.Follow switch
        {
            Follow.Tag => TagChoice,
            Follow.Prereleases => PreChoice,
            _ => StableChoice,
        }).IsChecked = true;
        methods = [.. edit.Methods().Select(m => new MethodRow(m))];
        MethodList.ItemsSource = methods;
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
        ReleaseInfo? release = edit.Known(form);
        FileBox.Text = (edit.Files(form, release).FirstOrDefault(f => f.Asset == form.Asset) ?? new FileChoice(form.Asset, form.Asset)).Label;
        FileNote.Text = EditApp.FileNote(form, release);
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

    private void Method_Click(object sender, RoutedEventArgs e) => MethodsChanged();

    private void Move_Click(object sender, RoutedEventArgs e)
    {
        var button = (Button)sender;
        var row = (MethodRow)button.DataContext;
        bool up = (string)button.Tag == "Up";
        int from = methods.IndexOf(row);
        int to = from + (up ? -1 : 1);
        if (to < 0 || to >= methods.Count)
        {
            return;
        }

        methods.Move(from, to);
        MethodsChanged();

        // the row was drawn anew: the keyboard stays on its button
        MethodList.UpdateLayout();
        if (MethodList.ItemContainerGenerator.ContainerFromIndex(to) is DependencyObject drawn
            && VisualTreeHelper.GetChildrenCount(drawn) > 0
            && VisualTreeHelper.GetChild(drawn, 0) is DockPanel panel)
        {
            panel.Children.OfType<Button>().First(b => (string)b.Tag == (string)button.Tag).Focus();
        }
    }

    private void MethodsChanged()
    {
        form = form with { Methods = [.. methods.Where(m => m.On).Select(m => m.Method)] };
        ShowForm();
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

    /// <summary>One update method in the list.</summary>
    private sealed class MethodRow(MethodChoice choice)
    {
        public string Method => choice.Method;

        public string Label => choice.Label;

        public string About => choice.About.Length > 0 ? "  -  " + choice.About : "";

        public string UpName => $"Move {choice.Label} up";

        public string DownName => $"Move {choice.Label} down";

        public bool On { get; set; } = choice.On;
    }
}
