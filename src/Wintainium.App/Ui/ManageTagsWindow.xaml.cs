using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Makes new tags, and changes or deletes one tag at a time (X-40). It is apart from the Tags button's list, where several
/// can be picked, because that is the filter. Nothing here changes what the list is filtered by.
/// </summary>
public partial class ManageTagsWindow : BoxWindow
{
    private readonly Action<AppTag, IUserPrompts, Action> delete;
    private readonly WindowPrompts prompts;
    private readonly WindowLog log;
    private readonly Func<string, IReadOnlyList<string>> create;

    /// <param name="create">Saves the own tags in typed text and returns their names; ones already there too.</param>
    /// <param name="delete">Asks and deletes the tag; calls the action once it is deleted.</param>
    public ManageTagsWindow(Window owner, IEnumerable<TagCount> tags, WindowLog log, Func<string, IReadOnlyList<string>> create, Action<AppTag, IUserPrompts, Action> delete)
    {
        ArgumentNullException.ThrowIfNull(tags);
        InitializeComponent();
        BoxesBelow = true;
        Over(owner);
        this.log = log;
        this.create = create;
        this.delete = delete;
        prompts = new WindowPrompts(this, log);
        foreach (TagCount c in tags)
        {
            (c.Tag.IsSource ? SourceTags : OwnTags).Children.Add(Choice(c));
        }

        ShowSelected();
    }

    private RadioButton Choice(TagCount c)
    {
        var b = new RadioButton { Style = (Style)FindResource("TagChoice"), DataContext = c.Tag, Tag = c, Content = c.Tag.Text };
        AutomationProperties.SetName(b, c.Tag.Text);
        TagColorMenu.Add(b, c.Tag, c.Tag.IsSource ? null : () => Delete(b));
        b.Checked += (_, _) => ShowSelected();
        return b;
    }

    private RadioButton? Selected => SourceTags.Children.OfType<RadioButton>().Concat(OwnTags.Children.OfType<RadioButton>()).FirstOrDefault(b => b.IsChecked == true);

    private void ShowSelected()
    {
        var c = Selected?.Tag as TagCount;
        ChangeColor.IsEnabled = c is not null;
        DeleteTag.IsEnabled = c is { Tag.IsSource: false };
        About.Text = c switch
        {
            null => "Select a tag to change its color or delete it.",
            { Tag.IsSource: true } => $"{c.Tag.Text} is set by Wintainium, so it can't be deleted.",
            { Apps: 0 } => "No app has this tag yet. To add it to one, right-click the app and choose Edit.",
            { Apps: 1 } => "1 app has this tag.",
            _ => $"{c.Apps} apps have this tag.",
        };
        NoOwnTags.Visibility = OwnTags.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>"Add tag" stays on while the row to type a name in is shown. Turned off, the row goes away with what was typed.</summary>
    private void AddTag_Changed(object sender, RoutedEventArgs e)
    {
        bool on = AddTag.IsChecked == true;
        NewTag.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        UpdateLayout(); // the first time, the box only takes the focus once it is laid out
        NewTag.Clear();
        ShowSelected(); // an error about the typed name goes with it
    }

    /// <summary>The new tag is selected, so its color can be changed right away. One that was there already is selected too.</summary>
    private void NewTag_Added(object? sender, EventArgs e)
    {
        IReadOnlyList<string> names;
        try
        {
            names = create(NewTag.Text);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Write($"Error: the tag could not be saved: {ex.Message}", LogColor.Red);
            About.Text = $"The tag could not be saved: {ex.Message}";
            return; // the name stays in the box
        }

        AddTag.IsChecked = false;
        Keyboard.Focus(this); // on no button, or Enter would leave one framed
        foreach (string name in names)
        {
            AppTag tag = AppTag.Own(name);
            RadioButton[] shown = [.. OwnTags.Children.OfType<RadioButton>()];
            RadioButton? choice = Array.Find(shown, b => tag.Equals(b.DataContext));
            if (choice is null)
            {
                choice = Choice(new TagCount(tag, 0));
                OwnTags.Children.Insert(shown.Count(b => string.Compare(((AppTag)b.DataContext).Text, name, StringComparison.OrdinalIgnoreCase) < 0), choice);
            }

            choice.IsChecked = true;
            choice.BringIntoView();
        }
    }

    private void ChangeColor_Click(object sender, RoutedEventArgs e)
    {
        if (Selected?.Tag is TagCount c)
        {
            TagColors.Current.Change(this, c.Tag);
        }
    }

    private void DeleteTag_Click(object sender, RoutedEventArgs e)
    {
        if (Selected is RadioButton b)
        {
            Delete(b);
        }
    }

    private void Delete(RadioButton tag)
    {
        tag.IsChecked = true; // a right-click may be on another one than the selected one
        delete(((TagCount)tag.Tag).Tag, prompts, () =>
        {
            OwnTags.Children.Remove(tag);
            ShowSelected();
        });
    }
}
