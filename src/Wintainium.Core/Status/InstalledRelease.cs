using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Json;

namespace Wintainium.Core.Status;

/// <summary>
/// X-70: the release Wintainium itself installed, saved in the entry's "installedRelease". It tells two releases
/// apart that came out within the grace days of each other, for a program without a usable version number. It only
/// counts while the program is still the file that was installed: one updated elsewhere has another date.
/// Not "installedTag", which is for mods and wins over a program's own version.
/// </summary>
/// <param name="Tag">The release's tag.</param>
/// <param name="Date">When the release came out (UTC). A rolling tag keeps its name, so the tag alone isn't enough.</param>
/// <param name="Written">The program's last-write time right after the install (UTC).</param>
public sealed record InstalledRelease(string Tag, DateTime Date, DateTime Written)
{
    public const string Field = "installedRelease";

    /// <summary>FAT and zip times are that coarse, so a folder copied to another drive still counts.</summary>
    private static readonly TimeSpan SameTime = TimeSpan.FromSeconds(2);

    /// <summary>Notes the release in the entry, or takes an older note away when this one can't be told by its date. Doesn't save the list.</summary>
    public static void Write(AppEntry app, string tag, DateTime? date, ExeInfo exe)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(exe);
        if (string.IsNullOrEmpty(tag) || date is not DateTime released || !exe.Exists || exe.LastWriteUtc is not DateTime written || app.IsSelf || app.HasInstalledTag)
        {
            app.Json.RemoveField(Field);
            return;
        }

        app.Json.SetField(Field, new JsonObject
        {
            ["tag"] = tag,
            ["date"] = JsonFiles.FormatUtcDate(released),
            ["fileDate"] = JsonFiles.FormatUtcDate(written),
        });
    }

    /// <summary>What the entry notes, or null when it notes nothing usable or the program changed since.</summary>
    public static InstalledRelease? Of(AppEntry app, ExeInfo exe)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(exe);
        return app.Json.GetField(Field) is JsonObject o
            && o.GetString("tag") is { Length: > 0 } tag
            && JsonFiles.ReadUtcDate(o.GetField("date")) is DateTime date
            && JsonFiles.ReadUtcDate(o.GetField("fileDate")) is DateTime written
            && exe.Exists && exe.LastWriteUtc is DateTime now && (now - written).Duration() <= SameTime
            ? new InstalledRelease(tag, date, written) : null;
    }

    /// <summary>
    /// Whether <paramref name="latest"/> is an update, or null when the dates of the program and the release have to
    /// decide: for another build under the same rolling tag, and when grace days were chosen, which ask for fewer updates.
    /// </summary>
    public bool? IsOlderThan(string latest, DateTime? latestDate, bool graceChosen)
    {
        if (latestDate is not DateTime d)
        {
            return null;
        }

        if (d <= Date)
        {
            return false;
        }

        return graceChosen || string.Equals(latest, Tag, StringComparison.OrdinalIgnoreCase) ? null : true;
    }
}
