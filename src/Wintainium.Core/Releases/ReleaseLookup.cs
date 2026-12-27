using Wintainium.Core.Data;
using Wintainium.Core.Status;

namespace Wintainium.Core.Releases;

/// <summary>Why a shown release is an older, saved answer.</summary>
/// <param name="Problem">What went wrong, for the log (<see cref="LookupStatus.Explain"/>); "" when not known.</param>
public sealed record StaleInfo(string Reason, string Site, DateTime? FetchedUtc, string Problem = "");

/// <summary>The outcome of looking up one app: a release (maybe a saved one), or a failure status.</summary>
public sealed record LookupResult
{
    public ReleaseInfo? Release { get; init; }

    /// <summary>Set when the source failed and the last saved answer is shown instead.</summary>
    public StaleInfo? Stale { get; init; }

    /// <summary>Failure status when there is no release to show (token rejected, rate limited, site busy, lookup failed).</summary>
    public string? FailureStatus { get; init; }

    /// <summary>What went wrong, for the log, when there is no release to show.</summary>
    public string Problem { get; init; } = "";
}

/// <summary>
/// Release lookups with the cache (Get-LatestCached): answers are reused for the cache window,
/// Re-check all asks every source again, and a source that is briefly down falls back to its
/// last answer instead of turning a known app red; a page that is gone doesn't. Lookups run in parallel, a few at a time.
/// </summary>
public sealed class ReleaseLookup
{
    /// <summary>How many sources are asked at the same time.</summary>
    public const int MaxParallel = 6;

    private readonly Func<CancellationToken, Task<ReleaseSources>> sources;
    private readonly ReleaseCache cache;
    private readonly Func<DateTime> utcNow;
    private readonly Func<AppEntry, DateTime?> exeWritten;
    private readonly object gate = new();

    public ReleaseLookup(ReleaseSources sources, ReleaseCache cache, int cacheMinutes, Func<DateTime>? utcNow = null, Func<AppEntry, DateTime?>? exeWritten = null)
        : this(_ => Task.FromResult(sources), cache, cacheMinutes, utcNow, exeWritten)
    {
        ArgumentNullException.ThrowIfNull(sources);
    }

    /// <param name="sources">
    /// Gets the sources when lookups start. Checking the token can take a request of its own, and
    /// <see cref="Saved"/> must not wait for it.
    /// </param>
    /// <param name="exeWritten">When an app's program was last written, or null when it isn't there.</param>
    public ReleaseLookup(Func<CancellationToken, Task<ReleaseSources>> sources, ReleaseCache cache, int cacheMinutes, Func<DateTime>? utcNow = null, Func<AppEntry, DateTime?>? exeWritten = null)
    {
        this.sources = sources ?? throw new ArgumentNullException(nameof(sources));
        this.cache = cache ?? throw new ArgumentNullException(nameof(cache));
        CacheMinutes = cacheMinutes;
        this.utcNow = utcNow ?? (() => DateTime.UtcNow);
        this.exeWritten = exeWritten ?? (app => new FileExeProbe().Probe(app.ExpandedExe).LastWriteUtc);
    }

    public int CacheMinutes { get; }

    /// <summary>
    /// The saved answer (null when there is none), and whether it is recent enough to be used
    /// without asking the source. No network.
    /// </summary>
    public (CachedRelease? Answer, bool Recent) Saved(AppEntry app, bool force)
    {
        ArgumentNullException.ThrowIfNull(app);
        CachedRelease? c;
        lock (gate)
        {
            c = cache.Get(app.Name);
        }

        // a fetch time in the future (clock changed) counts as stale
        bool recent = !force && c?.FetchedUtc is DateTime fetched && (utcNow() - fetched) is { TotalMinutes: >= 0 } age && age.TotalMinutes < CacheMinutes;
        return (c, recent);
    }

    public async Task<LookupResult> LookupAsync(AppEntry app, bool force, CancellationToken cancel = default) =>
        await LookupAsync(await sources(cancel).ConfigureAwait(false), app, force, cancel).ConfigureAwait(false);

