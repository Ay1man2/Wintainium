using Wintainium.Core.Data;
using Wintainium.Core.Logging;
using Wintainium.Core.Releases;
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

        await TryMethodAsync(row, method, yes: false, cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// The Update button of a row: the first method, at once. The click stands in for the zip "Continue?"
    /// (the backup is still made). Installers and EmuDeck, which makes no backup, still ask.
    /// </summary>
    public async Task UpdateNowAsync(AppRow row, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ctx.Log.Write("");
        ctx.Log.Write($"{row.App}: installed {row.Installed}, latest {row.Latest} ({row.Released})", LogColor.Cyan);
        string method = row.Methods[0];
        if (ChangesFiles(method) && ZipInstaller.IsRunning(row.Entry, ctx.Shell))
        {
            ctx.Log.Write($"  {row.App} is running. Close it and try again.", LogColor.Red);
            return;
        }

        await TryMethodAsync(row, method, yes: method.Equals("zip", StringComparison.OrdinalIgnoreCase), cancel).ConfigureAwait(false);
    }

    /// <summary>
    /// One tick list of every outdated app, then each ticked one in turn by its first method, without the
    /// confirmations inside; leftover files are only logged. Running apps are skipped; one that fails doesn't stop the others. Cancel ends the run.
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
        var notStarted = new List<string>();
        foreach (AppRow row in ticked.Select(i => todo[i]))
        {
            if (cancel.IsCancellationRequested)
            {
                notStarted.Add(row.App);
                continue;
            }

            string method = row.Methods[0];
            ctx.Log.Write("");
            ctx.Log.Write($"{row.App}: {row.Installed} to {row.Latest}, {StatusEngine.MethodLabel(method)}", LogColor.Cyan);
            if (ChangesFiles(method) && ZipInstaller.IsRunning(row.Entry, ctx.Shell))
            {
                ctx.Log.Write($"  {row.App} is running. Skipped.", LogColor.Yellow);
                running.Add(row.App);
                continue;
            }

            UpdateResult result = UpdateResult.NotDone;
            try
            {
                result = await TryMethodAsync(row, method, yes: true, cancel, offerFolder: false).ConfigureAwait(false);
            }
#pragma warning disable CA1031 // one app's error is logged and the others go on
            catch (Exception ex)
#pragma warning restore CA1031
            {
                ctx.Log.Write($"  Error: {ex.Message}", LogColor.Red);
            }

            (result switch { UpdateResult.Done => done, UpdateResult.Running => running, _ => failed }).Add(row.App);
        }

        ctx.Log.Write("");
        Report("Finished", done, LogColor.Green);
        Report("Skipped because they are running (close them, then update again)", running, LogColor.Yellow);
        Report("Not updated (see above)", failed, LogColor.Yellow);
        Report("Not started", notStarted, LogColor.Yellow);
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
        method.Equals("zip", StringComparison.OrdinalIgnoreCase) || method.Equals("emudeck", StringComparison.OrdinalIgnoreCase);

    /// <summary><see cref="InvokeMethodAsync"/>, where Cancel is an answer and not an error.</summary>
    private async Task<UpdateResult> TryMethodAsync(AppRow row, string method, bool yes, CancellationToken cancel, bool offerFolder = true)
    {
        ctx.Progress?.Working(canCancel: true);
        try
        {
            return await InvokeMethodAsync(row, method, yes, offerFolder, cancel).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested)
        {
            ctx.Log.Write($"  Cancelled. {row.App} was not changed.", LogColor.Yellow);
            return UpdateResult.NotDone;
        }
    }

    /// <summary>Runs one method.</summary>
    public async Task<UpdateResult> InvokeMethodAsync(AppRow row, string method, bool yes, bool offerFolder = true, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ILog log = ctx.Log;
        AppEntry app = row.Entry;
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

                ctx.Shell.Start(start, Path.GetDirectoryName(start) ?? "");
                return UpdateResult.Done;
            }

            case "installer":
            {
                string? file = await GetAssetFileAsync(row, cancel).ConfigureAwait(false);
                if (file is null)
                {
                    return UpdateResult.NotDone;
                }

                log.Write($"  Saved to {file}");
                if (!ctx.Prompts.Confirm("Run the installer now?"))
                {
                    return UpdateResult.NotDone;
                }

                ctx.Shell.Start(file, Path.GetDirectoryName(file) ?? "");
                return UpdateResult.Done;
            }

            case "zip":
            {
                string? file = await GetAssetFileAsync(row, cancel).ConfigureAwait(false);
                if (file is null)
                {
                    return UpdateResult.NotDone;
                }

                UpdateResult result = await ZipInstaller.InstallAsync(app, file, ctx, yes, offerFolder, cancel).ConfigureAwait(false);
                if (result == UpdateResult.Done && app.HasInstalledTag)
                {
                    SaveInstalledTag(row);
                }

                return result;
            }

            case "download":
            {
                string? file = await GetAssetFileAsync(row, cancel).ConfigureAwait(false);
                if (file is null)
                {
                    return UpdateResult.NotDone;
                }

                log.Write($"  Saved to {file}");
                ctx.Shell.ShowInExplorer(file);
                return UpdateResult.Done;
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

    /// <summary>Picks, downloads and checks the release file. Null when there is nothing safe to use.</summary>
    public async Task<string?> GetAssetFileAsync(AppRow row, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(row);
        ILog log = ctx.Log;
        ReleaseAsset? asset = AssetPicker.Select(row, ctx.Prompts, out bool cancelled);
        if (cancelled)
        {
            // X-18: cancelling "Which file?" stops here; the release page is only for "nothing matched"
            log.Write("  Cancelled.");
            return null;
        }

        if (asset is null)
        {
            log.Write("  No matching download on that release. Opening the release page instead.", LogColor.Yellow);
            if (row.Page.Length > 0)
            {
                WebPage.Open(row.Page, ctx.Shell, log);
            }

            return null;
        }

        string? file = DownloadPaths.GetSafe(ctx.DownloadDir, asset.Name);
        if (file is null)
        {
            log.Write($"  Not downloading '{asset.Name}': the release gives it an unsafe file name.", LogColor.Red);
            return null;
        }

        Directory.CreateDirectory(ctx.DownloadDir);
        DownloadOutcome got = await downloader.SaveAsync(asset.Url, file, Path.GetFileName(file), cancel).ConfigureAwait(false);
        if (got == DownloadOutcome.Removed)
        {
            await QuarantineHelp.ShowAsync(row.Assets, asset.Name, ctx, downloader, asset.Digest, c => CurrentDigestAsync(row.Entry, asset, c), cancel).ConfigureAwait(false);
            return null;
        }

        if (got != DownloadOutcome.Ok)
        {
            return null;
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
            return null;
        }

        if (check != ChecksumOutcome.Ok)
        {
            Downloader.TryDelete(file);
            return null;
        }

        return file;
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

    /// <summary>Records the release now installed, for apps tracked by release tag (mods, data packs).</summary>
    private void SaveInstalledTag(AppRow row)
    {
        AppEntry? app = list?.Find(row.App);
        if (app is null || row.LatestTag.Length == 0)
        {
            return;
        }

        // the tag itself: v0.3.0 saved the shown text, which could end in " (cached)"
        app.InstalledTag = row.LatestTag;
        list!.Save();
    }
}
