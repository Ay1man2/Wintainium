using System.Diagnostics;
using System.IO;
using Wintainium.WindowTest;

// Usage: dotnet run --project tests/Wintainium.WindowTest -- <Wintainium.exe> [screenshot folder]
// Exit code 0: every step passed; 1: a step failed; 2: wrong arguments.
if (args.Length is < 1 or > 2 || !File.Exists(args[0]))
{
    Console.Error.WriteLine("Usage: Wintainium.WindowTest <path to Wintainium.exe> [screenshot folder]");
    return 2;
}

string shots = Path.GetFullPath(args.Length == 2 ? args[1] : "window-test");
Directory.CreateDirectory(shots);
Native.UseRealPixels();

try
{
    var time = Stopwatch.StartNew();
    ShortcutCheck.Run(Path.GetFullPath(args[0]));
    Console.WriteLine($"PASS  shortcuts after an update ({time.Elapsed.TotalSeconds:0.0} s)");
}
#pragma warning disable CA1031 // whatever went wrong, the check failed
catch (Exception ex)
#pragma warning restore CA1031
{
    Console.WriteLine($"FAIL  shortcuts after an update: {(ex is StepFailedException ? ex.Message : ex)}");
    return 1;
}

try
{
    var time = Stopwatch.StartNew();
    InstallCheck.Run(Path.GetFullPath(args[0]), name => Native.Screenshot(Path.Combine(shots, $"00-install-{name}.png")));
    Console.WriteLine($"PASS  first install ({time.Elapsed.TotalSeconds:0.0} s)");
}
#pragma warning disable CA1031 // whatever went wrong, the check failed
catch (Exception ex)
#pragma warning restore CA1031
{
    Console.WriteLine($"FAIL  first install: {(ex is StepFailedException ? ex.Message : ex)}");
    Native.Screenshot(Path.Combine(shots, "00-install-FAILED.png"));
    return 1;
}

using var data = new SampleData();
using var app = new AppWindow(Path.GetFullPath(args[0]), data.Folder);
int n = 0;
foreach ((string name, Action<AppWindow, SampleData> run) in Steps.All)
{
    n++;
    var time = Stopwatch.StartNew();
    string shot = Path.Combine(shots, $"{n:00}-{name.Replace(' ', '-')}");
    app.OnShot = part => Native.Screenshot($"{shot}{(part.Length > 0 ? "-" + part : "")}.png");
    try
    {
        run(app, data);
        Console.WriteLine($"PASS  {name} ({time.Elapsed.TotalSeconds:0.0} s)");
    }
#pragma warning disable CA1031 // whatever went wrong, the step failed: say so with a picture of the screen
    catch (Exception ex)
#pragma warning restore CA1031
    {
        // the later steps would start from an unknown window, so stop here
        Console.WriteLine($"FAIL  {name}: {(ex is StepFailedException ? ex.Message : ex)}");
        Console.WriteLine(app.Describe());
        app.OnShot("FAILED");
        return 1;
    }
}

Console.WriteLine($"All {n} steps passed.");
return 0;
