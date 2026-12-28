using System.ComponentModel;
using System.Windows;

namespace Wintainium.App.Ui;

/// <summary>
/// Asks before the first install: what goes where, and which shortcuts to make. Nothing is written
/// before Install is pressed.
/// </summary>
public partial class InstallWindow : Window
{
    private readonly Func<bool, bool, bool> install;
    private bool installing;

    /// <param name="install">Installs with a Desktop and/or Start menu shortcut, off the UI thread. False when it failed.</param>
    public InstallWindow(string version, string folder, Func<bool, bool, bool> install)
    {
        InitializeComponent();
        MaxHeight = SystemParameters.WorkArea.Height;
        VersionText.Text = version;
        FolderText.Text = folder;
        this.install = install;
        Loaded += (_, _) => Activate();
    }

    /// <summary>True when the install worked.</summary>
    public bool Installed { get; private set; }

    protected override void OnClosing(CancelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        e.Cancel = installing; // a half-finished install can't be cancelled; it takes a few seconds
        base.OnClosing(e);
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        bool desktop = DesktopTick.IsChecked == true;
        bool start = StartTick.IsChecked == true;
        installing = true;
        IsEnabled = false;
        InstallButton.Content = "Installing...";
        try
        {
            Installed = await Task.Run(() => install(desktop, start));
        }
        finally
        {
            installing = false;
        }

        Close();
    }
}
