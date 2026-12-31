using Wintainium.Core.Data;
using Wintainium.Core.Json;
using Wintainium.Core.Logging;
using Wintainium.Core.Session;
using Wintainium.Tests.Helpers;

namespace Wintainium.Tests.Data;

public class SaveTests
{
    private const string Id = "0123456789abcdef0123456789abcdef";
    private static readonly TimeSpan Long = TimeSpan.FromSeconds(30);

    [Fact(DisplayName = "X-50: closing waits for a running save, and no other starts after it")]
    public async Task Closing_waits_for_a_running_save()
    {
        var gate = new SaveGate();
        using var started = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        bool saved = false;
        Task save = Task.Run(() => gate.Run(() =>
        {
            started.Set();
            finish.Wait(Long);
            saved = true;
        }));
        Assert.True(started.Wait(Long));

        Task<bool> close = Task.Run(() => gate.Close(Long));
        await Task.Delay(100);
        Assert.False(close.IsCompleted);
        finish.Set();
        Assert.True(await close);
        Assert.True(saved);
        await save;

        bool late = false;
        new Thread(() => gate.Run(() => late = true)) { IsBackground = true }.Start();
        await Task.Delay(100);
        Assert.False(late);
    }

    [Fact(DisplayName = "X-50: a save that hangs doesn't keep Wintainium open")]
    public async Task Closing_gives_up_on_a_save_that_hangs()
    {
        var gate = new SaveGate();
        using var started = new ManualResetEventSlim();
        using var finish = new ManualResetEventSlim();
        Task save = Task.Run(() => gate.Run(() =>
        {
            started.Set();
            finish.Wait(Long);
        }));
        Assert.True(started.Wait(Long));
        Assert.False(gate.Close(TimeSpan.FromMilliseconds(50)));
        finish.Set();
        await save;
    }

    [Fact(DisplayName = "X-52: the thread that ends Wintainium goes on without saving")]
    public void The_closing_thread_never_waits_for_itself()
    {
        var gate = new SaveGate();
        bool saved = false;
        var ending = new Thread(() =>
        {
            gate.Close(Long);
            gate.Run(() => saved = true);
        })
        { IsBackground = true };
        ending.Start();
        Assert.True(ending.Join(Long));
        Assert.False(saved);
    }

    [Fact(DisplayName = "X-50: a save that fails doesn't hold up closing")]
    public void A_failed_save_is_over()
    {
        var gate = new SaveGate();
        Assert.Throws<IOException>(() => gate.Run(() => throw new IOException("disk full")));
        Assert.True(gate.Close(TimeSpan.Zero));
    }

    [Fact(DisplayName = "X-50: opening the data folder deletes old temp files of its own saves and nothing else")]
    public void Old_leftovers_are_deleted_at_start()
    {
        using var dir = new TempDir();
        string[] gone =
        [
            $".wintainium-cache.json.{Id}.tmp",
            $".wintainium-apps.json.{Id}.tmp",
            $".wintainium-settings.json.{Id}.tmp",
            $"wintainium-token.xml.{Id}.tmp",
        ];
        string[] kept =
        [
            "notes.tmp",
            $"other.json.{Id}.tmp",
            $".my-wintainium-cache.json.{Id}.tmp",
            ".wintainium-cache.json.backup.tmp",
            $"wintainium-cache.json.{Id}.tmp.txt",
            "wintainium-cache.json.bak",
            $"sub/.wintainium-cache.json.{Id}.tmp",
        ];
        foreach (string f in gone.Concat(kept))
        {
            File.SetLastWriteTimeUtc(dir.Write(f, "x"), DateTime.UtcNow.AddHours(-1));
        }

        // maybe another Wintainium's, saving right now
        string recent = $".wintainium-cache.json.{new string('a', 32)}.tmp";
        dir.Write(recent, "x");

        using (AppSession.Open(dir.Path, new MemoryLog(), new FakeProtector()))
        {
        }

        Assert.All(gone, f => Assert.False(File.Exists(dir.File(f)), f));
        Assert.All(kept.Append(recent), f => Assert.True(File.Exists(dir.File(f)), f));
    }
}
