namespace Wintainium.Core.Json;

/// <summary>
/// Lets saves of the data files finish before the process ends. A check for updates saves from a
/// background thread, which ends with the process: cut off in the middle, its temp file stays behind.
/// </summary>
public sealed class SaveGate
{
    private readonly object gate = new();
    private int running;
    private bool closed;
    private int closedBy;

    /// <summary>The one every save of a data file goes through.</summary>
    public static SaveGate Files { get; } = new();

    /// <summary>
    /// Runs a save. After <see cref="Close"/> it never starts: the thread waits for the process to end.
    /// Only the thread that called Close goes on without saving, because it is the one that ends the process.
    /// </summary>
    public void Run(Action save)
    {
        ArgumentNullException.ThrowIfNull(save);
        lock (gate)
        {
            while (closed)
            {
                if (closedBy == Environment.CurrentManagedThreadId)
                {
                    return;
                }

                Monitor.Wait(gate);
            }

            running++;
        }

        try
        {
            save();
        }
        finally
        {
            lock (gate)
            {
                running--;
                Monitor.PulseAll(gate);
            }
        }
    }

    /// <summary>
    /// The last thing before the process ends: waits for running saves and lets no other start.
    /// False when one is still running after <paramref name="patience"/>.
    /// </summary>
    public bool Close(TimeSpan patience)
    {
        var waited = System.Diagnostics.Stopwatch.StartNew();
        lock (gate)
        {
            closed = true;
            closedBy = Environment.CurrentManagedThreadId;
            while (running > 0)
            {
                TimeSpan left = patience - waited.Elapsed;
                if (left <= TimeSpan.Zero)
                {
                    return false;
                }

                Monitor.Wait(gate, left);
            }

            return true;
        }
    }
}
