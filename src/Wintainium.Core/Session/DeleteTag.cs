using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Data;
using Wintainium.Core.Install;
using Wintainium.Core.Logging;

namespace Wintainium.Core.Session;

/// <summary>Deletes an own tag for good: from every app, from the tags to pick, and its colour (X-40).</summary>
public static class DeleteTag
{
    /// <summary>Asks first. True when the tag was deleted. Apps always stay in the list.</summary>
    public static bool Run(AppSession session, AppTag tag, IUserPrompts prompts)
    {
        ArgumentNullException.ThrowIfNull(session);
        ArgumentNullException.ThrowIfNull(tag);
        ArgumentNullException.ThrowIfNull(prompts);
        string name = tag.Text;
        if (tag.IsSource || !prompts.Confirm(Question(name, session.List.Entries.Count(e => Has(e, name)))))
        {
            return false;
        }

        (AppEntry App, JsonObject Before)[] changed = [.. session.List.Entries.Where(e => Has(e, name)).Select(e => (e, (JsonObject)e.Json.DeepClone()))];
        try
        {
            foreach ((AppEntry app, _) in changed)
            {
                app.Tags = [.. app.Tags.Except([name], StringComparer.OrdinalIgnoreCase)];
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

        session.Settings.RemoveTag(name);
        session.Log.Write($"  Deleted the tag {name}.", LogColor.Green);
        return true;
    }

    /// <summary>What goes and what stays, then the question on the last line.</summary>
    public static string Question(string name, int apps)
    {
        string who = apps switch
        {
            0 => "No app has this tag.",
            1 => "1 app has this tag. The app stays in your list and only loses the tag.",
            _ => $"{apps.ToString(CultureInfo.InvariantCulture)} apps have this tag. The apps stay in your list and only lose the tag.",
        };
        return $"{who} This can't be undone.\nDelete the tag \"{name}\"?";
    }

    private static bool Has(AppEntry app, string name) => app.Tags.Contains(name, StringComparer.OrdinalIgnoreCase);
}
