using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Status;

/// <summary>Looks up every app and builds the grid's rows (Get-AppRows), with lookups in parallel.</summary>
public sealed class AppRows
{
    private readonly ReleaseLookup lookup;
    private readonly IExeProbe probe;
    private readonly StatusEngine.SelfInfo? self;
    private readonly Lazy<IReadOnlyList<InstalledProgram>> windows;

    /// <param name="installed">Asked for the version of a program that has none inside, and whether a setup put a program there; read once, and only when needed.</param>
    public AppRows(ReleaseLookup lookup, IExeProbe probe, StatusEngine.SelfInfo? self, IInstalledPrograms? installed = null)
    {
        windows = new(() => installed?.Apps() ?? []);
        this.lookup = lookup ?? throw new ArgumentNullException(nameof(lookup));
        this.probe = probe ?? throw new ArgumentNullException(nameof(probe));
        this.self = self;
    }

    /// <summary>
    /// Builds the rows. With <paramref name="display"/> it shows them from the saved lookups before
    /// asking any source, in the order of <paramref name="before"/> (the rows shown until now) so
    /// nothing jumps; they are sorted when every answer is in, unless <paramref name="sort"/> is false,
    /// and the same row objects come back.
    /// </summary>
    public async Task<IReadOnlyList<AppRow>> BuildAsync(
        IReadOnlyList<AppEntry> apps,
        Settings settings,
        bool force,
        IProgress<string>? progress = null,
        IRowsDisplay? display = null,
        IReadOnlyList<AppRow>? before = null,
        bool sort = true,
        CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(apps);
        ArgumentNullException.ThrowIfNull(settings);
        if (display is null)
        {
            IReadOnlyDictionary<AppEntry, LookupResult> results = await lookup.LookupAllAsync(apps, force, progress, cancel: cancel).ConfigureAwait(false);
            return StatusEngine.Order(apps.Select(a => Row(a, results.GetValueOrDefault(a), Probe(a), settings)));
        }

        Dictionary<AppEntry, ExeInfo> exes = apps.ToDictionary(a => a, Probe);
        Dictionary<AppEntry, AppRow> shown = apps.ToDictionary(a => a, a => SavedRow(a, force, exes[a], settings));
        IReadOnlyList<AppRow> order = KeepOrder(StatusEngine.Order(shown.Values), before ?? []);
        display.Show(order);
        try
        {
            await lookup.LookupAllAsync(
                apps, force, progress, (app, answer) => display.Update(shown[app], Row(app, answer, exes[app], settings)), cancel).ConfigureAwait(false);
        }
        catch
        {
            // the check stopped part-way: no row may go on saying it is being checked
            foreach ((AppEntry app, AppRow row) in shown.Where(s => s.Value.Checking))
            {
                CachedRelease? saved = lookup.Saved(app, force).Answer;
                display.Update(row, Row(app, saved is null ? null : new LookupResult { Release = saved.Release }, exes[app], settings));
            }

            throw;
        }

        return sort ? StatusEngine.Order(shown.Values) : order;
    }

    private ExeInfo Probe(AppEntry app)
    {
        ExeInfo exe = probe.Probe(app.ExpandedExe);
        return exe.Exists && string.IsNullOrWhiteSpace(exe.ProductVersion) && !app.HasInstalledTag
            ? exe with { ProductVersion = WindowsVersion.Of(app.ExpandedExe, app.Name, exe.LastWriteUtc, windows.Value) }
            : exe;
    }

    private AppRow Row(AppEntry app, LookupResult? answer, ExeInfo exe, Settings settings) =>
        StatusEngine.BuildRow(app, answer, exe, settings.GraceDays, settings.GoldSelf, self, () => windows.Value);

    /// <summary>What the saved lookup says about an app, marked as being checked when its source will be asked.</summary>
    private AppRow SavedRow(AppEntry app, bool force, ExeInfo exe, Settings settings)
    {
        if (string.Equals(app.Source, "manual", StringComparison.OrdinalIgnoreCase))
        {
            return Row(app, null, exe, settings);
        }

        (CachedRelease? saved, bool recent) = lookup.Saved(app, force);
        LookupResult answer = saved is not null && (recent || saved.Release.Tag.Length > 0)
            ? new LookupResult { Release = saved.Release }
            : new LookupResult { FailureStatus = Statuses.Checking };
        AppRow row = Row(app, answer, exe, settings);
        row.Checking = !recent;
        return row;
    }

    /// <summary>Apps that were shown before keep their places; the others follow.</summary>
    private static IReadOnlyList<AppRow> KeepOrder(IReadOnlyList<AppRow> rows, IReadOnlyList<AppRow> before)
    {
        var place = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < before.Count; i++)
        {
            place.TryAdd(before[i].App, i);
        }

        return [.. rows.OrderBy(r => place.GetValueOrDefault(r.App, int.MaxValue))];
    }
}
