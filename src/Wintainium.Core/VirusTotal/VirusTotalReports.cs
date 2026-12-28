using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Status;

namespace Wintainium.Core.VirusTotal;

/// <summary>
/// The reports asked for since Wintainium was started, by the file's SHA-256: when an app's file changes,
/// its old score is gone. They are kept in memory only, because VirusTotal's terms give no permission to store
/// them. Used from one thread, the window's; only the requests run elsewhere.
/// </summary>
public sealed class VirusTotalReports(HttpClient http, VirusTotalKeyStore keys, TimeProvider clock, ILog log)
{
    private readonly Dictionary<string, VirusTotalReport> reports = [];
    private readonly HashSet<string> checking = [];

    public HttpClient Http => http;

    public VirusTotalKeyStore Keys => keys;

    public VirusTotalLimit Limit { get; } = new(clock);

    /// <summary>The report on a file in the browser, which needs no key.</summary>
    public static string PageOf(ReportFile file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return QuarantineHelp.VirusTotalBase + file.Sha256;
    }

    /// <summary>Brings the row's cell up to date. Call it when a row is new or took over another answer.</summary>
    public void Show(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        IReadOnlyList<ReportFile> files = ReportFiles.Of(row);
        row.VirusTotal =
            files.Count == 0 ? VirusTotalCell.Empty
            : files.Any(f => checking.Contains(f.Sha256)) ? new VirusTotalCell(VirusTotalCellKind.Checking)
            : Known(files) is var (_, report) ? VirusTotalCell.For(report, clock.GetLocalNow().DateTime)
            : new VirusTotalCell(VirusTotalCellKind.Check);
    }

    /// <summary>The file a row's score is about, and its report; null before a check.</summary>
    public (ReportFile File, VirusTotalReport Report)? Known(IEnumerable<ReportFile> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        foreach (ReportFile f in files)
        {
            if (reports.TryGetValue(f.Sha256, out VirusTotalReport? report))
            {
                return (f, report);
            }
        }

        return null;
    }

    /// <summary>Looks one file up. Sends nothing without a key, or while the key's limit is reached.</summary>
    /// <param name="others">Other files of the same app: a row shows one score, the last one asked for.</param>
    /// <param name="changed">Called when rows need <see cref="Show"/>: once the request starts, and at the end.</param>
    public async Task<VirusTotalCheck> CheckAsync(ReportFile file, IEnumerable<ReportFile> others, Action changed, CancellationToken cancel = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(others);
        ArgumentNullException.ThrowIfNull(changed);
        if (keys.Read(log) is not string key)
        {
            return new VirusTotalCheck(VirusTotalAnswer.NoKey);
        }

        if (Limit.Take() is LimitReached wait)
        {
            return new VirusTotalCheck(VirusTotalAnswer.Limited, Limit: wait);
        }

        checking.Add(file.Sha256);
        changed();
        VirusTotalCheck check;
        try
        {
            check = await Task.Run(() => VirusTotalClient.GetReportAsync(http, key, file.Sha256, cancel), cancel);
            if (check.Answer == VirusTotalAnswer.Limited)
            {
                check = check with { Limit = Limit.Refused() };
            }
            else if (check.Report is VirusTotalReport report)
            {
                Limit.Answered();
                foreach (ReportFile f in others)
                {
                    reports.Remove(f.Sha256);
                }

                reports[file.Sha256] = report;
            }
        }
        finally
        {
            checking.Remove(file.Sha256);
            changed();
        }

        return check;
    }
}
