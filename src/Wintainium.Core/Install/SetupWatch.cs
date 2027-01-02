using Wintainium.Core.Data;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>What came of a setup that updates an app.</summary>
public enum SetupAnswer
{
    /// <summary>The app on this PC changed.</summary>
    Updated,

    /// <summary>The person stopped waiting. The setup itself goes on if it is still open.</summary>
    NotUpdated,

    /// <summary>Open the same setup once more.</summary>
    OpenAgain,
}

/// <summary>What the box needs that waits for the setup of an app already in the list.</summary>
/// <param name="From">The installed version as the list shows it.</param>
/// <param name="To">The version the setup brings.</param>
/// <param name="Ended">Completes when the setup closed. It may never do so, or too early when the setup goes on in another process.</param>
/// <param name="Changed">One look: whether the app on this PC has changed since the setup was started.</param>
public sealed record SetupQuestion(string App, string From, string To, Task Ended, Func<bool> Changed)
{
    /// <summary>Which of several setups this is, such as "Setup 1 of 3, next is Kite"; "" when it's the only one.</summary>
    public string Step { get; init; } = "";

    /// <summary>While the setup is open.</summary>
    public string Waiting => "Its setup is open in its own window. Click through it to "
        + (From.Length > 0 ? $"update {App} from {From} to {To}" : $"install {App} {To}")
        + $". When it closes, {(Step.Length > 0 ? "Wintainium goes on" : "your list updates")} by itself.";

    /// <summary>The setup is said to be done, but it is still open and nothing changed.</summary>
    public string NotDone => $"{Still}. Finish its setup first.";

    /// <summary>The setup closed and nothing changed.</summary>
    public string NotUpdated => $"Its setup closed, but {Still}. If you cancelled it, you can open it again. "
        + "If it's still working in the background, Wintainium goes on by itself when it's done.";

    private string Still => From.Length > 0 ? $"{App} is still {From}" : $"{App} isn't installed yet";
}

/// <summary>Notices that a setup replaced an app's program.</summary>
public sealed class SetupWatch
{
    private readonly AppEntry app;
    private readonly InstallContext ctx;
    private readonly ExeInfo before;
    private ExeInfo? last;

    /// <summary>Remembers the program as it is now, so make this before the setup starts.</summary>
    public SetupWatch(AppEntry app, InstallContext ctx)
    {
        this.app = app ?? throw new ArgumentNullException(nameof(app));
        this.ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        before = Read();
    }

    /// <summary>
    /// One look. True once the program is there, differs from before, and two looks in a row found it the same:
    /// a setup can close while another process is still copying.
    /// </summary>
    public bool Changed()
    {
        ExeInfo now = Read();
        bool settled = now == last;
        last = now;
        return settled && now.Exists && now != before;
    }

    /// <summary>Whether the program is there and isn't the one from before, without waiting for a second look.</summary>
    public bool Differs() => Read() is { Exists: true } now && now != before;

    private ExeInfo Read()
    {
        ExeInfo exe = ctx.Probe.Probe(app.ExpandedExe);

        // a program without a version inside may keep its date: then only Windows' own list says that it changed
        return exe.Exists && string.IsNullOrWhiteSpace(exe.ProductVersion)
            ? exe with { ProductVersion = WindowsVersion.Of(app.ExpandedExe, app.Name, null, ctx.Installed?.Apps() ?? []) }
            : exe;
    }
}
