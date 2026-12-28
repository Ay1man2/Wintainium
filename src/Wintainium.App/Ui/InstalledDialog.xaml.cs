using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Threading;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>
/// Waits while an app's own setup is open, then shows the programs it installed, so the person can check
/// that the entry points at the right one (X-36). Cancel, Esc, X and Alt+F4 cancel.
/// </summary>
public partial class InstalledDialog : BoxWindow
{
    private readonly InstalledQuestion question;
    private bool picking;
    private bool looking;
    private readonly DispatcherTimer arrival = new() { Interval = TimeSpan.FromSeconds(1) };
    private string? picked;

    private InstalledDialog(Window? owner, InstalledQuestion question)
    {
        InitializeComponent();
        Over(owner);
        this.question = question;

        // the setup's own window keeps the keyboard; this box only waits
        ShowActivated = false;
        Question = $"Finish the setup of {question.App}";
        Note.Text = "Its setup is open in its own window. When it closes, Wintainium looks for the installed app.";
        if (question.Step.Length > 0)
        {
            // Cancel would sound as if it stopped the other apps too
            Step.Text = question.Step;
            Step.Visibility = Visibility.Visible;
            CancelButton.Content = "Skip";
            CancelButton.ToolTip = "Go on without adding this app";
        }

        // a setup can close while another process is still installing: go on once the app is there
        arrival.Tick += (_, _) =>
        {
            if (question.Arrival?.Look() is string exe && question.Check(exe) is null)
            {
                Take(exe);
            }
        };
        Closed += (_, _) => arrival.Stop();
        Loaded += async (_, _) =>
        {
            await question.Ended;
            if (IsVisible && !picking)
            {
                await LookAsync();
            }
        };
    }

    /// <summary>The installed program's path, or null when cancelled or closed.</summary>
    public static string? Ask(Window? owner, InstalledQuestion question)
    {
        var d = new InstalledDialog(owner, question);
        d.ShowDialog();
        return d.picked;
    }

    private async Task LookAsync()
    {
        if (looking)
        {
            return;
        }

        looking = picking = true;
        arrival.Stop();
        ConfirmButton.IsEnabled = AgainButton.IsEnabled = false;
        Say(null);
        Note.Text = "Looking for the installed app...";
        FoundPrograms found;
        try
        {
            found = await Task.Run(question.Find);
        }
#pragma warning disable CA1031 // whatever stopped the search, the program can still be picked by hand
        catch (Exception)
#pragma warning restore CA1031
        {
            found = new FoundPrograms([], null);
        }

        looking = false;
        if (found is { Sure: true, Likely: int sure } && question.Check(found.Programs[sure]) is null)
        {
            Take(found.Programs[sure]);
            return;
        }

        Choices.Items.Clear();
        foreach (string exe in found.Programs)
        {
            AddRow(exe);
        }

        bool waiting = question.Arrival is not null && found.Programs.Count == 0;
        arrival.IsEnabled = waiting && IsVisible;
        Question = $"Which program is {question.App}?";
        Note.Text = waiting
            ? "The app isn't there yet. If its setup is still working, Wintainium goes on by itself when it's done. Or press Browse to pick the app's .exe."
            : found.Programs.Count == 0
            ? "No newly installed app was found. If the setup is still open, finish it and press Look again. Or press Browse to pick the app's .exe."
            : "Check that this is the app you just installed. Wintainium reads its version and opens it from here.";
        PickButtons.Visibility = Visibility.Visible;
        ConfirmButton.Content = "Confirm";
        ConfirmButton.IsDefault = true;
        AgainButton.IsEnabled = true;
        Choices.SelectedIndex = found.Likely ?? -1;
        ShowRows();
        Activate();

        // a row that isn't laid out yet can't take the keyboard, and Enter would press Look again once more
        Choices.UpdateLayout();
        (Choices.SelectedItem as ListBoxItem)?.Focus();
    }

    private void Take(string exe)
    {
        arrival.Stop();
        picked = exe;
        Answered();
    }

    private void AddRow(string exe)
    {
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = Path.GetFileName(exe), FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = Path.GetDirectoryName(exe), FontWeight = FontWeights.Normal, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var row = new ListBoxItem { Content = text, Tag = exe };
        AutomationProperties.SetName(row, exe);
        Choices.Items.Add(row);
    }

    private void ShowRows()
    {
        Choices.Visibility = Choices.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        ConfirmButton.IsEnabled = Choices.SelectedIndex >= 0;
    }

    private void Say(string? problem)
    {
        Problem.Text = problem ?? "";
        Problem.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    private void Choices_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        Say(null);
        ConfirmButton.IsEnabled = !looking && Choices.SelectedIndex >= 0;
    }

    private void Browse_Click(object sender, RoutedEventArgs e)
    {
        string from = (Choices.SelectedItem as ListBoxItem)?.Tag as string
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "app.exe");
        arrival.Stop(); // the person picks it now
        if (Pickers.Exe(this, $"Pick the program of {question.App}", from) is not string exe)
        {
            return;
        }

        if (question.Check(exe) is string why)
        {
            Say(why);
            return;
        }

        int at = Choices.Items.OfType<ListBoxItem>().ToList().FindIndex(r => exe.Equals(r.Tag as string, StringComparison.OrdinalIgnoreCase));
        if (at < 0)
        {
            AddRow(exe);
            at = Choices.Items.Count - 1;
        }

        Choices.SelectedIndex = at;
        ShowRows();
        Choices.ScrollIntoView(Choices.SelectedItem);
    }

    private async void Again_Click(object sender, RoutedEventArgs e) => await LookAsync();

    private async void Confirm_Click(object sender, RoutedEventArgs e)
    {
        if (!picking)
        {
            // Confirm takes this button's place: a double-click must not press both
            DoubleClickGuard.ButtonPressed();
            await LookAsync();
            return;
        }

        if (looking || (Choices.SelectedItem as ListBoxItem)?.Tag is not string exe)
        {
            return;
        }

        if (question.Check(exe) is string why)
        {
            Say(why);
            return;
        }

        Take(exe);
    }
}
