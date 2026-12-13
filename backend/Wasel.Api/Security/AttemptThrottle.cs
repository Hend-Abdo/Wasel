using System.Collections.Concurrent;

namespace Wasel.Api.Security;

/// <summary>
/// A small in-memory throttle for authentication attempts, keyed by account or by address.
/// It exists because the database lockout only knows about one account at a time: this one also
/// stops a single caller trying many different accounts. State lives in the process, so a restart
/// clears it; that is acceptable for a single-instance deployment and is noted in the README.
/// </summary>
public static class AttemptThrottle
{
    private sealed class Entry
    {
        public int Count;
        public DateTime WindowStart;
        public DateTime? LockedUntil;
    }

    private static readonly ConcurrentDictionary<string, Entry> State = new(StringComparer.OrdinalIgnoreCase);

    public static bool IsLocked(string key, out TimeSpan retryAfter)
    {
        retryAfter = TimeSpan.Zero;
        if (!State.TryGetValue(key, out var entry) || entry.LockedUntil is null) return false;
        var remaining = entry.LockedUntil.Value - DateTime.UtcNow;
        if (remaining <= TimeSpan.Zero)
        {
            State.TryRemove(key, out _);
            return false;
        }
        retryAfter = remaining;
        return true;
    }

    /// <summary>Counts one failed attempt and reports whether this attempt tripped the lock.</summary>
    public static bool RegisterFailure(string key, int limit, TimeSpan window, TimeSpan lockout)
    {
        var entry = State.GetOrAdd(key, _ => new Entry { WindowStart = DateTime.UtcNow });
        lock (entry)
        {
            if (DateTime.UtcNow - entry.WindowStart > window)
            {
                entry.Count = 0;
                entry.WindowStart = DateTime.UtcNow;
            }
            entry.Count++;
            if (entry.Count < limit) return false;
            entry.LockedUntil = DateTime.UtcNow.Add(lockout);
            entry.Count = 0;
            entry.WindowStart = DateTime.UtcNow;
            return true;
        }
    }

    public static void Clear(string key) => State.TryRemove(key, out _);
}
