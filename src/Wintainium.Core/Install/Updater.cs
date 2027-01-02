using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
using Wintainium.Core.SelfInstall;
using Wintainium.Core.Session;
using Wintainium.Core.Status;

namespace Wintainium.Core.Install;

/// <summary>How an update ended.</summary>
public enum UpdateResult
{
    /// <summary>Failed, declined or cancelled; the log says why.</summary>
    NotDone,

    /// <summary>The app was updated, or handed over to an installer, page or folder.</summary>
    Done,

    /// <summary>Not started, because the app is running.</summary>
    Running,
}

/// <summary>Updating apps by their update methods (Update-App, Invoke-Method, Get-AssetFile, Update-All).</summary>
public sealed class Updater
{
    private readonly InstallContext ctx;
    private readonly AppList? list;
    private readonly Downloader downloader;
    private readonly Func<AppEntry, CancellationToken, Task<ReleaseInfo?>>? latestRelease;

    /// <param name="list">The app list, so mods can record the release now installed.</param>
    /// <param name="latestRelease">Looks an app's release up without the cache; null when the rows are always fresh.</param>
    public Updater(InstallContext ctx, AppList? list, Func<AppEntry, CancellationToken, Task<ReleaseInfo?>>? latestRelease = null)
    {
        this.latestRelease = latestRelease;
        this.ctx = ctx ?? throw new ArgumentNullException(nameof(ctx));
        this.list = list;
        downloader = new Downloader(ctx);
    }

    public Downloader Downloader => downloader;

