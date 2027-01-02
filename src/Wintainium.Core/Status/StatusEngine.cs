using System.Globalization;
using System.Runtime.InteropServices;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Status;

/// <summary>
/// Works out each app's status from its program and its latest release (Get-AppRows), and the
/// order rows are shown in.
/// </summary>
public static class StatusEngine
{
    private static readonly Dictionary<string, string> Labels = new(StringComparer.OrdinalIgnoreCase)
    {
        ["emudeck"] = "EmuDeck",
        ["inapp"] = "in-app",
        ["installer"] = "installer",
        ["zip"] = "zip install",
        ["replace"] = "replace file",
        ["download"] = "download",
        ["page"] = "release page",
    };

    private static readonly Dictionary<string, int> Rank = new(StringComparer.Ordinal)
    {
        [Statuses.Update] = 0,
        [Statuses.TokenRejected] = 1,
        [Statuses.RateLimited] = 1,
        [Statuses.SiteBusy] = 1,
        [Statuses.LookupFailed] = 1,
        [Statuses.ExeNotFound] = 2,
        [Statuses.CantTrack] = 3,
        [Statuses.UpToDate] = 4,
        [Statuses.Skipped] = 4,
        [Statuses.Paused] = 4,
        [Statuses.NoWindowsFile] = 4,
        [Statuses.Checking] = 4,
    };

    /// <summary>"Update via" label of a method; unknown methods show nothing.</summary>
    public static string MethodLabel(string method) => Labels.GetValueOrDefault(method ?? "", "");

    /// <summary>Where Wintainium itself runs from, so its own row shows its own version.</summary>
    public sealed record SelfInfo(string AppFolder, string Version);

    /// <summary>Builds one row. <paramref name="lookup"/> is null for manual apps. Without <paramref name="windows"/> the ways to update are the entry's own.</summary>
    public static AppRow BuildRow(AppEntry app, LookupResult? lookup, ExeInfo exe, int defaultGraceDays, bool goldSelf, SelfInfo? self = null, Func<IReadOnlyList<InstalledProgram>>? windows = null)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(exe);
        string exePath = app.ExpandedExe;
        string installedVer = exe.Exists ? VersionCompare.AsReleased(exe.ProductVersion, app.Repo) : "";
        if (exe.Exists && self is not null && IsOwnProgram(exePath, self.AppFolder))
        {
            // Wintainium's own entry: the app knows its version
            installedVer = self.Version;
        }

        ReleaseInfo? latest = null;
        string status = "";
        string page = app.Url;
        if (string.Equals(app.Source, "manual", StringComparison.OrdinalIgnoreCase))
        {
            status = Statuses.CantTrack;
        }
        else if (lookup is not null)
        {
            if (lookup.Release is not null)
            {
                latest = lookup.Release;
                page = latest.Page;
            }
            else
            {
                status = lookup.FailureStatus ?? Statuses.LookupFailed;
            }
        }
        else
        {
            // no answer at all (the lookup never ran for this app): never an empty status, which would sort above UPDATE
            status = Statuses.LookupFailed;
        }

        if (!exe.Exists)
        {
            status = Statuses.ExeNotFound;
        }
        else if (latest is not null && app.HasInstalledTag)
        {
            // mods and data packs have no program to read a version from, so compare the
            // release that was installed (recorded by Add app and by each zip update)
            status = string.Equals(latest.Tag, app.InstalledTag, StringComparison.OrdinalIgnoreCase) ? Statuses.UpToDate : Statuses.Update;
        }
        else if (latest is not null)
        {
            int grace = app.GraceDays ?? defaultGraceDays;
            string num = VersionCompare.TagNumber(latest.Tag);
            bool? older = VersionCompare.IsOlder(installedVer, num);
            bool olderTest = VersionCompare.IsOlderTestVersion(installedVer, num);
            if (olderTest && VersionCompare.IsTestVersion(num))
            {
                // rc.2 and rc.3 are often days apart; a program is built hours before its release
                grace = Math.Min(grace, 1);
            }

            if (!olderTest && VersionCompare.IsSameRelease(installedVer, num))
            {
                status = Statuses.UpToDate;
            }
            else if (!olderTest && older is bool o)
            {
                // same numbering scheme on both sides (2.9.179 vs 2.9.181): the numbers decide
                status = o ? Statuses.Update : Statuses.UpToDate;
            }
            else if (latest.ExeWhenSeen is DateTime seen && exe.LastWriteUtc is DateTime written)
            {
                // no release date to go by: a program that changed since the release was first seen is
                // the new one, whatever build date it carries (2 s: FAT and zip times are that coarse)
                status = (written - seen).Duration() <= TimeSpan.FromSeconds(2) ? Statuses.Update : Statuses.UpToDate;
            }
            else if (InstalledRelease.Of(app, exe)?.IsOlderThan(latest.Tag, latest.Date, graceChosen: app.GraceDays is not null || defaultGraceDays != Settings.DefaultGraceDays) is bool behind)
            {
                // Wintainium installed this program itself and knows from which release (X-71)
                status = behind ? Statuses.Update : Statuses.UpToDate;
            }
            else if (latest.Date is DateTime d && exe.LastWriteUtc is DateTime w && d > w.AddDays(grace))
            {
                status = Statuses.Update;
            }
            else
            {
                status = Statuses.UpToDate;
            }
        }

