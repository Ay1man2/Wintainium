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
        OnUi(() => PromptDialog.Ask(owner, log.TakePromptContext(), question, offerStop: false, yesIsDefault)) == YesNoStop.Yes;

    public YesNoStop AskYesNoStop(string question) => OnUi(() => PromptDialog.Ask(owner, log.TakePromptContext(), question, offerStop: true));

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

    private T OnUi<T>(Func<T> ask) => owner.Dispatcher.CheckAccess() ? ask() : owner.Dispatcher.Invoke(ask);
}
