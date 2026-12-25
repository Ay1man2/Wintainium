using Wintainium.Core.Install;
using Wintainium.Core.Releases;

namespace Wintainium.Core.Session;

/// <summary>
/// What Add app must know for a Modrinth file besides the usual answers: the Minecraft version and mod
/// loader it is for, and the game folder it goes into. Picking a Prism instance answers all three.
/// </summary>
public sealed class ModPlan
{
    private readonly string subfolder;

    /// <param name="version">The version a link names, or "".</param>
    public ModPlan(ModrinthProject project, IReadOnlyList<PrismInstance> instances, string version = "")
    {
        Project = project ?? throw new ArgumentNullException(nameof(project));
        Instances = instances ?? throw new ArgumentNullException(nameof(instances));
        subfolder = project.Type switch
        {
            "resourcepack" => "resourcepacks",
            "shader" => "shaderpacks",
            _ => "mods",
        };

        // one page can stand for a Fabric and a NeoForge file with the same version number
        List<ModrinthVersion> linked = [.. project.Versions.Where(v => version.Length > 0 && (v.Release.Tag == version || v.Id == version))];
        List<string> games = [.. project.GameVersions.Where(g => linked.Any(v => v.GameVersions.Contains(g)))];
        List<string> loaders = [.. linked.SelectMany(v => v.Loaders).Distinct()];
        List<PrismInstance> fit = [.. Fitting.Where(i => linked.Count == 0 || (games.Contains(i.GameVersion) && (!NeedsLoader || loaders.Contains(LoaderIn(i)!))))];
        if (fit.Count == 1)
        {
            Use(fit[0]);
            return;
        }

        // with several instances that could be meant, the newest Minecraft version among them is shown until one is picked
        SetGameVersion(games.Count > 0 ? games[0]
            : project.GameVersions.FirstOrDefault(g => fit.Any(i => i.GameVersion == g)) ?? (project.GameVersions.Count > 0 ? project.GameVersions[0] : ""));
        if (NeedsLoader && Loader.Length == 0 && loaders.Count == 1)
        {
            Loader = loaders[0];
        }
    }

    public ModrinthProject Project { get; }

    public IReadOnlyList<PrismInstance> Instances { get; }

    public string GameVersion { get; private set; } = "";

    /// <summary>"" for resource packs and shaders, and until one is picked when there are several.</summary>
    public string Loader { get; private set; } = "";

    /// <summary>The folder of the picked instance, or "".</summary>
    public string Folder { get; private set; } = "";

    /// <summary>The instance <see cref="Folder"/> belongs to.</summary>
    public PrismInstance? Instance { get; private set; }

    /// <summary>A mod only works with its loader; packs work with any.</summary>
    public bool NeedsLoader => Project.Type == "mod";

    public IReadOnlyList<string> Loaders => NeedsLoader ? Project.LoadersFor(GameVersion) : [];

    /// <summary>The instances this project has a version for.</summary>
    public IReadOnlyList<PrismInstance> Fitting => [.. Instances.Where(i => LoaderIn(i) is not null)];

    /// <summary>Another Minecraft version; the loader stays when there is a version for it.</summary>
    public void SetGameVersion(string gameVersion)
    {
        GameVersion = gameVersion;
        IReadOnlyList<string> loaders = Loaders;
        Loader = loaders.Contains(Loader) ? Loader : loaders.Count == 1 ? loaders[0] : "";
        LeaveOther();
    }

    public void SetLoader(string loader)
    {
        Loader = loader;
        LeaveOther();
    }

    /// <summary>A file for another Minecraft version or loader must not go into the instance picked before.</summary>
    private void LeaveOther()
    {
        if (Instance is PrismInstance i && (i.GameVersion != GameVersion || LoaderIn(i) != Loader))
        {
            Instance = null;
            Folder = "";
        }
    }

    public void Use(PrismInstance instance)
    {
        ArgumentNullException.ThrowIfNull(instance);
        GameVersion = instance.GameVersion;
        Loader = LoaderIn(instance) ?? "";
        Folder = Path.Combine(instance.GameFolder, subfolder);
        Instance = instance;
    }

    /// <summary>A folder picked by hand: when it belongs to an instance, that says what it is for.</summary>
    public void UseFolder(string folder)
    {
        if (PrismInstances.Of(folder) is PrismInstance i)
        {
            GameVersion = i.GameVersion;
            Loader = LoaderIn(i) ?? "";
        }
    }

    public ModrinthVersion? Latest(bool prerelease) => Project.Latest(GameVersion, Loader, prerelease);

    /// <summary>What the version needs besides itself, by name.</summary>
    public string Needs(bool prerelease) =>
        string.Join(", ", (Latest(prerelease)?.Needs ?? []).Select(id => Project.Names.GetValueOrDefault(id, "")).Where(n => n.Length > 0));

    /// <summary>The loader to look for in an instance ("" when it doesn't matter), or null when nothing fits. Quilt runs Fabric mods.</summary>
    private string? LoaderIn(PrismInstance i)
    {
        IReadOnlyList<string> has = Project.LoadersFor(i.GameVersion);
        return !NeedsLoader ? (has.Count > 0 ? "" : null)
            : i.Loader.Length == 0 ? null
            : has.Contains(i.Loader) ? i.Loader
            : i.Loader == "quilt" && has.Contains("fabric") ? "fabric"
            : null;
    }
}
