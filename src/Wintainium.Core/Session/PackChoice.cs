using System.Globalization;
using System.Text.Json.Nodes;
using Wintainium.Core.Json;

namespace Wintainium.Core.Session;

/// <summary>A pack of known-packs.json: apps that Get apps selects together. Any number of packs can share an app.</summary>
/// <param name="Apps">The names the apps have in known-apps.json. Each is one Wintainium can install.</param>
public sealed record AppPack(string Name, IReadOnlyList<string> Apps)
{
    public static AppPack From(JsonObject json)
    {
        ArgumentNullException.ThrowIfNull(json);
        return new AppPack(json.GetString("name"), json.GetStringList("apps"));
    }
}

/// <summary>What Get apps shows for a pack.</summary>
/// <param name="CanSelect">False when nothing of it is left to install.</param>
public sealed record PackView(bool Selected, bool CanSelect, string State, string Note);

/// <summary>Which apps are selected in Get apps, one by one or by pack.</summary>
public sealed class PackChoice
{
    private readonly Dictionary<string, GetRow> rows;
    private readonly HashSet<string> here = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> selected = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> packsOn = new(StringComparer.OrdinalIgnoreCase);

    public PackChoice(IReadOnlyList<AppPack> packs, IEnumerable<GetRow> rows)
    {
        ArgumentNullException.ThrowIfNull(rows);
        Packs = packs ?? throw new ArgumentNullException(nameof(packs));
        this.rows = rows.ToDictionary(r => r.App.Name, StringComparer.OrdinalIgnoreCase);
        here.UnionWith(this.rows.Values.Where(r => r.State is GetState.Listed or GetState.OnThisPc).Select(r => r.App.Name));
    }

    public IReadOnlyList<AppPack> Packs { get; }

    /// <summary>How many apps Install would fetch.</summary>
    public int Count => rows.Keys.Count(IsSelected);

    /// <summary>7-Zip is also selected as long as a selected app needs it.</summary>
    public bool IsSelected(string app) => selected.Contains(app) || (Same(app, GetApps.SevenZipName) && Ready(app) && selected.Any(NeedsSevenZip));

    /// <summary>The app can only be unpacked once 7-Zip is installed, and it isn't yet.</summary>
    public bool NeedsSevenZip(string app) => !here.Contains(GetApps.SevenZipName) && rows.TryGetValue(app, out GetRow? r) && r.NeedsSevenZip;

    /// <summary>The app goes to the top of the list: it is in a selected pack, or 7-Zip that one of them needs.</summary>
    public bool ComesFirst(string app) =>
        InSelectedPack(app) || (Same(app, GetApps.SevenZipName) && IsSelected(app) && selected.Any(a => NeedsSevenZip(a) && InSelectedPack(a)));

    /// <summary>Selects or deselects one app. A pack with none of its apps selected any more is off.</summary>
    public void Select(string app, bool on)
    {
        if (on)
        {
            if (Ready(app))
            {
                selected.Add(app);
            }

            return;
        }

        selected.Remove(app);
        if (Same(app, GetApps.SevenZipName))
        {
            selected.RemoveWhere(NeedsSevenZip);
        }

        packsOn.RemoveWhere(name => !Packs.Any(p => Same(p.Name, name) && p.Apps.Any(IsSelected)));
    }

    /// <summary>Selects what is left to install of a pack, or deselects it, except for apps another selected pack has too.</summary>
    public void SelectPack(AppPack pack, bool on)
    {
        ArgumentNullException.ThrowIfNull(pack);
        if (on)
        {
            string[] ready = [.. pack.Apps.Where(Ready)];
            selected.UnionWith(ready);
            if (ready.Length > 0)
            {
                packsOn.Add(pack.Name);
            }

            return;
        }

        packsOn.Remove(pack.Name);
        selected.ExceptWith(pack.Apps.Where(a => !InSelectedPack(a)));
    }

    /// <summary>An app was installed: it is here now, and no longer selected.</summary>
    public void Installed(string app)
    {
        here.Add(app); // first, so that installing 7-Zip doesn't deselect the apps that need it
        Select(app, false);
    }

    /// <summary>
    /// The selected apps in the order to install them: 7-Zip first when another one needs it, then those that
    /// need no attention, and the ones with their own setup last.
    /// </summary>
    public IReadOnlyList<string> ToInstall()
    {
        bool sevenZipFirst = selected.Any(NeedsSevenZip);
        return
        [
            .. rows.Values.Where(r => IsSelected(r.App.Name))
                .OrderBy(r => sevenZipFirst && Same(r.App.Name, GetApps.SevenZipName) ? 0 : r.App.IsSetup ? 2 : 1)
                .Select(r => r.App.Name),
        ];
    }

    /// <summary>What Install would do: how much it downloads, where to, and how many setups open.</summary>
    /// <param name="folder">The folder apps are installed into.</param>
    public string Summary(string folder)
    {
        KnownApp[] apps = [.. rows.Values.Where(r => IsSelected(r.App.Name)).Select(r => r.App)];
        if (apps.Length == 0)
        {
            return $"Installs the latest release into {folder}";
        }

        int setups = apps.Count(a => a.IsSetup);
        int mb = apps.Sum(a => a.Megabytes);
        string size = mb == 0 ? "Downloads"
            : (apps.Any(a => a.Megabytes == 0) ? "Downloads more than " : "Downloads about ") + Size(mb);
        return size + (setups < apps.Length ? $" into {folder}" : "")
            + (setups == 0 ? "" : setups == 1 ? ". 1 app opens its own setup." : $". {setups} apps open their own setup.");
    }

    public PackView View(AppPack pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        string[] ready = [.. pack.Apps.Where(Ready)];
        int have = pack.Apps.Count(here.Contains);
        int setups = ready.Count(a => rows[a].App.IsSetup);
        bool on = packsOn.Contains(pack.Name);
        string state = ready.Length == 0 ? (have == pack.Apps.Count ? "You have them all" : "Nothing to install")
            : on ? $"{ready.Count(IsSelected)} of {ready.Length} selected"
            : $"{pack.Apps.Count} apps" + (have > 0 ? $", you have {have}" : "");
        string note = setups == 0 ? "" : setups == 1 ? "1 with its own setup" : $"{setups} with their own setup";
        return new PackView(on, ready.Length > 0, state, note);
    }

    private bool InSelectedPack(string app) => Packs.Any(p => packsOn.Contains(p.Name) && p.Apps.Contains(app, StringComparer.OrdinalIgnoreCase));

    private bool Ready(string app) => !here.Contains(app) && rows.TryGetValue(app, out GetRow? r) && r.State == GetState.Ready;

    /// <summary>Rounded up, since releases grow.</summary>
    private static string Size(int mb) => mb > 990
        ? string.Create(CultureInfo.InvariantCulture, $"{Math.Ceiling(mb / 100.0) / 10:0.#} GB")
        : string.Create(CultureInfo.InvariantCulture, $"{(mb < 10 ? mb : (mb + 9) / 10 * 10)} MB");

    private static bool Same(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
}
