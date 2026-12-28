using System.Runtime.Versioning;
using Wintainium.Core.Logging;

namespace Wintainium.App.SelfSetup;

/// <summary>The Desktop and Start menu shortcuts of the copy that is running, for the last step of Setup.</summary>
[SupportedOSPlatform("windows")]
public sealed class OwnShortcuts(ILog log)
{
    private readonly (bool Desktop, bool StartMenu) before = WindowsIntegration.OwnShortcuts(AppContext.BaseDirectory);

    public bool Desktop => before.Desktop;

    public bool StartMenu => before.StartMenu;

    /// <summary>Makes the ticked ones, and removes those that were there and aren't ticked any more.</summary>
    public void Save(bool desktop, bool startMenu)
    {
        WindowsIntegration.RemoveShortcuts(AppContext.BaseDirectory, before.Desktop && !desktop, before.StartMenu && !startMenu, log);
        WindowsIntegration.CreateShortcuts(Environment.ProcessPath, desktop, startMenu, log);
    }
}
