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
    /// Empty when there is nothing to tell apart. A picked tag no app has any more is let go of.
    /// </summary>
    public IReadOnlyList<TagCount> Offer(IEnumerable<AppRow> rows)
    {
        List<TagCount> all = [.. rows.SelectMany(r => r.Tags).GroupBy(t => t).Select(g => new TagCount(g.Key, g.Count()))
            .OrderByDescending(c => c.Tag.IsSource)
            .ThenByDescending(c => c.Tag.IsSource ? c.Apps : 0)
            .ThenBy(c => c.Tag.Text, StringComparer.OrdinalIgnoreCase)];
        picked.RemoveAll(t => !all.Any(c => c.Tag == t));
        if (all.Count > 1)
        {
            return all;
        }

        picked.Clear(); // it couldn't be let go of without its button
        return [];
    }

    public bool Shows(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return picked.TrueForAll(row.Tags.Contains);
    }
}
