using Wintainium.Core.Install;
using Wintainium.Core.Logging;
using Wintainium.Core.Status;

namespace Wintainium.Tests.Helpers;

/// <summary>Answers questions from a script and records them.</summary>
public sealed class FakePrompts : IUserPrompts
{
    public Queue<bool> Confirms { get; } = new();

    public Queue<int?> Choices { get; } = new();

    /// <summary>The ticked items of each tick list; null is Cancel.</summary>
    public Queue<IReadOnlyList<int>?> Ticks { get; } = new();

    public List<string> Asked { get; } = [];

    /// <summary>The questions asked with Yes as the Enter answer.</summary>
    public List<string> YesDefaults { get; } = [];

    /// <summary>Called while a yes/no question is open.</summary>
    public Action? OnConfirm { get; set; }

    public bool Confirm(string question, bool yesIsDefault = false)
    {
        Asked.Add(question);
        OnConfirm?.Invoke();
        if (yesIsDefault)
        {
            YesDefaults.Add(question);
        }

        return Confirms.Count > 0 && Confirms.Dequeue();
    }

    /// <summary>The item selected at the start of each choice; null when none is.</summary>
    public List<int?> EnterPicks { get; } = [];

    public int? Choose(string title, IReadOnlyList<string> items, int? enterPicks)
    {
        Asked.Add(title + ": " + string.Join(" | ", items));
        EnterPicks.Add(enterPicks);
        return Choices.Count > 0 ? Choices.Dequeue() : null;
    }

    public IReadOnlyList<int>? ChooseSeveral(string title, IReadOnlyList<string> items)
    {
        Asked.Add(title + ": " + string.Join(" | ", items));
        return Ticks.Count > 0 ? Ticks.Dequeue() : null;
    }

    /// <summary>What the person does once a setup was started; null is Cancel.</summary>
    public Func<InstalledQuestion, string?> Installed { get; set; } = _ => null;

    public string? PickInstalled(InstalledQuestion question)
    {
        Asked.Add($"Installed: {question.App}");
        return Installed(question);
    }

    /// <summary>What the person does in the box that waits for an update's setup. By default it looks twice, then they stop waiting.</summary>
    public Func<SetupQuestion, SetupAnswer> Setup { get; set; } = q => !q.Changed() && q.Changed() ? SetupAnswer.Updated : SetupAnswer.NotUpdated;

    public List<SetupQuestion> SetupsWaitedFor { get; } = [];

    public SetupAnswer WaitForSetup(SetupQuestion question)
    {
        SetupsWaitedFor.Add(question);
        return Setup(question);
    }

    /// <summary>Answers about the file's name after an update; null is Cancel.</summary>
    public Queue<bool?> Renames { get; } = new();

    public List<RenameQuestion> RenamesAsked { get; } = [];

    public bool? RenameFile(RenameQuestion question)
    {
        RenamesAsked.Add(question);
        return Renames.Count > 0 ? Renames.Dequeue() : null;
    }

    /// <summary>What the person does in the box that closes open apps. By default they press Cancel.</summary>
    public Func<CloseQuestion, bool> Close { get; set; } = _ => false;

    public List<CloseText> ClosesAsked { get; } = [];

    public bool CloseApps(CloseQuestion question)
    {
        ClosesAsked.Add(question.Start);
        return Close(question);
    }

    /// <summary>Answers about whether a file is a setup; null is Cancel.</summary>
    public Queue<bool?> SetupFiles { get; } = new();

    public List<SetupFileQuestion> SetupFilesAsked { get; } = [];

    public bool? IsSetupFile(SetupFileQuestion question)
    {
        SetupFilesAsked.Add(question);
        return SetupFiles.Count > 0 ? SetupFiles.Dequeue() : null;
    }

    /// <summary>Typed answers; null is Cancel.</summary>
    public Queue<string?> Answers { get; } = new();

    public string? Ask(string question)
    {
        Asked.Add(question);
        return Answers.Count > 0 ? Answers.Dequeue() : "";
    }
}

/// <summary>Records what would have been handed to Windows.</summary>
public sealed class FakeShell : IShell
{
    public List<string> Opened { get; } = [];

