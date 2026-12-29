using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using Wintainium.Core.Session;

namespace Wintainium.App.Ui;

/// <summary>Shows what an exported list would add, with a tick per app, before anything changes (X-54).</summary>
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
            : any ? $"Which apps do you want to add from {file}?"
            : "There is nothing new in this list";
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

    /// <summary>Asks for the file, shows what is in it and adds what stays selected. Returns how many apps were added.</summary>
    /// <param name="installRoot">The folder new apps go to.</param>
    public static async Task<int> RunAsync(Window owner, AppSession session, string installRoot)
    {
        ArgumentNullException.ThrowIfNull(session);
        if (Pickers.OpenList(owner) is not string file)
        {
            return 0;
        }

        // looking for each program can take a while on a sleeping drive
        ListImport found = await Task.Run(() => ListImport.Read(file, session.List, ListImport.ThisPc.Real(installRoot)));
        if (!owner.IsVisible)
        {
            return 0; // closed meanwhile
        }

        var d = new ImportDialog(owner, Path.GetFileName(file), found);
        d.ShowDialog();
        return ListImport.Add(d.picked, session.List, session.Log);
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
        AddButton.Content = ScanPicker.AddLabel(n);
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
