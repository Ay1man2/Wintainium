using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Session;

/// <summary>Deletes own tags for good: from every app, from the tags to pick, and their colours (X-40).</summary>
public static class DeleteTags
{
    /// <summary>Asks first. True when the tags were deleted. Apps always stay in the list.</summary>
    public static bool Run(AppSession session, IReadOnlyList<AppTag> tags, IUserPrompts prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tags);
        ArgumentNullException.ThrowIfNull(prompts);
        string[] names = [.. tags.Where(t => !t.IsSource).Select(t => t.Text)];
        if (names.Length == 0 || !prompts.Confirm(Question(names, session.List.Entries)))
        {
            return false;
        }

        (AppEntry App, JsonObject Before)[] changed = [.. session.List.Entries.Where(e => Has(e, names)).Select(e => (e, (JsonObject)e.Json.DeepClone()))];
        try
        {
            foreach ((AppEntry app, _) in changed)
            {
                app.Tags = [.. app.Tags.Except(names, StringComparer.OrdinalIgnoreCase)];
            }

            if (changed.Length > 0)
            {
                session.List.Save();
            }
        }
        catch
        {
            foreach ((AppEntry app, JsonObject before) in changed)
            {
                app.Json.Clear();
                foreach ((string field, JsonNode? value) in before)
                {
                    app.Json[field] = value?.DeepClone();
                }
            }

            throw;
        }

        session.Settings.RemoveTags(names);
        session.Log.Write($"  Deleted {(names.Length == 1 ? "the tag" : "the tags")} {string.Join(", ", names)}.", LogColor.Green);
        return true;
    }

    /// <summary>What goes and what stays, then the question on the last line.</summary>
    public static string Question(IReadOnlyList<string> names, IEnumerable<AppEntry> apps)
    {
        ArgumentNullException.ThrowIfNull(names);
        AppEntry[] all = [.. apps];
        string end = names.Count == 1 ? $"Delete the tag \"{names[0]}\"?" : $"Delete these {names.Count.ToString(CultureInfo.InvariantCulture)} tags?";
        if (names.Count == 1)
        {
            int n = all.Count(e => Has(e, names));
            string apart = n switch
            {
                0 => "No app has this tag.",
                1 => "1 app has this tag. The app stays in your list and only loses the tag.",
                _ => $"{n.ToString(CultureInfo.InvariantCulture)} apps have this tag. The apps stay in your list and only lose the tag.",
            };
            return $"{apart} This can't be undone.\n{end}";
        }

        string lines = string.Join('\n', names.Select(t => $"{t}: {Apps(all.Count(e => Has(e, [t])))}"));
        return $"{lines}\n\nThe apps stay in your list and only lose the tags. This can't be undone.\n{end}";

        static string Apps(int n) => n == 1 ? "1 app" : $"{n.ToString(CultureInfo.InvariantCulture)} apps";
    }

    private static bool Has(AppEntry app, IReadOnlyList<string> names) => app.Tags.Any(t => names.Contains(t, StringComparer.OrdinalIgnoreCase));
}
