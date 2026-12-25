using Wintainium.Core.Status;

namespace Wintainium.Core.Session;

/// <summary>
/// Which rows the window shows: the search and "Only show updates". Apps updated by their row's Update
/// button stay in their places until the next refresh or a changed filter, however many there are, so
/// no other app's button ends up under the mouse (X-23).
/// </summary>
public sealed class RowFilter
{
    private readonly HashSet<string> updated = new(StringComparer.Ordinal);
    private string search = "";
    private bool onlyUpdates;

    /// <summary>The user changed the search or the check box.</summary>
    public void Change(string search, bool onlyUpdates)
    {
        this.search = search;
        this.onlyUpdates = onlyUpdates;
        updated.Clear();
    }

    /// <summary>The list is about to be refreshed. <paramref name="updatedApp"/> is set after a row's Update button.</summary>
    public void Refreshing(string? updatedApp)
    {
        if (updatedApp is null)
        {
            updated.Clear();
        }
        else
        {
            updated.Add(updatedApp);
        }
    }

    public bool Shows(AppRow row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return RowViews.IsVisible(row, search, onlyUpdates && !updated.Contains(row.App));
    }
}
