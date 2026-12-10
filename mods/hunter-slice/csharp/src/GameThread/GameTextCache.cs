using System;
using System.Collections.Concurrent;
using System.Threading;

namespace HunterSlice;

static class GameTextCache
{
    static int s_version;

    // changes whenever any text resolves, so views can refresh rows they built from fallbacks
    public static int Version => Volatile.Read(ref s_version);

    public static void Changed() => Interlocked.Increment(ref s_version);
}

// texts only the game thread can look up: asked for from any thread, resolved a few per frame on the game thread.
// resolve returns null while the text is not available yet, it is retried until attempts run out
sealed class GameTextCache<TKey>(Func<TKey, string> resolve, int perFrame, int attempts = 1, double retrySeconds = 0) where TKey : notnull
{
    readonly ConcurrentDictionary<TKey, string> _texts = new();
    readonly ConcurrentDictionary<TKey, (int Attempts, double Next)> _pending = new();

    public bool HasPending => !_pending.IsEmpty;

    // null until resolved, and when the game has no text for the key
    public string Get(TKey key)
    {
        if (_texts.TryGetValue(key, out string text)) return text.Length > 0 ? text : null;
        _pending.TryAdd(key, (0, 0));
        return null;
    }

    public void Resolve(double now)
    {
        if (_pending.IsEmpty) return;
        int budget = perFrame;
        foreach (var (key, state) in _pending)
        {
            if (state.Next > now) continue;
            if (budget-- <= 0) break;
            string text = resolve(key);
            if (text != null || state.Attempts + 1 >= attempts)
            {
                _texts[key] = text ?? "";
                _pending.TryRemove(key, out _);
                GameTextCache.Changed();
            }
            else _pending[key] = (state.Attempts + 1, now + retrySeconds);
        }
    }
}
