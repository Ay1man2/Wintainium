using System.Text.Json;
using System.Text.Json.Nodes;
using Wintainium.Core.Json;

namespace Wintainium.Core.Data;

/// <summary>
/// wintainium-settings.json: the choices made in Setup and a few switches. Unknown keys are kept.
/// A file that can't be read counts as empty, as in v0.3.0 (D-06).
/// </summary>
public sealed class Settings
{
    public const int DefaultGraceDays = 3;
    public const int DefaultCacheMinutes = 60;

    /// <summary>The font of the windows unless another one is picked.</summary>
    public const string DefaultFont = "Montserrat";

    /// <summary>The font of v0.4.1 and earlier.</summary>
    public const string OriginalFont = "Segoe UI";

    /// <summary>Never changed, only replaced: a check reads it on other threads while the user picks a tag's colour.</summary>
    private volatile JsonObject json;

    private Settings(string path, JsonObject json)
    {
        FilePath = path;
        this.json = json;
    }

    public string FilePath { get; }

    /// <summary>The file is there but could not be read, so what it holds is unknown. Only what the user asks for may replace it.</summary>
    public bool Unreadable { get; private init; }

    public static Settings Load(string path)
    {
        JsonObject obj = [];
        bool unreadable = false;
        if (File.Exists(path))
        {
            unreadable = true;
            try
            {
                if (JsonFiles.ReadFile(path) is JsonObject o)
                {
                    obj = o;
                    unreadable = false;
                }
            }
            catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
            {
                obj = [];
            }
        }

        return new Settings(path, obj) { Unreadable = unreadable };
    }

    /// <summary>Folder for apps installed with Add app, when set.</summary>
    public string? InstallRoot => json.IsTruthy("installRoot") ? json.GetString("installRoot") : null;

    /// <summary>Folder for downloads, when set.</summary>
    public string? DownloadDir => json.IsTruthy("downloadDir") ? json.GetString("downloadDir") : null;

    /// <summary>True once the setup wizard was finished or closed.</summary>
    public bool SetupDone => json.IsTruthy("setupDone");

    /// <summary>
    /// Wintainium's own row in gold: on unless turned off. ($settings.goldSelf -ne $false in
    /// PowerShell, so false, "false" and 0 all turn it off.)
    /// </summary>
    public bool GoldSelf
    {
        get
        {
            JsonNode? node = json.GetField("goldSelf");
            if (node is not JsonValue v)
            {
                return true;
            }

            return v.GetValueKind() switch
            {
                JsonValueKind.False => false,
                JsonValueKind.String => !string.Equals(v.GetValue<string>(), "false", StringComparison.OrdinalIgnoreCase),
                JsonValueKind.Number => JsonObjectExtensions.NumberOf(v) != 0,
                _ => true,
            };
        }
    }

    /// <summary>
    /// The font of the windows: <see cref="OriginalFont"/> when it was picked in Setup, else
    /// <see cref="DefaultFont"/>, also when the value is missing, broken or not one of the two (X-31).
    /// Read before the main window opens, where an exception would end the app, so it never throws.
    /// </summary>
    public string Font
    {
        get
        {
            try
            {
                return string.Equals(json.GetString("font"), OriginalFont, StringComparison.OrdinalIgnoreCase) ? OriginalFont : DefaultFont;
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                // System.Text.Json reads values late: a key that is there twice, or text that isn't valid Unicode
                return DefaultFont;
            }
        }
    }

    /// <summary>Scan entries hidden with "Don't show again".</summary>
    public IReadOnlyList<string> ScanIgnore => json.GetStringList("scanIgnore");

    /// <summary>Days a release must be newer than the program before it counts as an update (L-06).</summary>
    public int GraceDays => json.GetPositiveInt("graceDays") ?? DefaultGraceDays;

    /// <summary>Minutes a release lookup is reused (L-06).</summary>
    public int CacheMinutes => json.GetPositiveInt("cacheMinutes") ?? DefaultCacheMinutes;

    /// <summary>Folder of EmuDeck.exe, when the user moved it (replaces -EmuDeckExe, L-07).</summary>
    public string? EmuDeckExe => json.IsTruthy("emuDeckExe") ? json.GetString("emuDeckExe") : null;

    /// <summary>The colour picked for a tag, one of <see cref="AppTags.Colors"/>. Missing or broken means the tag's default.</summary>
    public string TagColor(AppTag tag)
    {
        ArgumentNullException.ThrowIfNull(tag);
        try
        {
            string named = json.GetField(ColorKey(tag)) is JsonObject colors ? colors.GetString(tag.Text) : "";
            return AppTags.Colors.FirstOrDefault(c => c.Equals(named, StringComparison.OrdinalIgnoreCase)) ?? AppTags.DefaultColor(tag);
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            // as with Font: a key that is there twice, or text that isn't valid Unicode
            return AppTags.DefaultColor(tag);
        }
    }

    /// <summary>Saves a tag's colour. The default one is not written, and the key goes with the last colour.</summary>
    public void SetTagColor(AppTag tag, string color)
    {
        ArgumentNullException.ThrowIfNull(tag);
        string key = ColorKey(tag);
        var next = (JsonObject)json.DeepClone();
        JsonObject colors = CopyOf(next.GetField(key));
        if (color == AppTags.DefaultColor(tag))
        {
            colors.RemoveField(tag.Text);
        }
        else
        {
            colors.SetField(tag.Text, color);
        }

        if (colors.Count > 0)
        {
            next.SetField(key, colors);
        }
        else
        {
            next.RemoveField(key);
        }

        json = next;
        JsonFiles.WriteFileAtomic(FilePath, next);

        // colours with a tag in them twice can't be read, so every tag had its default already: start over
        static JsonObject CopyOf(JsonNode? saved)
        {
            try
            {
                return saved is JsonObject o ? new JsonObject(o.Select(kv => KeyValuePair.Create(kv.Key, kv.Value?.DeepClone()))) : [];
            }
            catch (ArgumentException)
            {
                return [];
            }
        }
    }

    /// <summary>The own tags to offer also when no app has them. Broken text counts as none.</summary>
    public IReadOnlyList<string> Tags
    {
        get
        {
            try
            {
                return AppTags.Clean(json.GetStringList("tags"));
            }
            catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
            {
                return [];
            }
        }
    }

    /// <summary>Forgets own tags for good, with their colours.</summary>
    public void RemoveTags(IReadOnlyList<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        var values = new Dictionary<string, JsonNode?> { ["tags"] = AppTags.ToJson(Tags.Except(names, StringComparer.OrdinalIgnoreCase)) };
        foreach (string name in names)
        {
            SetTagColor(AppTag.Own(name), AppTags.DefaultColor(AppTag.Own(name)));
        }

        Save(values);
    }

    /// <summary>Apart, so an own tag called "GitHub" can have another colour than the source.</summary>
    private static string ColorKey(AppTag tag) => tag.IsSource ? "sourceColors" : "tagColors";

    public JsonNode? this[string key] => json.GetField(key);

    /// <summary>Sets values and writes the file (Save-Settings).</summary>
    public void Save(IReadOnlyDictionary<string, JsonNode?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var next = (JsonObject)json.DeepClone();
        foreach (KeyValuePair<string, JsonNode?> kv in values)
        {
            next.SetField(kv.Key, kv.Value?.DeepClone());
        }

        json = next;
        JsonFiles.WriteFileAtomic(FilePath, next);
    }

    public void Save(string key, JsonNode? value) => Save(new Dictionary<string, JsonNode?> { [key] = value });
}