        if (status == Statuses.Update && SkippedVersion.IsSkipped(app, latest!.Tag))
        {
            status = Statuses.Skipped;
        }
        else if (status == Statuses.Update && FileSystems.NothingForThisPc(app, latest!.Assets, RuntimeInformation.OSArchitecture))
        {
            status = Statuses.NoWindowsFile;
        }

        IReadOnlyList<string> methods = exe.Exists && latest is not null && windows is not null ? InPlace.Methods(app, latest.Assets, windows) : app.Update;
        string installed = installedVer.Length > 0 ? installedVer
            : app.HasInstalledTag ? app.InstalledTag
            : exe.Exists && exe.LastWriteUtc is DateTime lw ? lw.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)
            : "";
        StaleInfo? stale = latest is not null ? lookup?.Stale : null;
        (VersionCell installedCell, VersionCell latestCell) = VersionText.Cells(
            new VersionText.InstalledSide(installedVer, app.HasInstalledTag ? app.InstalledTag : "", exe.Exists ? exe.LastWriteUtc?.ToLocalTime() : null),
            latest is null ? null : new VersionText.LatestSide(latest.Tag, latest.Date?.ToLocalTime(), stale is not null),
            status);
        // after the cells: they show what is new as if nothing was paused. A problem still shows as one.
        string beforePause = status;
        if (app.Paused && status is (Statuses.Update or Statuses.UpToDate or Statuses.Skipped or Statuses.NoWindowsFile))
        {
            status = Statuses.Paused;
        }

        return new AppRow
        {
            Entry = app,
            Status = status,
            StatusBeforePause = beforePause,
            PausedTip = status != Statuses.Paused ? ""
                : beforePause switch
                {
                    Statuses.Update or Statuses.Skipped => $"{latest!.Tag} is out, but updates of this app are paused.",
                    Statuses.NoWindowsFile => "Updates of this app are paused. Its latest release has no Windows file.",
                    _ => "Updates of this app are paused.",
                }
                    + " To get them again, right-click it and choose Resume updates.",
            Installed = installed,
            Latest = latest is null ? "" : latest.Tag + (stale is not null ? " (cached)" : ""),
            LatestTag = latest?.Tag ?? "",
            InstalledCell = installedCell,
            LatestCell = latestCell,
            Stale = stale,
            Problem = latest is null ? lookup?.Problem ?? "" : "",
            LatestDate = latest?.Date,
            Released = latest?.Date is DateTime rd ? rd.ToLocalTime().ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : "",
            Methods = methods,
            Page = page,
            Exe = exePath,
            Assets = latest?.Assets ?? [],
            Notes = latest?.Notes ?? "",
            Gold = app.IsSelf && goldSelf,
        };
    }

    /// <summary>UPDATE first, then problems, missing programs, manual checks, up to date; then by name.</summary>
    public static IReadOnlyList<AppRow> Order(IEnumerable<AppRow> rows)
    {
        StringComparer byName = StringComparer.Create(CultureInfo.CurrentCulture, ignoreCase: true);
        return [.. rows.OrderBy(r => Rank.TryGetValue(r.Status, out int k) ? k : -1).ThenBy(r => r.App, byName)];
    }

    private static bool IsOwnProgram(string exePath, string appFolder)
    {
        if (string.IsNullOrEmpty(appFolder))
        {
            return false;
        }

        // full paths, so C:\Apps/Wintainium.exe and c:\apps\Wintainium.exe are the same file
        string exe;
        try
        {
            exe = Path.GetFullPath(exePath);
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        string folder = Path.GetFullPath(appFolder);
        return string.Equals(exe, Path.Combine(folder, "Wintainium.exe"), StringComparison.OrdinalIgnoreCase)
            || string.Equals(exe, Path.Combine(folder, "Wintainium.ps1"), StringComparison.OrdinalIgnoreCase);
    }
}
