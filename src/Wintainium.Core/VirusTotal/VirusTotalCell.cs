using System.Globalization;

namespace Wintainium.Core.VirusTotal;

public enum VirusTotalCellKind
{
    /// <summary>No SHA-256 is known for the app's file, so there is nothing to look up.</summary>
    None,
    Check,
    Checking,
    NoReport,
    Score,
}

public enum VirusTotalTone
{
    None,
    Some,
    Many,
}

/// <summary>A row's cell in the VirusTotal column.</summary>
/// <param name="Date">When the file was scanned, short.</param>
/// <param name="Score">Engines that flag the file, out of those that gave a verdict: "0/67".</param>
public sealed record VirusTotalCell(VirusTotalCellKind Kind, string Date = "", string Score = "", VirusTotalTone Tone = VirusTotalTone.None)
{
    public static readonly VirusTotalCell Empty = new(VirusTotalCellKind.None);

    /// <param name="now">Local time: a scan from long ago shows its year.</param>
    public static VirusTotalCell For(VirusTotalReport report, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(report);
        if (!report.Exists)
        {
            return new VirusTotalCell(VirusTotalCellKind.NoReport);
        }

        DateTime? scanned = report.ScannedUtc?.ToLocalTime();
        string date = scanned?.ToString(now - scanned < TimeSpan.FromDays(300) ? "d MMM" : "MMM yyyy", CultureInfo.InvariantCulture) ?? "";
        VirusTotalTone tone = report.Flagged switch
        {
            0 => VirusTotalTone.None,
            <= 3 => VirusTotalTone.Some,
            _ => VirusTotalTone.Many,
        };
        return new VirusTotalCell(VirusTotalCellKind.Score, date, $"{report.Flagged}/{report.Engines}", tone);
    }
}
