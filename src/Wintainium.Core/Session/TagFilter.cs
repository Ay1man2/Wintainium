using Wintainium.Core.Data;
using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>A tag to filter the list by, and how many apps have it.</summary>
public sealed record TagCount(AppTag Tag, int Apps);

/// <summary>
/// The tags the list is filtered by (X-40). An app is shown when it has every one of them. An app has
/// one source, so picking a source takes the place of the one picked before.
/// </summary>
public sealed class TagFilter
{
    private readonly List<AppTag> picked = [];

    public IReadOnlyList<AppTag> Picked => picked;

    /// <summary>Picks a tag, or lets go of it when it was picked.</summary>
    public void Toggle(AppTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        if (picked.Remove(tag))
        {
            return;
        }

        if (tag.IsSource)
        {
            picked.RemoveAll(t => t.IsSource);
        }

        picked.Add(tag);
    }

    public void Clear() => picked.Clear();

    /// <summary>
    /// The tags to offer for these apps: sources first, the most used one in front, then own tags by name.
    /// The own tags in <paramref name="kept"/> are offered also when no app has them. A picked tag that is
    /// gone is let go of.
    /// </summary>
    public IReadOnlyList<TagCount> Offer(IEnumerable<AppRow> rows, IEnumerable<string> kept)
    {
        List<TagCount> used = [.. rows.SelectMany(r => r.Tags).GroupBy(t => t).Select(g => new TagCount(g.Key, g.Count()))];
        List<TagCount> all = [.. used.Concat(kept.Select(AppTag.Own).Where(t => !used.Exists(c => c.Tag == t)).Select(t => new TagCount(t, 0)))
            .OrderByDescending(c => c.Tag.IsSource)
            .ThenByDescending(c => c.Tag.IsSource ? c.Apps : 0)
            .ThenBy(c => c.Tag.Text, StringComparer.OrdinalIgnoreCase)];
        picked.RemoveAll(t => !all.Any(c => c.Tag == t));
        return all;
    }

    public bool Shows(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return picked.TrueForAll(row.Tags.Contains);
    }
}
