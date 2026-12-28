using System.Text.Json.Nodes;

namespace Wintainium.Core.Scan;

public enum ScanKind
{
    Known,
    Download,
    App,
    Mod,

    /// <summary>An app Windows lists as installed.</summary>
    Installed,
}

/// <summary>One thing the scan found.</summary>
public sealed record ScanRow(ScanKind Kind, string Name, string Source, string Repo, bool Tracked, string Path, string Detail, string Url = "", JsonObject? Def = null)
{
    internal InstalledApp? App { get; init; }

    /// <summary>The key that hides a recognized app, when the catalog has another one with the same page.</summary>
    internal string OwnKey { get; init; } = "";

    /// <summary>What Windows calls a recognized app in its list.</summary>
    internal IReadOnlyList<string> InstalledNames { get; init; } = [];
}

public enum CandidateKind
{
    /// <summary>Recognized at its usual install path: a complete entry.</summary>
    Known,

    /// <summary>A program whose files came from a code host or itch.io page.</summary>
    Found,

    /// <summary>A download with no installed program found: needs Locate.</summary>
    Download,

    /// <summary>An installed app with a project page to check for updates. The person has to look at it and accept it first.</summary>
    Linked,

    /// <summary>An installed app whose only link is an ordinary website: its version can't be checked.</summary>
    Website,

    /// <summary>An app without any link.</summary>
    Unknown,
}

/// <summary>A row of the Scan window's checklist.</summary>
public sealed record ScanCandidate(CandidateKind Kind, string Name, string From, string Exe, JsonObject Def, bool Selected, string Note, string Key)
{
    /// <summary>The installed version, for apps from Windows' list and programs without a source.</summary>
    public string Version { get; init; } = "";

    public string Publisher { get; init; } = "";

    /// <summary>The https page of a <see cref="CandidateKind.Linked"/> or <see cref="CandidateKind.Website"/> app.</summary>
    public string Link { get; init; } = "";

    /// <summary>Windows lists it as installed, so a setup put it there.</summary>
    public bool HasSetup { get; init; }
}

/// <summary>What the Scan window shows.</summary>
public sealed record ScanResult(IReadOnlyList<ScanCandidate> Candidates, int Hidden, int ModCount, IReadOnlyList<ScanRow> Rows, IReadOnlyList<string> Roots)
{
    /// <summary>Installed entries that aren't shown: Microsoft's, Steam games, drivers and the like.</summary>
    public int LeftOut { get; init; }
}
