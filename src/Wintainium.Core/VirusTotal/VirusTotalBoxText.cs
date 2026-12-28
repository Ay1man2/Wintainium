using System.Globalization;

namespace Wintainium.Core.VirusTotal;

/// <summary>What the button at a box's bottom left does, next to Close and Open report.</summary>
public enum VirusTotalExtra
{
    None,
    AddKey,
    CheckAgain,
}

/// <summary>What the boxes of the VirusTotal column say.</summary>
/// <param name="Note">Shown dimmed below <paramref name="Text"/>.</param>
public sealed record VirusTotalBoxText(string Title, string Text, string Note, VirusTotalExtra Extra)
{
    /// <summary>For a check that gave no score.</summary>
    /// <param name="app">The app's name.</param>
    /// <param name="version">Its latest version, "" when unknown.</param>
    public static VirusTotalBoxText For(VirusTotalCheck check, string app, string version, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(check);
        switch (check.Answer)
        {
            case VirusTotalAnswer.NoKey:
                return new(
                    Name(app, version),
                    "You can see the VirusTotal report for this file in your browser.",
                    "To see the score here in the main window, add a free VirusTotal key in Setup.",
                    VirusTotalExtra.AddKey);
            case VirusTotalAnswer.KeyRejected:
                return new(
                    $"{Name(app, version)} - VirusTotal didn't accept your key",
                    "The key may have been replaced or deleted. Add it again to see scores in the main window.",
                    "You can also open the report in your browser, which needs no key.",
                    VirusTotalExtra.AddKey);
            case VirusTotalAnswer.Limited when check.Limit is LimitReached limit:
                return new($"{Name(app, version)} - VirusTotal limit reached", Wait(limit, app, now), "You can also open its report in your browser now. That doesn't use up a check.", VirusTotalExtra.None);
            default:
                return new(Name(app, version), check.Message, "You can also try to open the report in your browser.", VirusTotalExtra.CheckAgain);
        }
    }

    /// <summary>For a click on a score, or on "no report yet".</summary>
    public static VirusTotalBoxText For(VirusTotalReport report, ReportFile file, string app, string version)
    {
        ArgumentNullException.ThrowIfNull(report);
        ArgumentNullException.ThrowIfNull(file);
        if (!report.Exists)
        {
            return new(
                Name(app, version),
                $"VirusTotal has no report on {file.Name} yet.",
                "That is common for new files and says nothing about this one. Wintainium never uploads files, but you can do that yourself on VirusTotal's site.",
                VirusTotalExtra.CheckAgain);
        }

        string advice = report.Flagged switch
        {
            0 => "That's a good sign, but it doesn't prove that a file is safe.",
            <= 3 => "A few flags are often false alarms. The report shows which engines, and why.",
            _ => "That is more than the usual false alarm. Read the report before you use this file.",
        };
        string scanned = report.ScannedUtc is DateTime d ? $" Scanned {d.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)}." : "";
        return new(
            Name(app, version),
            $"{report.Flagged} of {report.Engines} antivirus engines {(report.Flagged == 1 ? "flags" : "flag")} {file.Name}.{scanned}",
            advice,
            VirusTotalExtra.CheckAgain);
    }

    private static string Name(string app, string version) => $"{app} {version}".TrimEnd();

    private static string Wait(LimitReached limit, string app, DateTimeOffset now)
    {
        if (limit.Daily)
        {
            string at = limit.Until.ToLocalTime().ToString("t", CultureInfo.CurrentCulture);
            return $"Your free key allows {VirusTotalLimit.PerDay} checks a day. You can check {app} again after {at}, when VirusTotal's next day starts.";
        }

        int seconds = Math.Max(1, (int)Math.Ceiling((limit.Until - now).TotalSeconds));
        string why = limit.Refused ? "VirusTotal says your key's limit is reached." : $"Your free key allows {VirusTotalLimit.PerMinute} checks a minute.";
        return $"{why} You can check {app} again in {seconds} second{(seconds == 1 ? "" : "s")}.";
    }
}
