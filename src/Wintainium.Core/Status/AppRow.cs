using System.ComponentModel;
using Wintainium.Core.Data;
using Wintainium.Core.Releases;
using Wintainium.Core.VirusTotal;

namespace Wintainium.Core.Status;

/// <summary>
/// One row of the grid: an app and what is known about it now. During a refresh the row stays the
/// same object and takes over the new answer (<see cref="Take"/>), so it keeps its place and selection.
/// </summary>
public sealed class AppRow : INotifyPropertyChanged
{
    private static readonly PropertyChangedEventArgs Everything = new(null);

    private string status = "";
    private string? beforePause;
    private string pausedTip = "";
    private string installed = "";
    private string latest = "";
    private string latestTag = "";
    private VersionCell installedCell = VersionCell.Empty;
    private VersionCell latestCell = VersionCell.Empty;
    private StaleInfo? stale;
    private string problem = "";
    private string released = "";
    private DateTime? latestDate;
    private string page = "";
    private IReadOnlyList<ReleaseAsset> assets = [];
    private string notes = "";
    private VirusTotalCell virusTotal = VirusTotalCell.Empty;

    public event PropertyChangedEventHandler? PropertyChanged;

    public required AppEntry Entry { get; init; }

    public string App => Entry.Name;

    /// <summary>The source's tag first, then the user's own.</summary>
    public IReadOnlyList<AppTag> Tags => field ??= [AppTags.SourceOf(Entry), .. Entry.Tags.Select(AppTag.Own)];

    /// <summary>All tags in one line: sorts the column, and shows the ones that don't fit.</summary>
    public string TagsText => string.Join(", ", Tags);

    public required string Status { get => status; init => status = value; }

    /// <summary>The status as it would be if updates weren't paused; the same as <see cref="Status"/> when they aren't.</summary>
    public string StatusBeforePause { get => beforePause ?? status; init => beforePause = value; }

    /// <summary>What "paused" means and how to undo it, for the Status column; "" when the app isn't paused.</summary>
    public string PausedTip { get => pausedTip; init => pausedTip = value; }

    /// <summary>The row shows its saved answer (or none yet) and its source is being asked.</summary>
    public bool Checking { get; internal set; }

    /// <summary>The Status column's text: the status, with "..." after it while the row is being checked.</summary>
    public string StatusText => Checking && status != Statuses.Checking ? status + " ..." : status;

    public required string Installed { get => installed; init => installed = value; }

    /// <summary>Latest tag, with " (cached)" when the source failed and its saved answer is shown.</summary>
    public required string Latest { get => latest; init => latest = value; }

    /// <summary>The latest tag alone.</summary>
    public string LatestTag { get => latestTag; init => latestTag = value; }

    /// <summary><see cref="Installed"/> as the list shows it.</summary>
    public VersionCell InstalledCell { get => installedCell; init => installedCell = value; }

    /// <summary><see cref="Latest"/> as the list shows it.</summary>
    public VersionCell LatestCell { get => latestCell; init => latestCell = value; }

    public StaleInfo? Stale { get => stale; init => stale = value; }

    /// <summary>Why the lookup failed, for the log, when there is no saved answer to show.</summary>
    public string Problem { get => problem; init => problem = value; }

    /// <summary>When the latest release came out, in UTC, when known.</summary>
    public DateTime? LatestDate { get => latestDate; init => latestDate = value; }

    /// <summary>Release date, local yyyy-MM-dd.</summary>
    public required string Released { get => released; init => released = value; }

    public required IReadOnlyList<string> Methods { get; init; }

    /// <summary>Label of the first update method ("Update via" column).</summary>
    public string Via => StatusEngine.MethodLabel(Methods[0]);

    public required string Page { get => page; init => page = value; }

    /// <summary>The program path with %VARS% expanded.</summary>
    public required string Exe { get; init; }

    public IReadOnlyList<ReleaseAsset> Assets { get => assets; init => assets = value; }

    public string Notes { get => notes; init => notes = value; }

    /// <summary>The VirusTotal column, filled in by <see cref="VirusTotalReports.Show"/>.</summary>
    public VirusTotalCell VirusTotal
    {
        get => virusTotal;
        set
        {
            if (virusTotal != value)
            {
                virusTotal = value;
                PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(VirusTotal)));
            }
        }
    }

    /// <summary>Wintainium's own entry.</summary>
    public bool Self => Entry.IsSelf;

    /// <summary>Shown in gold (own entry, unless turned off).</summary>
    public bool Gold { get; set; }

    /// <summary>
    /// Takes over what <paramref name="fresh"/>, a newer row of the same app, says. A row shown in a
    /// window is only changed on that window's thread.
    /// </summary>
    public void Take(AppRow fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);
        status = fresh.status;
        beforePause = fresh.beforePause;
        pausedTip = fresh.pausedTip;
        installed = fresh.installed;
        latest = fresh.latest;
        latestTag = fresh.latestTag;
        installedCell = fresh.installedCell;
        latestCell = fresh.latestCell;
        stale = fresh.stale;
        problem = fresh.problem;
        released = fresh.released;
        latestDate = fresh.latestDate;
        page = fresh.page;
        assets = fresh.assets;
        notes = fresh.notes;
        Checking = fresh.Checking;
        PropertyChanged?.Invoke(this, Everything);
    }
}
