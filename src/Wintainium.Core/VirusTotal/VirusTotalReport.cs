namespace Wintainium.Core.VirusTotal;

/// <summary>What VirusTotal knows about a file. No engines: it has no report on the file.</summary>
/// <param name="Flagged">Engines that call the file malicious or suspicious.</param>
/// <param name="Engines">Engines that gave a verdict.</param>
/// <param name="ScannedUtc">When they looked at the file, if VirusTotal said.</param>
public sealed record VirusTotalReport(int Flagged, int Engines, DateTime? ScannedUtc)
{
    public static readonly VirusTotalReport None = new(0, 0, null);

    public bool Exists => Engines > 0;
}

public enum VirusTotalAnswer
{
    /// <summary>VirusTotal answered, also when it has no report on the file.</summary>
    Report,
    NoKey,
    KeyRejected,
    Limited,
    Failed,
}

/// <summary>How a check went.</summary>
/// <param name="Message">For <see cref="VirusTotalAnswer.Failed"/>: what went wrong.</param>
public sealed record VirusTotalCheck(VirusTotalAnswer Answer, VirusTotalReport? Report = null, LimitReached? Limit = null, string Message = "");
