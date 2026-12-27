using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>
/// Changes or deletes one tag at a time (X-40). It is apart from the Tags button's list, where several
/// can be picked, because that is the filter. Nothing here changes what the list is filtered by.
/// </summary>
public partial class ManageTagsWindow : BoxWindow
{
    private readonly Action<AppTag, IUserPrompts, Action> delete;
    private readonly WindowPrompts prompts;

    /// <param name="delete">Asks and deletes the tag; calls the action once it is deleted.</param>
    public ManageTagsWindow(Window owner, IEnumerable<TagCount> tags, WindowLog log, Action<AppTag, IUserPrompts, Action> delete)
    {
        ArgumentNullException.ThrowIfNull(tags);
        InitializeComponent();
        BoxesBelow = true;
        Over(owner);
        this.delete = delete;
        prompts = new WindowPrompts(this, log);
        foreach (TagCount c in tags)
        {
            var b = new RadioButton { Style = (Style)FindResource("TagChoice"), DataContext = c.Tag, Tag = c, Content = c.Tag.Text };
            AutomationProperties.SetName(b, c.Tag.Text);
            TagColorMenu.Add(b, c.Tag, c.Tag.IsSource ? null : () => Delete(b));
            b.Checked += (_, _) => ShowSelected();
            (c.Tag.IsSource ? SourceTags : OwnTags).Children.Add(b);
        }

        ShowSelected();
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
            { Apps: 0 } => "No app has this tag.",
            { Apps: 1 } => "1 app has this tag.",
            _ => $"{c.Apps} apps have this tag.",
        };
        NoOwnTags.Visibility = OwnTags.Children.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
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