    /// <summary>Asks which method when there are several (Enter = the first), then runs it.</summary>
    public async Task UpdateAppAsync(AppRow row, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ctx.Log.Write("");
        ctx.Log.Write($"{row.App}: installed {row.Installed}, latest {row.Latest} ({row.Released})", LogColor.Cyan);
        string method = row.Methods[0];
        if (row.Methods.Count > 1)
        {
            int? pick = ctx.Prompts.Choose($"How do you want to update {row.App}?", [.. row.Methods.Select(StatusEngine.MethodLabel)], enterPicks: 0);
            if (pick is not int i || i < 0 || i >= row.Methods.Count)
            {
                return;
            }

            method = row.Methods[i];
        }

        await CloseAndRunAsync(row, method, yes: false, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The Update button of a row: the first method, at once. The click stands in for the zip "Continue?"
    /// (the backup is still made), and an installer opens and is waited for. EmuDeck, which makes no backup, still asks.
    /// </summary>
    public async Task UpdateNowAsync(AppRow row, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ctx.Log.Write("");
        ctx.Log.Write($"{row.App}: installed {row.Installed}, latest {row.Latest} ({row.Released})", LogColor.Cyan);
        string method = row.Methods[0];
        await CloseAndRunAsync(row, method, yes: method.Equals("zip", StringComparison.OrdinalIgnoreCase), cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// X-64: offers to close the app when it is open, before anything is downloaded, runs the method and opens the
    /// app again, also when the update failed.
    /// </summary>
    private async Task CloseAndRunAsync(AppRow row, string method, bool yes, CancellationToken cancel)
    {
        bool reopen = false;
        if (ChangesFiles(method) && !CloseIfOpen(row, method, out reopen))
        {
            return;
        }

        try
        {
            await TryMethodAsync(row, method, yes, cancel).ConfigureAwait(false);
        }
        finally
        {
            if (reopen)
            {
                Reopen(row);
            }
        }
    }

    /// <summary>Offers to close the app when it is open. False when it stays open; <paramref name="reopen"/> says whether to open it again after the update.</summary>
    private bool CloseIfOpen(AppRow row, string method, out bool reopen)
    {
        reopen = false;
        if (!ZipInstaller.IsRunning(row.Entry, ctx.Shell))
        {
            return true;
        }

        OpenApp? open = CanClose(row, method) ? Open(row) : null;
        if (open is null || !ctx.Prompts.CloseApps(new CloseQuestion([open], ctx.Shell, several: false)))
        {
            ctx.Log.Write($"  {row.App} is running. Close it and try again.", LogColor.Red);
            return false;
        }

        reopen = !open.AsAdministrator;
        return true;
    }

    private OpenApp Open(AppRow row) => new(row.App, row.Entry.ExpandedExe, ctx.Shell.RunsAsAdministrator(row.Entry.ExpandedExe));

    /// <summary>Not Wintainium itself, and not an app that only opens EmuDeck: that one has to stay closed until EmuDeck is done.</summary>
    private bool CanClose(AppRow row, string method) =>
        !row.Entry.IsSelf && (!method.Equals("emudeck", StringComparison.OrdinalIgnoreCase) || EmuDeckBridge.UpdatesHere(row.Entry, ctx));

    /// <summary>Opens an app that was closed for its update. The list has its path, which the update may have changed.</summary>
    private void Reopen(AppRow row)
    {
        AppEntry app = list?.Find(row.App) ?? row.Entry;
        string exe = app.ExpandedExe;
        if (!File.Exists(exe) || ctx.Shell.IsRunning(exe))
        {
            return;
        }

        try
        {
            if (ctx.Shell.TryStart(exe, Path.GetDirectoryName(exe) ?? "", ctx.Log))
            {
                ctx.Log.Write($"  Opened {row.App} again.");
            }
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException)
        {
            ctx.Log.Write($"  Could not open {row.App} again: {ex.Message}", LogColor.Yellow);
        }
    }

    /// <summary>One box for all the open apps of Update all, before the first download. The apps to open again at the end, and the programs to leave alone.</summary>
    private (List<AppRow> Reopen, List<string> Skip) CloseForUpdateAll(IEnumerable<AppRow> rows)
    {
        var open = new List<(AppRow Row, OpenApp App)>();
        foreach (AppRow row in rows)
        {
            if (ChangesFiles(row.Methods[0]) && CanClose(row, row.Methods[0]) && ZipInstaller.IsRunning(row.Entry, ctx.Shell)
                && !open.Any(o => EntryEdits.SamePath(o.App.Exe, row.Entry.ExpandedExe)))
            {
                open.Add((row, Open(row)));
            }
        }

        if (open.Count > 0)
        {
            ctx.Prompts.CloseApps(new CloseQuestion([.. open.Select(o => o.App)], ctx.Shell, several: true));
        }

        // what is still open now was skipped. It stays out of the run, also when it closes before its turn
        var skip = open.Where(o => ctx.Shell.IsRunning(o.App.Exe)).Select(o => o.App.Exe).ToList();
        return ([.. open.Where(o => !o.App.AsAdministrator && !skip.Contains(o.App.Exe)).Select(o => o.Row)], skip);
    }

    /// <summary>
    /// One tick list of every outdated app, then each ticked one in turn by its first method, without the
    /// confirmations inside; leftover files are only logged. Apps that stay open are skipped; one that fails doesn't stop the others. Cancel ends the run.
    /// </summary>
    public async Task UpdateAllAsync(IReadOnlyList<AppRow> rows, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(rows);
        var todo = rows.Where(r => r.Status == Statuses.Update).ToList();
        if (todo.Count == 0)
        {
            ctx.Log.Write("Nothing to update.");
            return;
        }

        IReadOnlyList<int>? ticked = ctx.Prompts.ChooseSeveral(
            "Which apps do you want to update?", [.. todo.Select(r => $"{r.App}  ({r.Installed} to {r.Latest}, {r.Via})")]);
        if (ticked is null)
        {
            ctx.Log.Write("  Cancelled.");
            return;
        }

        var done = new List<string>();
        var running = new List<string>();
        var failed = new List<string>();
        var downloaded = new List<string>();
        var notStarted = new List<string>();
        // setups need clicking through, so they come one after another once everything else is done. Wintainium's own
        // goes last of all: it closes Wintainium, which would end the run
        AppRow[] order = [.. ticked.Select(i => todo[i]).OrderBy(r => r.Entry.IsSelf && UsesInstaller(r) ? 2 : UsesInstaller(r) || MayBeSetup(r) ? 1 : 0)];
        string[] setups = [.. order.Where(IsSetup).Select(r => r.App)];
        (List<AppRow> reopen, List<string> skip) = CloseForUpdateAll(order);
        foreach (AppRow row in order)
        {
            if (cancel.IsCancellationRequested)
            {
                notStarted.Add(row.App);
                continue;
            }

            string method = row.Methods[0];
            ctx.Log.Write("");
            ctx.Log.Write($"{row.App}: {row.Installed} to {row.Latest}, {StatusEngine.MethodLabel(method)}", LogColor.Cyan);
            if (ChangesFiles(method) && (skip.Any(s => EntryEdits.SamePath(s, row.Entry.ExpandedExe)) || ZipInstaller.IsRunning(row.Entry, ctx.Shell)))
            {
                ctx.Log.Write($"  {row.App} is running. Skipped.", LogColor.Yellow);
                running.Add(row.App);
                continue;
            }

            UpdateResult result = UpdateResult.NotDone;
            try
            {
                result = await TryMethodAsync(row, method, yes: true, cancel, offerFolder: false, SetupStep(setups, Array.IndexOf(setups, row.App))).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // one app's error is logged and the others go on
            catch (Exception ex)
#pragma warning restore CA1031
            {
                ctx.Log.Write($"  Error: {ex.Message}", LogColor.Red);
            }

            (result switch { UpdateResult.Done => InPlace.IsDownload(row.Entry.Update[0]) ? downloaded : done, UpdateResult.Running => running, _ => failed }).Add(row.App);
        }

        // at the end, so Windows' own question about a new program doesn't hold up the other updates
        if (reopen.Count > 0)
        {
            ctx.Log.Write("");
            reopen.ForEach(Reopen);
        }

        ctx.Log.Write("");
        Report("Finished", done, LogColor.Green);
        Report("Only downloaded (put the new file in place yourself)", downloaded, LogColor.Yellow);
        Report("Skipped because they are running (close them, then update again)", running, LogColor.Yellow);
        Report("Not updated (see above)", failed, LogColor.Yellow);
        Report("Not started", notStarted, LogColor.Yellow);
    }

    /// <summary>
    /// "Undo last update" (X-28): asks, then puts the version before the app's last update back. The
    /// version just undone can be skipped in the same step, so it isn't offered again right away.
    /// True when it was undone.
    /// </summary>
    public bool Undo(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        ILog log = ctx.Log;
        AppEntry app = row.Entry;
        log.Write("");
        if (UndoUpdate.Find(app, out string whyNot) is not UndoUpdate undo)
        {
            log.Write($"  {whyNot}", LogColor.Yellow);
            return false;
        }

        (string from, string to) = undo.Versions;
        if (ZipInstaller.IsRunning(app, ctx.Shell))
        {
            log.Write($"  {row.App} is running. Close it and try again.", LogColor.Red);
            return false;
        }

        log.Write($"  This puts the files of {row.App} {from} back, from the backup of {undo.BackupTime.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)}.");
        log.Write($"  App folder: {undo.Folder}");
        log.Write($"  Backup: {undo.Backup}");
        log.Write("  Saves, settings and other files that changed after the update stay as they are now.");
        string question = $"Undo the update of {row.App} from {from} to {to}?";
        bool latest = row.LatestTag.Length == 0 || string.Equals(row.LatestTag, to, StringComparison.OrdinalIgnoreCase);
        bool? skip = null;
        // a paused app is offered nothing, so there is nothing to skip (X-70)
        if (latest && !app.Paused && SkippedVersion.CannotSkip(app, to) is null)
        {
            int? pick = ctx.Prompts.Choose(question, [$"Undo, and skip {to} until a newer version is out", $"Undo, and keep offering {to}"], enterPicks: 0);
            if (pick is null)
            {
                log.Write("  Cancelled.");
                return false;
            }

            skip = pick == 0;
        }
        else if (!ctx.Prompts.Confirm(question))
        {
            log.Write("  Cancelled.");
            return false;
        }

        string current = app.ExpandedExe;
        if (!undo.Run(app, ctx, oldProgram => SaveProgram(app, current, oldProgram)))
        {
            return false;
        }

        if (undo.OldProgram is string oldProgram)
        {
            ExeInstaller.MoveShortcuts(Path.GetFullPath(current), oldProgram, ctx);
        }

        if (list?.Find(row.App) is AppEntry entry)
        {
            if (entry.HasInstalledTag && undo.OldTag.Length > 0)
            {
                entry.InstalledTag = undo.OldTag;
            }

            if (undo.OldRelease is JsonNode release)
            {
                entry.Json.SetField(InstalledRelease.Field, release.DeepClone());
            }
            else
            {
                entry.Json.RemoveField(InstalledRelease.Field);
            }

            if (skip is bool s)
            {
                entry.SkipTag = s ? to : "";
            }

            list.Save();
            if (skip == true)
            {
                log.Write($"  {to} is skipped. The next version will show as UPDATE again. To take this back, right-click the app and choose Stop skipping.", LogColor.Green);
            }
        }

        return true;
    }

    private void Report(string what, List<string> apps, LogColor color)
    {
        if (apps.Count > 0)
        {
            ctx.Log.Write($"{what}: {string.Join(", ", apps)}", color);
        }
    }

    /// <summary>Methods that write into the app's folder, which can't work while the app runs.</summary>
    private static bool ChangesFiles(string method) =>
        method.ToLowerInvariant() is "zip" or "emudeck" or ExeInstaller.Method;

    /// <summary><see cref="InvokeMethodAsync"/>, where Cancel is an answer and not an error.</summary>
    private async Task<UpdateResult> TryMethodAsync(AppRow row, string method, bool yes, CancellationToken cancel, bool offerFolder = true, string step = "")
    {
        ctx.Progress?.Working(canCancel: true);
        try
        {
            return await InvokeMethodAsync(row, method, yes, offerFolder, step, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            ctx.Log.Write($"  Cancelled. {row.App} was not changed.", LogColor.Yellow);
            return UpdateResult.NotDone;
        }
    }

    /// <summary>Runs one method.</summary>
    public async Task<UpdateResult> InvokeMethodAsync(AppRow row, string method, bool yes, bool offerFolder = true, string step = "", CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ILog log = ctx.Log;
        AppEntry app = row.Entry;
        if (InPlace.CanSettle(app) && File.Exists(app.ExpandedExe) && row.Methods[0].Equals(method, StringComparison.OrdinalIgnoreCase))
        {
            return await SettleAsync(row, step, cancel).ConfigureAwait(false);
        }

        switch (method?.ToLowerInvariant())
        {
            case "emudeck":
                return await EmuDeckBridge.InstallAsync(app, ctx, yes, cancel).ConfigureAwait(false);
            case "inapp":
            {
                log.Write($"  Starting {row.App}.", LogColor.Cyan);
                if (app.Hint.Length > 0)
                {
                    log.Write($"  Then: {app.Hint}");
                }

                // "launch" overrides the exe when the updater lives in a launcher or script
                string start = app.Launch.Length > 0 ? app.ExpandedLaunch : row.Exe;
                if (!File.Exists(start))
                {
                    log.Write($"  Not found: {start}", LogColor.Red);
                    return UpdateResult.NotDone;
                }

                return ctx.Shell.TryStart(start, Path.GetDirectoryName(start) ?? "", log) ? UpdateResult.Done : UpdateResult.NotDone;
            }

            case "installer":
            {
                (string? file, string newRule) = await GetFileAsync(row, cancel).ConfigureAwait(false);
                if (file is null)
                {
                    return UpdateResult.NotDone;
                }

                log.Write($"  Saved to {file}");
                if (app.IsSelf)
                {
                    // X-60: the new exe closes this window, so there is nothing to wait for. After Update all it asks
                    // first, so the results stay readable
                    bool Start() => ctx.Shell.TryStart(file, Path.GetDirectoryName(file) ?? "", log);
                    log.Write(row.StatusBeforePause == Statuses.Update ? $"  {row.App} closes and opens again with the new version." : $"  Starting {Path.GetFileName(file)}.", LogColor.Cyan);
                    if (!(yes ? Start() : OwnUpdate.StartAgreed(Start)))
                    {
                        return UpdateResult.NotDone;
                    }

                    Remember(row, newRule);
                    return UpdateResult.Done;
                }

                return RunSetup(row, file, newRule, step);
            }

            case "zip":
            {
                (string? file, string newRule) = await GetFileAsync(row, cancel).ConfigureAwait(false);
                if (file is null)
                {
                    return UpdateResult.NotDone;
                }

                bool replaced = false;
                UpdateResult result = await ZipInstaller.InstallAsync(app, file, ctx, yes, offerFolder, new UpdateVersions(row.Installed, row.LatestTag), () => replaced = true, cancel).ConfigureAwait(false);
                if (result == UpdateResult.Done)
                {
                    SaveInstalledRelease(row, replaced);

                    Remember(row, newRule);
                }

                return result;
            }

            case ExeInstaller.Method:
            {
                (string? file, string newRule) = await GetFileAsync(row, cancel, asset => FolderToReplace(row, asset)).ConfigureAwait(false);
                return file is null ? UpdateResult.NotDone : Replace(row, file, newRule, cancel);
            }

            case "download":
            {
                (string? file, string newRule) = await GetFileAsync(row, cancel).ConfigureAwait(false);
                return file is null ? UpdateResult.NotDone : ShowDownload(row, file, newRule);
            }

            default:
                if (row.Page.Length == 0)
                {
                    log.Write("  No release page is set for this app. Add its repo or url to wintainium-apps.json.", LogColor.Yellow);
                    return UpdateResult.NotDone;
                }

                return WebPage.Open(row.Page, ctx.Shell, log) ? UpdateResult.Done : UpdateResult.NotDone;
        }
    }

    /// <summary>
    /// Updates an app that was only downloaded until now and that nobody chose a way for. A file that is called a setup runs,
    /// one that is clearly the app itself takes the old one's place, and for any other .exe the person is asked once
    /// which of the two it is (X-63, X-72).
    /// </summary>
    private async Task<UpdateResult> SettleAsync(AppRow row, string step, CancellationToken cancel)
    {
        AppEntry app = row.Entry;
        bool reopen = false;
        bool running = false;
        bool? setup = null; // neither: a zip and the like are only downloaded
        try
        {
            (string? file, string newRule) = await GetFileAsync(row, cancel, asset =>
            {
                if (SetupFiles.ByName(asset.Name) == true)
                {
                    setup = true;
                }
                else if (InPlace.IsExe(asset.Name))
                {
                    setup = row.Methods[0].Equals(ExeInstaller.Method, StringComparison.OrdinalIgnoreCase) && InPlace.Fits(app.ExpandedExe, asset.Name)
                        ? false
                        : ctx.Prompts.IsSetupFile(new SetupFileQuestion(row.App, asset.Name, Path.GetDirectoryName(app.ExpandedExe) ?? "") { From = row.InstalledCell.Text, To = NewVersion(row) });
                    if (setup is null)
                    {
                        return null;
                    }

                    // only now it is known that the program's file changes, so an open app closes here (X-64)
                    if (setup == false && !CloseIfOpen(row, ExeInstaller.Method, out reopen))
                    {
                        running = true;
                        return null;
                    }
                }

                return setup == false ? FolderToReplace(row, asset) : ctx.DownloadDir;
            }).ConfigureAwait(false);
            if (file is null)
            {
                return running ? UpdateResult.Running : UpdateResult.NotDone;
            }

            if (setup == true)
            {
                ctx.Log.Write($"  Saved to {file}");
            }

            return setup switch
            {
                true => RunSetup(row, file, newRule, step),
                false => Replace(row, file, newRule, cancel),
                null => ShowDownload(row, file, newRule),
            };
        }
        finally
        {
            if (reopen)
            {
                Reopen(row);
            }
        }
    }

    /// <summary>Where the download goes that takes the program's place, or null when the question about its name was cancelled.</summary>
    private string? FolderToReplace(AppRow row, ReleaseAsset asset) =>
        AgreeOnName(row, asset.Name) ? ExeInstaller.DownloadFolder(row.Entry, ctx.DownloadDir) : null;

    private UpdateResult ShowDownload(AppRow row, string file, string newRule)
    {
        ctx.Log.Write($"  Saved to {file}");
        ctx.Shell.ShowInExplorer(file);
        Remember(row, newRule);
        return UpdateResult.Done;
    }

    private UpdateResult Replace(AppRow row, string file, string newRule, CancellationToken cancel)
    {
        AppEntry app = row.Entry;
        string old = app.ExpandedExe;
        UpdateResult result = ExeInstaller.Install(app, file, ctx, new UpdateVersions(row.Installed, row.LatestTag), now => SaveProgram(app, old, now), cancel);
        if (result == UpdateResult.Done)
        {
            SaveInstalledRelease(row, replaced: true);
            KeepMethod(row, ExeInstaller.Method, app.RenameFile);
            Remember(row, newRule);
        }

        return result;
    }

    private static string NewVersion(AppRow row) => row.LatestCell.Text.Replace(VersionText.CachedMark, "", StringComparison.Ordinal);

    /// <summary>Runs the setup that updates an app and waits until the app changed. It can be opened again when it was closed too soon.</summary>
    private UpdateResult RunSetup(AppRow row, string file, string newRule, string step)
    {
        ILog log = ctx.Log;
        var watch = new SetupWatch(row.Entry, ctx);
        SetupAnswer answer;
        do
        {
            log.Write($"  Starting {Path.GetFileName(file)}. Finish its setup.", LogColor.Cyan);
            if (ctx.Shell.TryStartSetup(file, Path.GetDirectoryName(file) ?? "", log) is not Task ended)
            {
                return UpdateResult.NotDone;
            }

            if (InPlace.CanSettle(row.Entry))
            {
                // it runs, so the next update doesn't ask again, also when this one is finished later
                KeepMethod(row, InPlace.Installer, row.Entry.RenameFile);
            }

            ctx.Progress?.Working(canCancel: false);
            answer = ctx.Prompts.WaitForSetup(new SetupQuestion(row.App, row.InstalledCell.Text, NewVersion(row), ended, watch.Changed) { Step = step });
        }
        while (answer == SetupAnswer.OpenAgain);

        if (answer == SetupAnswer.Updated)
        {
            SaveInstalledRelease(row, watch.Differs());
            Remember(row, newRule);
            log.Write($"  {row.App} is updated.", LogColor.Green);
            return UpdateResult.Done;
        }

        log.Write($"  {row.App} wasn't updated yet. If you finish its setup later, click Refresh.", LogColor.Yellow);
        return UpdateResult.NotDone;
    }

    /// <summary>Which setup this is and what comes next; "" when it's the only one.</summary>
    internal static string SetupStep(IReadOnlyList<string> setups, int at) => at < 0 || setups.Count < 2 ? ""
        : $"Setup {at + 1} of {setups.Count}, " + (at + 1 < setups.Count ? $"next is {setups[at + 1]}" : "the last one");

    /// <summary>The person may say that it is a setup (X-72).</summary>
    private static bool MayBeSetup(AppRow row) => InPlace.CanSettle(row.Entry) && InPlace.IsDownload(row.Methods[0]);

    private static bool UsesInstaller(AppRow row) => row.Methods[0].Equals("installer", StringComparison.OrdinalIgnoreCase);

    /// <summary>A setup that is waited for.</summary>
    private static bool IsSetup(AppRow row) => UsesInstaller(row) && !row.Entry.IsSelf;

    /// <summary>Picks, downloads and checks the release file. Null when there is nothing safe to use.</summary>
    public async Task<string?> GetAssetFileAsync(AppRow row, CancellationToken cancel = default) => (await GetFileAsync(row, cancel).ConfigureAwait(false)).File;

    /// <summary><see cref="GetAssetFileAsync"/>, with the rule to save when the person picked the file.</summary>
    /// <param name="folderFor">Where the chosen file goes, or null when the person cancelled; the download folder without it.</param>
    private async Task<(string? File, string NewRule)> GetFileAsync(AppRow row, CancellationToken cancel, Func<ReleaseAsset, string?>? folderFor = null)
    {
        ArgumentNullException.ThrowIfNull(row);
        ILog log = ctx.Log;
        (ReleaseAsset? asset, bool cancelled, string newRule) = AssetPicker.Pick(row, ctx.Prompts, log);
        if (cancelled)
        {
            // X-18: cancelling "Which file?" stops here; the release page is only for "nothing matched"
            log.Write("  Cancelled.");
            return (null, "");
        }

        if (asset is null)
        {
            log.Write("  No matching download on that release. Opening the release page instead.", LogColor.Yellow);
            if (row.Page.Length > 0)
            {
                WebPage.Open(row.Page, ctx.Shell, log);
            }

            return (null, "");
        }

        string? folder = folderFor is null ? ctx.DownloadDir : folderFor(asset);
        if (folder is null)
        {
            log.Write("  Cancelled.");
            return (null, "");
        }

        string? file = DownloadPaths.GetSafe(folder, asset.Name);
        if (file is null)
        {
            log.Write($"  Not downloading '{asset.Name}': the release gives it an unsafe file name.", LogColor.Red);
            return (null, "");
        }

        Directory.CreateDirectory(folder);
        DownloadOutcome got = await downloader.SaveAsync(asset.Url, file, Path.GetFileName(file), cancel).ConfigureAwait(false);
        if (got == DownloadOutcome.Removed)
        {
            await QuarantineHelp.ShowAsync(row.Assets, asset.Name, ctx, downloader, asset.Digest, c => CurrentDigestAsync(row.Entry, asset, c), cancel).ConfigureAwait(false);
            return (null, "");
        }

        if (got != DownloadOutcome.Ok)
        {
            return (null, "");
        }

        ChecksumOutcome check;
        try
        {
            check = await Checksums.VerifyAsync(row.Assets, asset.Name, file, ctx, downloader, asset.Digest, c => CurrentDigestAsync(row.Entry, asset, c), cancel).ConfigureAwait(false);
            cancel.ThrowIfCancellationRequested();
        }
        catch (OperationCanceledException)
        {
            Downloader.TryDelete(file);
            throw;
        }

        if (check == ChecksumOutcome.Removed)
        {
            await QuarantineHelp.ShowAsync(row.Assets, asset.Name, ctx, downloader, asset.Digest, c => CurrentDigestAsync(row.Entry, asset, c), cancel).ConfigureAwait(false);
            return (null, "");
        }

        if (check != ChecksumOutcome.Ok)
        {
            Downloader.TryDelete(file);
            return (null, "");
        }

        return (file, newRule);
    }

    /// <summary>GitHub's SHA-256 of the file as it is now, or "" when it can't be asked.</summary>
    internal async Task<string> CurrentDigestAsync(AppEntry app, ReleaseAsset asset, CancellationToken cancel)
    {
        if (latestRelease is null)
        {
            return asset.Digest;
        }

        try
        {
            ReleaseInfo? now = await latestRelease(app, cancel).ConfigureAwait(false);
            return now?.Assets.FirstOrDefault(a => a.Url == asset.Url)?.Digest ?? "";
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            // as in ReleaseLookup, any failure only means no newer answer: the mismatch stands
            return "";
        }
    }

    /// <summary>
    /// X-56: saves which file the person picked, so the next update gets the same kind without asking. Edit changes it.
    /// </summary>
    private void Remember(AppRow row, string rule)
    {
        if (rule.Length == 0 || list?.Find(row.App) is not AppEntry entry)
        {
            return;
        }

        string before = entry.Asset;
        entry.Asset = rule;
        try
        {
            list.Save();
            ctx.Log.Write($"  {row.App} will get this kind of file from now on. To change that, right-click it and choose Edit.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the update itself worked; the question just comes again next time
            entry.Asset = before;
            ctx.Log.Write($"  Could not remember the file you picked: {ex.Message}", LogColor.Yellow);
        }
    }

    /// <summary>
    /// Asks once what the program is called after an update (X-63), when its name has a version in it and the new file
    /// has another name. The answer is saved before the download, so a failed update doesn't ask again. False when cancelled.
    /// </summary>
    private bool AgreeOnName(AppRow row, string newFile)
    {
        AppEntry app = row.Entry;
        if (app.RenameFile is not null || !InPlace.IsProgram(newFile) || !File.Exists(app.ExpandedExe) || newFile.Equals(Path.GetFileName(app.ExpandedExe), StringComparison.OrdinalIgnoreCase)
            || RenameQuestion.For(row.App, app.ExpandedExe, newFile) is not RenameQuestion question)
        {
            return true;
        }

        if (ctx.Prompts.RenameFile(question with { From = row.InstalledCell.Text, To = NewVersion(row) }) is not bool rename)
        {
            return false;
        }

        KeepMethod(row, ExeInstaller.Method, rename);
        return true;
    }

    /// <summary>Saves how an app is updated from now on when nobody chose that yet, and what its file is called.</summary>
    private void KeepMethod(AppRow row, string method, bool? rename)
    {
        bool changed = false;
        foreach (AppEntry e in new[] { row.Entry, list?.Find(row.App) }.OfType<AppEntry>().Distinct())
        {
            if (InPlace.IsUnasked(e))
            {
                e.Update = InPlace.Instead(e.Update, method);
                changed = true;
            }

            if (e.RenameFile != rename)
            {
                e.RenameFile = rename;
                changed = true;
            }
        }

        if (!changed || list is null)
        {
            return;
        }

        try
        {
            list.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            ctx.Log.Write($"  Could not remember how {row.App} is updated: {ex.Message}", LogColor.Yellow);
        }
    }

    /// <summary>
    /// X-63: saves the program's new path for every entry that used the old one. When the list can't be
    /// saved, the entries are put back and the error goes on.
    /// </summary>
    private void SaveProgram(AppEntry app, string from, string to)
    {
        var before = new List<(AppEntry Entry, string Exe, string Launch)>();
        foreach (AppEntry e in (list?.Entries ?? []).Append(app).Distinct())
        {
            bool exe = EntryEdits.SamePath(e.ExpandedExe, from);
            bool launch = EntryEdits.SamePath(e.ExpandedLaunch, from);
            if (!exe && !launch)
            {
                continue;
            }

            before.Add((e, e.Exe, e.Launch));
            if (exe)
            {
                e.Exe = EntryEdits.KeepVariables(e.Exe, to);
            }

            if (launch)
            {
                e.Launch = EntryEdits.KeepVariables(e.Launch, to);
            }
        }

        try
        {
            list?.Save();
        }
        catch
        {
            foreach ((AppEntry e, string exe, string launch) in before)
            {
                e.Exe = exe;
                if (launch.Length > 0)
                {
                    e.Launch = launch;
                }
            }

            throw;
        }
    }

    /// <summary>
    /// Records the release now installed: as the tag for apps tracked by release (mods, data packs), and next to
    /// the program's date for the others (X-71). Those keep the earlier note when the update didn't touch their program.
    /// </summary>
    private void SaveInstalledRelease(AppRow row, bool replaced)
    {
        AppEntry? app = list?.Find(row.App);
        if (app is null || row.LatestTag.Length == 0)
        {
            return;
        }

        if (app.HasInstalledTag)
        {
            // the tag itself: v0.3.0 saved the shown text, which could end in " (cached)"
            app.InstalledTag = row.LatestTag;
            list!.Save();
            return;
        }

        if (!replaced)
        {
            return;
        }

        JsonNode? before = app.Json.GetField(InstalledRelease.Field)?.DeepClone();
        InstalledRelease.Write(app, row.LatestTag, row.LatestDate, ctx.Probe.Probe(app.ExpandedExe));
        try
        {
            list!.Save();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // the update itself worked; without the note the dates decide, as they always did
            if (before is null)
            {
                app.Json.RemoveField(InstalledRelease.Field);
            }
            else
            {
                app.Json.SetField(InstalledRelease.Field, before);
            }

            ctx.Log.Write($"  Could not note which release of {row.App} is installed: {ex.Message}", LogColor.Yellow);
        }
    }
}