    private async Task<LookupResult> LookupAsync(ReleaseSources from, AppEntry app, bool force, CancellationToken cancel)
    {
        (CachedRelease? c, bool recent) = Saved(app, force);
        if (c is not null && recent)
        {
            return new LookupResult { Release = c.Release };
        }

        ReleaseInfo? release;
        try
        {
            release = await from.GetLatestAsync(app, cancel).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !cancel.IsCancellationRequested)
        {
            // Any failure is this app's alone, as in v0.3.0: it shows a status, and the other
            // lookups and the cache save go on.
            string reason = LookupStatus.For(ex, app);
            if (c is not null && LookupStatus.IsGone(ex))
            {
                // forgotten, or a later check that fails for another reason would show it again
                lock (gate)
                {
                    cache.Remove(app.Name);
                }
            }
            else if (c is not null && c.Release.Tag.Length > 0)
            {
                return new LookupResult
                {
                    Release = c.Release,
                    Stale = new StaleInfo(reason, ReleaseSources.SiteName(app), c.FetchedUtc, LookupStatus.Explain(ex)),
                };
            }

            return new LookupResult { FailureStatus = reason, Problem = LookupStatus.Explain(ex) };
        }

        if (release is not null)
        {
            release = Dated(app, release, c);
            lock (gate)
            {
                cache.Set(app.Name, release, utcNow());
                release = cache.Get(app.Name)!.Release;
            }
        }

        return new LookupResult { Release = release };
    }

    /// <summary>
    /// itch.io's version check gives no date, and a version like "a8c30565" can't be compared with a
    /// program's. So a new version is dated now, when it is first seen, and the program's last-write
    /// time is kept with it: once that changes, the version counts as installed. The same version keeps
    /// what was saved. The first check of an app has nothing to compare with and stays without a date.
    /// </summary>
    private ReleaseInfo Dated(AppEntry app, ReleaseInfo release, CachedRelease? saved)
    {
        if (release.Date is not null || saved is null || saved.Release.Tag.Length == 0
            || !string.Equals(app.Source, "itch", StringComparison.OrdinalIgnoreCase))
        {
            return release;
        }

        if (string.Equals(saved.Release.Tag, release.Tag, StringComparison.OrdinalIgnoreCase))
        {
            return release with { Date = saved.Release.Date, ExeWhenSeen = saved.Release.ExeWhenSeen };
        }

        // up to v0.5.0 the answer came from the game page, which could name another upload or a file
        bool fromPage = saved.Release.Notes.StartsWith("Latest upload:", StringComparison.Ordinal);
        return !fromPage && exeWritten(app) is DateTime written
            ? release with { Date = utcNow(), ExeWhenSeen = written }
            : release;
    }

    /// <summary>
    /// Looks up every app (except manual ones), a few at a time, then saves the cache.
    /// <paramref name="found"/> gets each answer as it comes in, from any thread.
    /// </summary>
    public async Task<IReadOnlyDictionary<AppEntry, LookupResult>> LookupAllAsync(
        IEnumerable<AppEntry> apps, bool force, IProgress<string>? progress = null, Action<AppEntry, LookupResult>? found = null, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ReleaseSources from = await sources(cancel).ConfigureAwait(false);
        var results = new Dictionary<AppEntry, LookupResult>();
        using var gateParallel = new SemaphoreSlim(MaxParallel);
        var tasks = apps
            .Where(a => !string.Equals(a.Source, "manual", StringComparison.OrdinalIgnoreCase))
            .Select(async app =>
            {
                await gateParallel.WaitAsync(cancel).ConfigureAwait(false);
                try
                {
                    progress?.Report($"checking {app.Name}...");
                    LookupResult r = await LookupAsync(from, app, force, cancel).ConfigureAwait(false);
                    lock (results)
                    {
                        results[app] = r;
                    }

                    found?.Invoke(app, r);
                }
                finally
                {
                    gateParallel.Release();
                }
            })
            .ToList();
        try
        {
            await Task.WhenAll(tasks).ConfigureAwait(false);
        }
        finally
        {
            lock (gate)
            {
                cache.Save();
            }
        }

        return results;
    }
}
