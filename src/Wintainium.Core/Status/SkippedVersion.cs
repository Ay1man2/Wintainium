using Wintainium.Core.Data;

namespace Wintainium.Core.Status;

/// <summary>"Skip this version" (X-28): the entry's optional "skipTag" names the release that isn't offered.</summary>
public static class SkippedVersion
{
    public static bool IsSkipped(AppEntry app, string latestTag)
    {
        ArgumentNullException.ThrowIfNull(app);
        return app.SkipTag.Length > 0 && string.Equals(app.SkipTag, latestTag, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Why that release can't be skipped, or null when it can. A rolling tag (nightly, latest) keeps
    /// its name for every new build, so skipping it would hide all updates for good.
    /// </summary>
    public static string? CannotSkip(AppEntry app, string tag)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(tag);
        if (tag.Length == 0)
        {
            return "There is no version to skip.";
        }

        bool rolling = string.Equals(app.Tag, tag, StringComparison.OrdinalIgnoreCase) || VersionCompare.TagNumber(tag).Length == 0;
        return rolling ? $"Every new build of {app.Name} is called \"{tag}\", so a single one can't be skipped." : null;
    }
}