    public List<string> Started { get; } = [];

    public List<string> Shown { get; } = [];

    public HashSet<string> Running { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void OpenUrl(Uri link) => Opened.Add(link.AbsoluteUri);

    /// <summary>What Windows answers instead of starting a program.</summary>
    public Exception? StartFails { get; set; }

    /// <summary>What a program does when it starts.</summary>
    public Action? OnStart { get; set; }

    public void Start(string file, string workingDirectory)
    {
        if (StartFails is not null)
        {
            throw StartFails;
        }

        Started.Add(file);
        OnStart?.Invoke();
    }

    public List<string> Setups { get; } = [];

    /// <summary>What a setup does when it runs.</summary>
    public Action? OnSetup { get; set; }

    public Task StartSetup(string file, string workingDirectory)
    {
        if (StartFails is not null)
        {
            throw StartFails;
        }

        Setups.Add(file);
        OnSetup?.Invoke();
        return Task.CompletedTask;
    }

    public void ShowInExplorer(string file) => Shown.Add(file);

    public void OpenFolder(string folder) => Shown.Add(folder);

    /// <summary>When set, every program counts as running after this many more checks.</summary>
    public int? StartsAfterChecks { get; set; }

    /// <summary>Programs that stay open when they are asked to close.</summary>
    public HashSet<string> StaysOpen { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> Administrator { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<string> AskedToClose { get; } = [];

    public bool RunsAsAdministrator(string exe) => Administrator.Contains(Path.GetFileNameWithoutExtension(exe));

    public void AskToClose(string exe)
    {
        string name = Path.GetFileNameWithoutExtension(exe);
        AskedToClose.Add(name);
        if (!StaysOpen.Contains(name))
        {
            Running.Remove(name);
        }
    }

    public bool IsRunning(string exe)
    {
        if (StartsAfterChecks is int left)
        {
            StartsAfterChecks = Math.Max(left - 1, 0);
            return left == 0;
        }

        return Running.Contains(Path.GetFileNameWithoutExtension(exe));
    }
}

/// <summary>What is "installed"; a test's setup adds to it.</summary>
public sealed class FakeInstalled : IInstalledPrograms
{
    public List<InstalledProgram> Entries { get; } = [];

    public IReadOnlyList<InstalledProgram> List() => [.. Entries];
}

/// <summary>Shortcuts by name, with the program each one opens.</summary>
public sealed class FakeShortcuts : IShortcuts
{
    public Dictionary<string, string> Targets { get; } = [];

    public HashSet<string> Locked { get; } = [];

    public ShortcutChange Retarget(string oldExe, string newExe)
    {
        string[] hits = [.. Targets.Where(t => t.Value.Equals(oldExe, StringComparison.OrdinalIgnoreCase)).Select(t => t.Key)];
        foreach (string name in hits.Except(Locked))
        {
            Targets[name] = newExe;
        }

        return new ShortcutChange([.. hits.Except(Locked)], [.. hits.Intersect(Locked)]);
    }
}

/// <summary>The programs on this PC with their versions; a test's setup changes them.</summary>
public sealed class FakeProbe : IExeProbe
{
    public Dictionary<string, ExeInfo> Programs { get; } = [];

    public void Set(string exe, string version, int day = 1) => Programs[exe] = new ExeInfo(true, version, new DateTime(2026, 12, day, 0, 0, 0, DateTimeKind.Utc));

    public ExeInfo Probe(string path) => Programs.GetValueOrDefault(path) ?? ExeInfo.Missing;
}

/// <summary>Records what the progress bar would show; a test can act (press Cancel) at any point.</summary>
public sealed class FakeProgress : IUpdateProgress
{
    public List<string> Seen { get; } = [];

    public Action<string>? OnSeen { get; set; }

    public void Downloading(long received, long? total) => See($"{received} of {total?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "?"}");

    public void Working(bool canCancel) => See(canCancel ? "working" : "working, no cancel");

    private void See(string what)
    {
        Seen.Add(what);
        OnSeen?.Invoke(what);
    }
}

/// <summary>Download marks kept in memory, so they can be checked on any OS.</summary>
public sealed class FakeMark : IFileMark
{
    public Dictionary<string, string> Marks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Called for each file as it is marked, so a test can act during a copy.</summary>
    public Action<string>? OnMark { get; set; }

    public void Mark(string file, string hostUrl)
    {
        Marks[Path.GetFullPath(file)] = $"[ZoneTransfer]\r\nZoneId=3\r\nHostUrl={hostUrl}\r\n";
        OnMark?.Invoke(file);
    }

    public string? Read(string file) => Marks.GetValueOrDefault(Path.GetFullPath(file));
}

public sealed class FakeThreats(ThreatDetection? detection, bool needsAdmin = false, Exception? fails = null) : IThreatInfo
{
    public ThreatDetection? FindRecent(string fileName) =>
        fails is not null ? throw fails : needsAdmin ? throw new UnauthorizedAccessException() : detection;
}

/// <summary>Records the program and arguments; runs an action in its place.</summary>
public sealed class FakeRunner(Func<string, IReadOnlyList<string>, ProcessOutcome> run) : IProcessRunner
{
    public List<(string File, IReadOnlyList<string> Args)> Runs { get; } = [];

    public CancellationToken LastCancel { get; private set; }

    public Task<ProcessOutcome> RunAsync(string file, IReadOnlyList<string> arguments, Action tick, TimeSpan tickEvery, CancellationToken cancel = default)
    {
        Runs.Add((file, arguments));
        LastCancel = cancel;
        tick();
        return Task.FromResult(run(file, arguments));
    }
}

/// <summary>An install context wired to fakes and a temp folder.</summary>
public sealed class InstallRig : IDisposable
{
    public InstallRig(FakeHttp? http = null)
    {
        Http = http ?? new FakeHttp();
        Client = Http.Client();
        Ctx = new InstallContext
        {
            Http = Client,
            Log = Log,
            Prompts = Prompts,
            Shell = Shell,
            Mark = Mark,
            Threats = Threats,
            Progress = Progress,
            Installed = Installed,
            Shortcuts = Shortcuts,
            Probe = Probe,
            Processes = Runner,
            DownloadDir = Dir.File("dl"),
            EmuDeckExe = Dir.File("EmuDeck/EmuDeck.exe"),
            EmuDeckData = Dir.File("AppData/EmuDeck"),
            TempDir = Dir.File("tmp"),
            Delay = (_, _) => Task.CompletedTask,
            Now = () => Now,
        };
        Directory.CreateDirectory(Ctx.TempDir);
    }

    public TempDir Dir { get; } = new();

    public FakeHttp Http { get; }

    public HttpClient Client { get; }

    public MemoryLog Log { get; } = new();

    public FakePrompts Prompts { get; } = new();

    public FakeShell Shell { get; } = new();

    public FakeMark Mark { get; } = new();

    public FakeThreats Threats { get; set; } = new(null);

    public FakeRunner Runner { get; set; } = new((_, _) => new ProcessOutcome(0, ""));

    public FakeProgress Progress { get; } = new();

    public FakeInstalled Installed { get; } = new();

    public FakeShortcuts Shortcuts { get; } = new();

    public FakeProbe Probe { get; } = new();

    public DateTime Now { get; set; } = new(2026, 11, 27, 14, 30, 0);

    public InstallContext Ctx { get; private set; }

    /// <summary>Rebuilds the context after a fake was swapped.</summary>
    public InstallContext Rebuild()
    {
        Ctx = new InstallContext
        {
            Http = Client,
            Log = Log,
            Prompts = Prompts,
            Shell = Shell,
            Mark = Mark,
            Threats = Threats,
            Progress = Progress,
            Installed = Installed,
            Shortcuts = Shortcuts,
            Probe = Probe,
            Processes = Runner,
            DownloadDir = Ctx.DownloadDir,
            EmuDeckExe = Ctx.EmuDeckExe,
            EmuDeckData = Ctx.EmuDeckData,
            TempDir = Ctx.TempDir,
            Delay = Ctx.Delay,
            Now = () => Now,
        };
        return Ctx;
    }

    public void Dispose()
    {
        Client.Dispose();
        Http.Dispose();
        Dir.Dispose();
    }
}
