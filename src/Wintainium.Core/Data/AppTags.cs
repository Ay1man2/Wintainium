using System.Text.Json.Nodes;

namespace Wintainium.Core.Data;

/// <summary>A tag as the list shows it: where an app's releases come from, or one of the user's own.</summary>
/// <param name="Text">What it says.</param>
/// <param name="Kind">The source in lower case ("github", "itch"...), or <see cref="OwnKind"/>.</param>
public sealed record AppTag(string Text, string Kind)
{
    public const string OwnKind = "own";

    /// <summary>Set by Wintainium from the entry's source; can't be edited.</summary>
    public bool IsSource => Kind != OwnKind;

    public static AppTag Own(string text) => new(text, OwnKind);

    /// <summary>Own tags are the same in any case; a source and an own tag never are.</summary>
    public bool Equals(AppTag? other) => other is not null && Kind == other.Kind && string.Equals(Text, other.Text, StringComparison.OrdinalIgnoreCase);

    public override int GetHashCode() => HashCode.Combine(Kind, StringComparer.OrdinalIgnoreCase.GetHashCode(Text));

    public override string ToString() => Text;
}

/// <summary>The rules for tags (X-40): an app's source tag, and the names of the user's own.</summary>
public static class AppTags
{
    /// <summary>Longest name that can be typed.</summary>
    public const int MaxLength = 20;

    /// <summary>The colours to pick from.</summary>
    public static readonly IReadOnlyList<string> Colors = ["purple", "blue", "sky", "teal", "green", "yellow", "orange", "red", "pink", "gray"];

    /// <summary>A tag's colour until another one is picked.</summary>
    public static string DefaultColor(AppTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        return tag.Kind switch
        {
            AppTag.OwnKind => "purple",
            "github" => "blue",
            "gitlab" => "orange",
            "itch" => "pink",
            "gitea" => "teal",
            "dolphin" => "sky",
            _ => "gray",
        };
    }

    /// <summary>The tag for where an entry's releases come from. Self-hosted sites go by their address.</summary>
    public static AppTag SourceOf(AppEntry app)
    {
        ArgumentNullException.ThrowIfNull(app);
        return SourceOf(app.Source, app.Api, app.Url);
    }

    /// <summary>The same for an entry that isn't made yet, from what it will say.</summary>
    public static AppTag SourceOf(string source, string api, string url)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(url);
        string kind = source.Trim().ToLowerInvariant();
        return kind switch
        {
            "github" => new AppTag("GitHub", kind),
            "gitlab" => new AppTag("GitLab", kind),
            "itch" => new AppTag("itch.io", kind),
            "dolphin" => new AppTag("Dolphin", kind),
            "gitea" => new AppTag(Site(api), kind),
            _ => new AppTag(url.Length > 0 ? "Website" : "Manual", "manual"),
        };

        static string Site(string link)
        {
            string host = Uri.TryCreate(link, UriKind.Absolute, out Uri? u) ? u.Host : "";
            host = host.StartsWith("www.", StringComparison.OrdinalIgnoreCase) ? host[4..] : host;
            return host.Equals("codeberg.org", StringComparison.OrdinalIgnoreCase) ? "Codeberg" : host.Length > 0 ? host : "Forgejo";
        }
    }

    /// <summary>Names without extra spaces, empty ones and repeats (in any case), in the same order.</summary>
    public static IReadOnlyList<string> Clean(IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return [.. names
            .Select(n => string.Join(' ', n.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)))
            .Where(n => n.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)];
    }

    public static JsonArray ToJson(IEnumerable<string> names) => new([.. names.Select(n => (JsonNode)n)]);

    /// <summary>The own tags in use, by name. Written differently in two entries, the first spelling counts.</summary>
    public static IReadOnlyList<string> InUse(IEnumerable<AppEntry> apps) =>
        [.. Clean(apps.SelectMany(a => a.Tags)).Order(StringComparer.OrdinalIgnoreCase)];

    /// <summary>Typed text with every name in it (commas between several) cut to <see cref="MaxLength"/>.</summary>
    public static string Limit(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return string.Join(',', text.Split(',').Select(Cut));

        static string Cut(string part)
        {
            int start = part.Length - part.TrimStart().Length;
            if (part.TrimEnd().Length - start <= MaxLength)
            {
                return part;
            }

            int end = start + MaxLength;
            return part[..(char.IsHighSurrogate(part[end - 1]) ? end - 1 : end)]; // never half an emoji
        }
    }

    /// <summary>The names in typed text (commas between several), each in its known spelling when there is one.</summary>
    public static IReadOnlyList<string> Typed(string text, IReadOnlyList<string> known)
    {
        ArgumentNullException.ThrowIfNull(text);
        return [.. Clean(text.Split(',')).Select(n => known.FirstOrDefault(k => k.Equals(n, StringComparison.OrdinalIgnoreCase)) ?? n)];
    }
}
