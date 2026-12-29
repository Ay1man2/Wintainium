using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>Shows what an exported list would add, with a tick per app, before anything changes; the first step of an import (X-54).</summary>
public partial class ImportDialog : BoxWindow
{
    private readonly List<(ImportItem Item, CheckBox Box)> rows = [];
    private IReadOnlyList<ImportItem> picked = [];

    private ImportDialog(Window owner, string file, ListImport found)
    {
        InitializeComponent();
        Over(owner);
        bool any = found.Items.Count > 0;
        Question = found.Problem.Length > 0 ? "This list can't be imported"
            : any ? "Which apps do you want to add to your list?"
            : "There is nothing new in this list";
        StepText = found.Items.Any(i => !i.Here) ? SetupSteps.StepLabel(1, 2) : ""; // the second offers to install those
        Trust.Text = $"These are the new ones in {file}. The apps in your list stay as they are. Updates come from the page under each name, so only import a list from someone you trust.";
        foreach (ImportItem item in found.Items)
        {
            AddRow(item);
        }

        Trust.Visibility = Scroll.Visibility = AllButton.Visibility = AddButton.Visibility = any ? Visibility.Visible : Visibility.Collapsed;
        if (!any)
        {
            CancelButton.Content = "Close";
            Notes.Margin = default;
        }

        Note(found.Problem);
        Note(found.Listed.Count > 0 ? $"Already in your list ({found.Listed.Count}): {string.Join(", ", found.Listed)}" : "");
        Note(found.Unusable.Count > 0 ? $"Can't be imported ({found.Unusable.Count}): {string.Join(", ", found.Unusable)}" : "");
        if (!any && Notes.Children.Count == 0)
        {
            Note("The file has no apps in it.");
        }

        ShowCount();
        ContentRendered += (_, _) => (any ? AddButton : CancelButton).Focus();
    }

    /// <summary>Asks for the file, shows what is in it and adds what stays selected. Returns the apps that were added.</summary>
    public static async Task<IReadOnlyList<ImportItem>> RunAsync(Window owner, AppSession session)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Pickers.OpenList(owner) is not string file)
        {
            return [];
        }

        // looking for each program can take a while on a sleeping drive
        ListImport found = await Task.Run(() => ListImport.Read(file, session.List, ListImport.ThisPc.Real(session.InstallRoot), session.OwnTags));
        if (!owner.IsVisible)
        {
            return []; // closed meanwhile
        }

        var d = new ImportDialog(owner, Path.GetFileName(file), found);
        d.ShowDialog();
        ListImport.Add(d.picked, session.List, session.Log);
        found.TakeColors(d.picked, session.Settings, session.Log);
        return d.picked;
    }

    /// <summary>Name and page, with on the right whether it is on this PC.</summary>
    private void AddRow(ImportItem item)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = item.Entry.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis });
        text.Children.Add(Small(item.Page, Palette.Muted));
        if (item.SamePageAs.Length > 0)
        {
            text.Children.Add(Small($"Looks the same as {item.SamePageAs}, which you have", Palette.Amber));
        }

        if (item.LeftOut.Length > 0)
        {
            text.Children.Add(Small($"Not imported: {item.LeftOut}", Palette.Amber));
        }

        TextBlock here = Small(item.Here ? "On this PC" : "Not on this PC yet", item.Here ? Palette.Green : Palette.Muted);
        here.VerticalAlignment = VerticalAlignment.Center;
        here.Margin = new Thickness(12, 0, 0, 0);
        DockPanel.SetDock(here, Dock.Right);
        var row = new DockPanel();
        row.Children.Add(here);
        row.Children.Add(text);

        var box = new CheckBox
        {
            Style = (Style)FindResource("BoxTick"),
            Padding = new Thickness(12, 7, 12, 7),
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Content = row,
            IsChecked = item.Selected,
            ToolTip = item.Entry.ExpandedExe,
        };
        AutomationProperties.SetName(box, item.Entry.Name);
        box.Click += (_, _) => ShowCount();
        rows.Add((item, box));
        Choices.Children.Add(box);
    }

    private static TextBlock Small(string text, Brush color) => new() { Text = text, FontSize = 12, Foreground = color, TextWrapping = TextWrapping.Wrap };

    private void Note(string text)
    {
        if (text.Length > 0)
        {
            Notes.Children.Add(new TextBlock
            {
                Text = text,
                ToolTip = text,
                TextWrapping = TextWrapping.Wrap,
                TextTrimming = TextTrimming.CharacterEllipsis,
                MaxHeight = 58, // three lines
                Foreground = Palette.Muted,
                Margin = new Thickness(0, 0, 0, 4),
            });
        }
    }

    private void ShowCount()
    {
        int n = rows.Count(r => r.Box.IsChecked == true);
        AddButton.IsEnabled = n > 0;
        AddButton.Content = n > 0 ? $"Add to list ({n})" : "Add to list";
        AllButton.Content = n == rows.Count ? "Deselect all" : "Select all";
    }

    private void All_Click(object sender, RoutedEventArgs e)
    {
        bool tick = rows.Any(r => r.Box.IsChecked != true);
        rows.ForEach(r => r.Box.IsChecked = tick);
        ShowCount();
    }

    private void Add_Click(object sender, RoutedEventArgs e)
    {
        picked = [.. rows.Where(r => r.Box.IsChecked == true).Select(r => r.Item)];
        Answered();
    }
}
