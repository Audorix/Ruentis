using System.Collections.Concurrent;

namespace Audorix.Ruentis.PushGateway;

/// <summary>Counts in fixed windows of time, in memory: a restart starts them again. There is one gateway, so nothing is shared.</summary>
internal sealed class GatewayLimiter(TimeProvider time)
{
    private readonly ConcurrentDictionary<string, Window> _windows = new(StringComparer.Ordinal);
    private long _nextCleaning;

    /// <summary>Takes all of <paramref name="amount"/> or nothing.</summary>
    public bool TryTake(string key, int amount, int limit, TimeSpan length)
    {
        var now = time.GetUtcNow().Ticks;
        Clean(now);
        while (true)
        {
            var window = _windows.GetOrAdd(key, _ => new Window(now + length.Ticks));
            lock (window)
            {
                if (window.EndsAt <= now)
                {
                    // Over: whoever sees it first takes it away, so that the next round starts a new one.
                    _windows.TryRemove(new KeyValuePair<string, Window>(key, window));
                    continue;
                }

                if (window.Taken + amount > limit)
                {
                    return false;
                }

                window.Taken += amount;
                return true;
            }
        }
    }

    private void Clean(long now)
    {
        var due = Interlocked.Read(ref _nextCleaning);
        if (now < due || Interlocked.CompareExchange(ref _nextCleaning, now + TimeSpan.TicksPerMinute, due) != due)
        {
            return;
        }

        foreach (var entry in _windows)
        {
            if (entry.Value.EndsAt <= now)
            {
                _windows.TryRemove(entry);
            }
        }
    }

    private sealed class Window(long endsAt)
    {
        public long EndsAt { get; } = endsAt;

        public int Taken { get; set; }
    }
}
