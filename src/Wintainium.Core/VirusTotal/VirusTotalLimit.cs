namespace Wintainium.Core.VirusTotal;

/// <summary>No check is possible before <paramref name="Until"/>.</summary>
/// <param name="Daily">The day's checks are used up, not only the minute's.</param>
/// <param name="Refused">VirusTotal said so, before Wintainium's own count did.</param>
public sealed record LimitReached(DateTimeOffset Until, bool Daily, bool Refused = false);

/// <summary>
/// Counts the checks of a free key: 4 a minute and 500 a day, which starts at 00:00 UTC. VirusTotal's own
/// refusal says neither which limit it was nor when to come back, so this knows better in most cases.
/// </summary>
public sealed class VirusTotalLimit(TimeProvider clock)
{
    public const int PerMinute = 4;
    public const int PerDay = 500;

    private static readonly TimeSpan Minute = TimeSpan.FromMinutes(1);

    /// <summary>A refusal longer ago than this says nothing about the next one.</summary>
    private static readonly TimeSpan Recent = TimeSpan.FromMinutes(10);

    private readonly Lock gate = new();
    private readonly Queue<DateTimeOffset> lastMinute = new();
    private DateTime day;
    private int today;
    private LimitReached? refused;
    private DateTimeOffset? refusedLast;

    /// <summary>Counts a check that is about to be sent, or says why it can't be sent now.</summary>
    public LimitReached? Take()
    {
        lock (gate)
        {
            DateTimeOffset now = clock.GetUtcNow();
            if (refused is not null && now < refused.Until)
            {
                return refused;
            }

            refused = null;
            if (day != now.UtcDateTime.Date)
            {
                day = now.UtcDateTime.Date;
                today = 0;
            }

            while (lastMinute.TryPeek(out DateTimeOffset first) && (now - first >= Minute || first > now))
            {
                lastMinute.Dequeue();
            }

            if (today >= PerDay)
            {
                return new LimitReached(NextDay(now), Daily: true);
            }

            if (lastMinute.Count >= PerMinute)
            {
                return new LimitReached(lastMinute.Peek() + Minute, Daily: false);
            }

            lastMinute.Enqueue(now);
            today++;
            return null;
        }
    }

    /// <summary>
    /// VirusTotal refused a check: the key is used elsewhere too, or was before Wintainium started. A minute's
    /// wait is enough for the minute limit; refused again soon after it, on the same day, it's the day's.
    /// </summary>
    public LimitReached Refused()
    {
        lock (gate)
        {
            DateTimeOffset now = clock.GetUtcNow();
            if (refused is not null && now < refused.Until)
            {
                return refused; // another check sent at the same time
            }

            bool again = refusedLast is DateTimeOffset last && now - last <= Recent && last.UtcDateTime.Date == now.UtcDateTime.Date;
            refused = again ? new LimitReached(NextDay(now), Daily: true, Refused: true) : new LimitReached(now + Minute, Daily: false, Refused: true);
            refusedLast = now;
            return refused;
        }
    }

    /// <summary>VirusTotal answered a check.</summary>
    public void Answered()
    {
        lock (gate)
        {
            refusedLast = null;
        }
    }

    /// <summary>A new key was saved, and checking it was its first check.</summary>
    public void NewKey()
    {
        lock (gate)
        {
            refused = null;
            refusedLast = null;
            lastMinute.Clear();
            today = 0;
        }

        Take();
    }

    private static DateTimeOffset NextDay(DateTimeOffset now) => new(now.UtcDateTime.Date.AddDays(1), TimeSpan.Zero);
}
