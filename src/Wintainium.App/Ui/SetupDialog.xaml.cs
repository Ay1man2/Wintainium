using System.Windows;
using System.Windows.Threading;
using Wintainium.Core.Install;

namespace Wintainium.App.Ui;

/// <summary>
/// Waits while an app's own setup updates it, and closes by itself once the app changed. When the setup closed without
/// changing it, the box says so and offers the setup again. Skip, Esc, X and Alt+F4 only stop the waiting.
/// </summary>
public partial class SetupDialog : BoxWindow
{
    /// <summary>Looks after the setup closed before the box says that nothing changed.</summary>
    private const int LooksBeforeAsking = 4;

    private readonly SetupQuestion question;
    private readonly DispatcherTimer look = new() { Interval = TimeSpan.FromSeconds(1) };
    private SetupAnswer answer = SetupAnswer.NotUpdated;
    private bool looking;
    private bool again;
    private int looks;

    private SetupDialog(Window? owner, SetupQuestion question)
    {
        InitializeComponent();
        Over(owner);
        this.question = question;

        // the setup's own window keeps the keyboard; this box only waits
        ShowActivated = false;
        Question = $"Finish the setup of {question.App}";
        Note.Text = question.Waiting;
        StopButton.ToolTip = "The setup stays open. Your list shows the new version after the next Refresh";
        if (question.Step.Length > 0)
        {
            Step.Text = question.Step;
            Step.Visibility = Visibility.Visible;
            StopButton.Content = "Skip";
            StopButton.ToolTip = "Go on without waiting for this app";
        }

        look.Tick += async (_, _) => await LookAsync();
        Closed += (_, _) => look.Stop();
        Loaded += async (_, _) =>
        {
            await question.Ended;
            if (IsVisible)
            {
                MainButton.IsEnabled = false;
                Say("");
                Note.Text = "Checking the new version...";
                look.Start();
                await LookAsync();
            }
        };
    }

    public static SetupAnswer Ask(Window? owner, SetupQuestion question)
    {
        var d = new SetupDialog(owner, question);
        d.ShowDialog();
        return d.answer;
    }

    /// <summary>One look after the setup closed. It goes on after the box said that nothing changed: a setup can close before it is done.</summary>
    private async Task LookAsync()
    {
        if (await ChangedAsync())
        {
            End(SetupAnswer.Updated);
        }
        else if (++looks == LooksBeforeAsking && IsVisible)
        {
            // "Setup is done" may just have been pressed: its second click must not open the setup again
            DoubleClickGuard.ButtonPressed();
            again = true;
            Question = $"{question.App} isn't updated yet";
            Note.Text = question.NotUpdated;
            MainButton.Content = "Open setup again";
            StopButton.Content = question.Step.Length > 0 ? "Skip" : "Close";
            StopButton.ToolTip = null;
            MainButton.IsEnabled = true;
            Activate();
        }
    }

    private async Task<bool> ChangedAsync()
    {
        if (looking)
        {
            return false;
        }

        looking = true;
        try
        {
            return await Task.Run(question.Changed);
        }
#pragma warning disable CA1031 // a program that can't be read right now is looked at again
        catch (Exception)
#pragma warning restore CA1031
        {
            return false;
        }
        finally
        {
            looking = false;
        }
    }

    private void Say(string problem)
    {
        Problem.Text = problem;
        Problem.Visibility = problem.Length > 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void End(SetupAnswer with)
    {
        if (IsVisible)
        {
            answer = with;
            Answered();
        }
    }

    private async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (again)
        {
            End(SetupAnswer.OpenAgain);
            return;
        }

        // for a setup Windows can't watch, or one that leaves its window open
        MainButton.IsEnabled = false;
        await ChangedAsync();
        await Task.Delay(500);
        if (await ChangedAsync())
        {
            End(SetupAnswer.Updated);
        }
        else if (!question.Ended.IsCompleted)
        {
            Say(question.NotDone);
            MainButton.IsEnabled = true;
        }
    }
}
