using System.Windows;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;

namespace Wintainium.App.Ui;

/// <summary>Every question becomes a dialog over the main window (the Read-Host override of v0.3.0).</summary>
public sealed class WindowPrompts : IUserPrompts
{
    private readonly Window owner;
    private readonly WindowLog log;

    public WindowPrompts(Window owner, WindowLog log)
    {
        this.owner = owner;
        this.log = log;
    }

    public bool Confirm(string question, bool yesIsDefault = false) =>
        OnUi(() => PromptDialog.Ask(owner, log.TakePromptContext(), question, yesIsDefault));

    public string? Ask(string question) => OnUi(() => PromptDialog.AskText(owner, log.TakePromptContext(), question));

    /// <summary>One row per item, then Confirm. The answer goes to the log, so it can be read back later.</summary>
    public int? Choose(string title, IReadOnlyList<string> items, int? enterPicks)
    {
        ArgumentNullException.ThrowIfNull(items);
        int? pick = OnUi(() => ChoiceDialog.Ask(owner, log.TakePromptContext(), title, items, enterPicks));
        if (pick is int i)
        {
            log.Write($"  {title} {items[i]}");
        }

        return pick;
    }

    public IReadOnlyList<int>? ChooseSeveral(string title, IReadOnlyList<string> items) =>
        OnUi(() => TickDialog.Ask(owner, log.TakePromptContext(), title, items));

    /// <summary>The box that waits for the setup. The answer goes to the log like any other.</summary>
    public string? PickInstalled(InstalledQuestion question) => OnUi(() => InstalledDialog.Ask(owner, question));

    /// <summary>The box that waits while an app's setup updates it.</summary>
    public SetupAnswer WaitForSetup(SetupQuestion question) => OnUi(() => SetupDialog.Ask(owner, question));

    /// <summary>The box before the first update of a single .exe. The answer goes to the log like any other.</summary>
    public bool? RenameFile(RenameQuestion question)
    {
        bool? rename = OnUi(() => RenameDialog.Ask(owner, question));
        if (rename is bool r)
        {
            log.Write($"  {RenameQuestion.Title} {(r ? RenameQuestion.RenameLabel : RenameQuestion.KeepLabel)}");
        }

        return rename;
    }

    /// <summary>The box that closes open apps before their update.</summary>
    public bool CloseApps(CloseQuestion question) => OnUi(() => CloseAppsDialog.Ask(owner, question));

    /// <summary>The box for a file that could be a setup or the app itself. The answer goes to the log like any other.</summary>
    public bool? IsSetupFile(SetupFileQuestion question)
    {
        bool? setup = OnUi(() => SetupFileDialog.Ask(owner, question));
        if (setup is bool s)
        {
            log.Write($"  {SetupFileQuestion.Title} {(s ? SetupFileQuestion.SetupLabel : SetupFileQuestion.AppLabel)}");
        }

        return setup;
    }

    private T OnUi<T>(Func<T> ask) => owner.Dispatcher.CheckAccess() ? ask() : owner.Dispatcher.Invoke(ask);
}
