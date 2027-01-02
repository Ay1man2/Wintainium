using System.Windows;
using System.Windows.Threading;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>
/// X-64: asks to close the apps that are open before their update, and goes on by itself once they are closed, whoever
/// closed them. An app that stays open gets "still open". It never ends a process.
/// </summary>
public partial class CloseAppsDialog : BoxWindow
{
    /// <summary>An app that is still open after this long is asking something, or can't close.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    private readonly CloseQuestion question;
    private readonly DispatcherTimer look = new() { Interval = TimeSpan.FromMilliseconds(500) };
    private DateTime askedAt;
    private bool closing;
    private bool waiting;
    private bool looking;
    private int shownOpen;
    private bool closed;

    private CloseAppsDialog(Window? owner, CloseQuestion question)
    {
        InitializeComponent();
        Over(owner);
        this.question = question;
        Show(question.Start);
        look.Tick += async (_, _) => await LookAsync();
        Closed += (_, _) => look.Stop();
        Loaded += (_, _) => look.Start();
    }

    /// <summary>True once all the apps are closed, false when cancelled or skipped.</summary>
    public static bool Ask(Window? owner, CloseQuestion question)
    {
        var d = new CloseAppsDialog(owner, question);
        d.ShowDialog();
        return d.closed;
    }

    private void Show(CloseText text)
    {
        Question = text.Question;
        Note.Text = text.Note;
        Apps.ItemsSource = text.Apps;
        AppsScroll.Visibility = text.Apps.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        MainButton.Content = text.MainButton;
        MainButton.Visibility = text.MainButton.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
        MainButton.IsEnabled = true;
        StopButton.Content = text.StopButton;
    }

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        // "Close it for me" becomes "Try again": a double-click must not press that too
        DoubleClickGuard.ButtonPressed();
        MainButton.IsEnabled = false;
        Note.Text = "Closing...";
        askedAt = DateTime.UtcNow;
        closing = true;
        try
        {
            await Task.Run(question.AskToClose);
        }
#pragma warning disable CA1031 // the app is then still open, which the box says by itself
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private async Task LookAsync()
    {
        if (looking)
        {
            return;
        }

        looking = true;
        try
        {
            IReadOnlyList<OpenApp> open = await Task.Run(question.StillOpen);
            if (!IsVisible)
            {
                return;
            }

            if (open.Count == 0)
            {
                closed = true;
                Answered();
            }
            else if (closing && DateTime.UtcNow - askedAt > Patience)
            {
                closing = false;
                waiting = true;
                shownOpen = open.Count;
                Show(question.Waiting(open));
            }
            else if (waiting && !closing && open.Count != shownOpen)
            {
                shownOpen = open.Count;
                Show(question.Waiting(open));
            }
        }
#pragma warning disable CA1031 // looked at again in a moment
        catch (Exception)
#pragma warning restore CA1031
        {
        }
        finally
        {
            looking = false;
        }
    }
}
