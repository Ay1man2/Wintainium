using System.Diagnostics;
using System.IO;
using System.Windows.Automation;

namespace Wintainium.WindowTest;

/// <summary>
/// The first install, in temporary folders: Cancel leaves nothing behind; Install makes only the ticked
/// shortcut and starts the installed copy with the short Setup; a second start of the download doesn't
/// ask again; a newer download says that it updated and can be deleted; it closes an open copy itself, and so does uninstalling; the shortcut step of Setup adds and removes shortcuts; and signing out of Windows during
/// the first Setup ends Wintainium.
/// </summary>
internal static class InstallCheck
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(60);

    public static void Run(string exe, Action<string> shot)
    {
        string root = Directory.CreateTempSubdirectory("wintainium-install-test-").FullName;
        string install = Path.Combine(root, "install");
        string installed = Path.Combine(install, "Wintainium.exe");
        string links = Path.Combine(root, "links");
        string desktop = Path.Combine(links, "Desktop", "Wintainium.lnk");
        string start = Path.Combine(links, "Programs", "Wintainium.lnk");
        Directory.CreateDirectory(Path.GetDirectoryName(desktop)!);
        Directory.CreateDirectory(Path.GetDirectoryName(start)!);
        try
        {
            using (Process p = Start(exe, install, links))
            {
                AutomationElement asked = Window("the install window", () => p, "Install Wintainium");
                shot("window");
                Press(asked, "Cancel");
                Exit(p, 1);
            }

            Check(!Directory.Exists(install), "Cancel left an install folder");
            Check(!File.Exists(desktop) && !File.Exists(start), "Cancel left a shortcut");

            using (Process p = Start(exe, install, links))
            {
                AutomationElement asked = Window("the install window", () => p, "Install Wintainium");
                Tick(asked, "Start menu shortcut");
                Press(asked, "Install");
                Exit(p, 0);
            }

            using (Process p = Wait("the installed copy", () => Running(installed)))
            {
                AutomationElement setup = Window("Setup", () => p, "Wintainium setup");
                shot("setup");
                Text(setup, "Step 1 of 3");
                ShortcutCheck.Good(desktop, installed);
                Check(!File.Exists(start), "the unticked shortcut was made");
                Press(setup, "Cancel");
                CloseMain(p);
            }

            // the installed copy is current now: the download only starts it, without a question or Setup
            using (Process p = Start(exe, install, links))
            {
                Exit(p, 0);
            }

            using (Process p = Wait("the installed copy", () => Running(installed)))
            {
                CloseMain(p);
            }

            // X-59: over an older install, the installed copy says what happened and can remove the download
            string downloaded = Path.Combine(root, "saved", "Wintainium.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(downloaded)!);
            File.Copy(exe, downloaded);
            File.WriteAllText(Path.Combine(install, "installed-version.txt"), "0.1.0.0");
            using (Process p = Start(downloaded, install, links))
            {
                Exit(p, 0);
            }

            using (Process p = Wait("the updated copy", () => Running(installed)))
            {
                AutomationElement told = Window("the box after the update", () => p, "Wintainium");
                shot("updated");
                Title(told, "Wintainium successfully updated");
                Text(told, "v0.1.0");
                Press(told, "Delete the file");
                CloseMain(p);
            }

            Check(!File.Exists(downloaded), "the download is still there");
            Check(File.Exists(installed), "the installed copy is gone");

            CloseOpenCopy(exe, downloaded, install, installed, links, shot);

            // an unticked shortcut of another copy isn't ours to remove
            string otherCopy = Path.Combine(root, "other", "Wintainium.exe");
            Directory.CreateDirectory(Path.GetDirectoryName(otherCopy)!);
            File.WriteAllText(otherCopy, "another copy");
            ShortcutCheck.Write(start, otherCopy, "", otherCopy);
            byte[] otherBefore = File.ReadAllBytes(start);
            using (Process p = Start(installed, install, links, "--setup"))
            {
                AutomationElement setup = Window("Setup", () => p, "Wintainium setup");
                for (int i = 0; i < 3; i++)
                {
                    Press(setup, "Next");
                }

                Check(!IsTicked(setup, "Start menu shortcut"), "Setup takes a shortcut to another copy for its own");
                Press(setup, "Finish");
                CloseMain(p);
            }

            Check(File.Exists(start) && File.ReadAllBytes(start).AsSpan().SequenceEqual(otherBefore), "the shortcut to another copy changed");
            File.Delete(start);

            using (Process p = Start(installed, install, links, "--setup"))
            {
                AutomationElement setup = Window("Setup", () => p, "Wintainium setup");
                Text(setup, "Step 1 of 4");
                for (int i = 0; i < 3; i++)
                {
                    Press(setup, "Next");
                }

                Text(setup, "Step 4 of 4");
                shot("shortcuts");
                Check(IsTicked(setup, "Desktop shortcut") && !IsTicked(setup, "Start menu shortcut"), "Setup doesn't show which shortcuts there are");
                Tick(setup, "Desktop shortcut");
                Tick(setup, "Start menu shortcut");
                Press(setup, "Finish");
                Wait("the new shortcut", () => File.Exists(start) ? start : null);
                CloseMain(p);
            }

            ShortcutCheck.Good(start, installed);
            Check(!File.Exists(desktop), "the shortcut is still there after unticking it");

            // X-52: with a new data folder, because only the first Setup saves something when it closes
            string data = Path.Combine(root, "data");
            Directory.CreateDirectory(data);
            using (Process p = Start(installed, install, links, "--data", data))
            {
                Text(Window("Setup", () => p, "Wintainium setup"), "Step 1 of 4");
                Native.AskToEndSession(p.Id);
                Exit(p, 0);
            }

            // X-60: uninstalling closes an open copy, after its questions
            using (Process open = Start(installed, install, links))
            using (Process p = Start(installed, install, links, "--uninstall"))
            {
                Answer(p, "will be closed first", "Cancel");
                Exit(p, 1);
                Check(!open.HasExited, "Cancel closed the open copy");
                using Process again = Start(installed, install, links, "--uninstall");
                Answer(again, "will be closed first", "OK");
                Answer(again, "Also delete your app list", "No");
                Exit(open, 0);
                Answer(again, "has been removed", "OK");
                Exit(again, 0);
                Wait("the installed copy to go", () => File.Exists(installed) ? null : "gone");
                Check(File.Exists(Path.Combine(install, "wintainium-settings.json")), "No deleted the settings");
            }
        }
        finally
        {
            using (Process? left = Running(installed))
            {
                left?.Kill();
                left?.WaitForExit();
            }

            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                Console.WriteLine($"Could not delete {root}: {ex.Message}");
            }
        }
    }

    /// <summary>X-60: a newer download closes the open installed copy itself, and waits while that copy has a window of its own open.</summary>
    private static void CloseOpenCopy(string exe, string downloaded, string install, string installed, string links, Action<string> shot)
    {
        File.Copy(exe, downloaded);
        using (Process open = Start(installed, install, links))
        {
            AutomationElement main = AutomationElement.FromHandle(MainOf(open));
            Wait("the Add app window", () =>
            {
                PressAdd(main);
                Thread.Sleep(500);
                return Native.VisibleWindows(open.Id).Any(w => w.Title == "Add an app") ? "open" : null;
            });
            AutomationElement add = Window("the Add app window", () => open, "Add an app");

            File.WriteAllText(Path.Combine(install, "installed-version.txt"), "0.1.0.0");
            using Process p = Start(downloaded, install, links);
            AutomationElement box = Window("the update question", () => p, "Wintainium");
            shot("update-while-open");
            Press(box, "Update now");
            Title(box, "Wintainium is still open");
            shot("still-open");
            Check(!open.HasExited, "the open copy was ended");
            Press(add, "Cancel");
            MainOf(open);
            Press(box, "Try again");
            Exit(open, 0);
            Exit(p, 0);
        }

        CloseUpdated(installed);

        // after UPDATE on Wintainium's own row nothing is asked
        using (Process open = Start(installed, install, links))
        {
            MainOf(open);
            File.WriteAllText(Path.Combine(install, "installed-version.txt"), "0.1.0.0");
            Environment.SetEnvironmentVariable("WINTAINIUM_UPDATE_AGREED", installed);
            using Process p = Start(downloaded, install, links);
            Environment.SetEnvironmentVariable("WINTAINIUM_UPDATE_AGREED", null);
            Exit(open, 0);
            Exit(p, 0);
        }

        CloseUpdated(installed);
        File.Delete(downloaded);
    }

    /// <summary>
    /// Presses Add app if it can be pressed now: it does nothing before the list is loaded, and the first check
    /// for updates turns it off for a moment.
    /// </summary>
    private static void PressAdd(AutomationElement main)
    {
        try
        {
            if (main.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "BtnAdd")) is AutomationElement add)
            {
                AppWindow.Press(add);
            }
        }
        catch (ElementNotEnabledException)
        {
            // the caller tries again
        }
    }

    private static void CloseUpdated(string installed)
    {
        using Process p = Wait("the updated copy", () => Running(installed));
        AutomationElement told = Window("the box after the update", () => p, "Wintainium");
        Title(told, "Wintainium successfully updated");
        Press(told, "OK");
        CloseMain(p);
    }

    /// <summary>Answers a message box that has this text in it.</summary>
    private static void Answer(Process p, string text, string button)
    {
        AutomationElement box = Wait($"the message \"{text}\"", () => Native.VisibleWindows(p.Id)
            .Select(w => AutomationElement.FromHandle(w.Handle))
            .FirstOrDefault(w => w.FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>().Any(t => t.Current.Name.Contains(text, StringComparison.Ordinal))));
        Press(box, button);
    }

    private static Process Start(string exe, string install, string links, params string[] args)
    {
        var start = new ProcessStartInfo(exe, args) { UseShellExecute = false };
        start.Environment["WINTAINIUM_INSTALL_DIR"] = install;
        start.Environment["WINTAINIUM_SHORTCUT_DIR"] = links;
        start.Environment.Remove("GITHUB_TOKEN");
        start.Environment.Remove("GH_TOKEN");
        return Process.Start(start) ?? throw new StepFailedException($"{exe} did not start");
    }

    private static Process? Running(string exe)
    {
        Process? found = null;
        foreach (Process p in Process.GetProcessesByName("Wintainium"))
        {
            try
            {
                if (found is null && string.Equals(p.MainModule?.FileName, exe, StringComparison.OrdinalIgnoreCase))
                {
                    found = p;
                    continue;
                }
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
            {
                // just started or just ended
            }

            p.Dispose();
        }

        return found;
    }

    private static AutomationElement Window(string what, Func<Process> process, string title)
    {
        IntPtr handle = Wait(what, () =>
        {
            foreach ((IntPtr h, string t) in Native.VisibleWindows(process().Id))
            {
                if (t == title)
                {
                    return (IntPtr?)h;
                }
            }

            return null;
        })!.Value;
        return AutomationElement.FromHandle(handle);
    }

    private static void CloseMain(Process p)
    {
        Native.AskToClose(MainOf(p));
        Exit(p, null);
    }

    /// <summary>The main window, once no other window of it is open.</summary>
    private static IntPtr MainOf(Process p) =>
        Wait("the main window", () =>
        {
            var open = Native.VisibleWindows(p.Id).Where(w => w.Title.Length > 0).ToList();
            return open.Count == 1 && open[0].Title.StartsWith("Wintainium ", StringComparison.Ordinal) && open[0].Title != "Wintainium setup"
                ? (IntPtr?)open[0].Handle
                : null;
        })!.Value;

    private static void Exit(Process p, int? code)
    {
        if (!p.WaitForExit((int)Patience.TotalMilliseconds))
        {
            p.Kill();
            throw new StepFailedException("Wintainium did not exit");
        }

        // the exit code of a process this test didn't start itself can't be read
        Check(code is null || p.ExitCode == code, $"exit code: expected {code}");
    }

    private static AutomationElement Find(AutomationElement window, ControlType type, string name) =>
        Wait($"\"{name}\"", () => window.FindFirst(
            TreeScope.Descendants,
            new AndCondition(
                new PropertyCondition(AutomationElement.ControlTypeProperty, type),
                new PropertyCondition(AutomationElement.NameProperty, name))));

    private static void Text(AutomationElement window, string text) => Find(window, ControlType.Text, text);

    /// <summary>A box's own title comes from its template, which UI Automation shows only in its raw view.</summary>
    private static void Title(AutomationElement box, string text)
    {
        var raw = new CacheRequest { TreeFilter = Automation.RawViewCondition };
        using (raw.Activate())
        {
            Text(box, text);
        }
    }

    private static void Press(AutomationElement window, string button) => AppWindow.Press(Find(window, ControlType.Button, button));

    private static TogglePattern Box(AutomationElement window, string name) =>
        (TogglePattern)Find(window, ControlType.CheckBox, name).GetCurrentPattern(TogglePattern.Pattern);

    private static void Tick(AutomationElement window, string name) => Box(window, name).Toggle();

    private static bool IsTicked(AutomationElement window, string name) => Box(window, name).Current.ToggleState == ToggleState.On;

    private static T Wait<T>(string what, Func<T?> find)
    {
        var time = Stopwatch.StartNew();
        while (true)
        {
            if (find() is T found)
            {
                return found;
            }

            if (time.Elapsed > Patience)
            {
                throw new StepFailedException($"waited for {what}, but it didn't appear");
            }

            Thread.Sleep(100);
        }
    }

    private static void Check(bool ok, string otherwise)
    {
        if (!ok)
        {
            throw new StepFailedException(otherwise);
        }
    }
}
