// FILE: src/GreatEmailApp.Core/Services/KeptConnections.cs
// Created: 2026-12-31 | Revised: 2026-12-31 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// One signed-in connection per account, kept between uses (P1-17). Whoever takes it
// has it alone; anyone else meanwhile opens their own. Closed after sitting unused.

namespace GreatEmailApp.Core.Services;

public sealed class KeptConnections<T> where T : class, IDisposable
{
    private readonly TimeSpan _idleLimit;
    private readonly object _lock = new();
    private readonly Dictionary<string, (T Connection, DateTime Since)> _idle = new();

    public KeptConnections(TimeSpan idleLimit) => _idleLimit = idleLimit;

    /// <summary>The account's idle connection, now the caller's to keep or dispose; null = none.</summary>
    public T? Take(string key)
    {
        T old;
        lock (_lock)
        {
            if (!_idle.Remove(key, out var kept)) return null;
            // By the clock on the wall: a PC that slept wakes up with dead connections.
            if (DateTime.UtcNow - kept.Since < _idleLimit) return kept.Connection;
            old = kept.Connection;
        }
        old.Dispose();
        return null;
    }

    /// <summary>Hands a working connection back. If one is already waiting, this one is closed.</summary>
    public void Keep(string key, T connection)
    {
        bool kept;
        lock (_lock) kept = _idle.TryAdd(key, (connection, DateTime.UtcNow));
        if (kept) _ = CloseWhenUnusedAsync(key, connection);
        else connection.Dispose();
    }

    private async Task CloseWhenUnusedAsync(string key, T connection)
    {
        await Task.Delay(_idleLimit).ConfigureAwait(false);
        lock (_lock)
        {
            // Taken, or taken and handed back since: a later timer covers it.
            if (!_idle.TryGetValue(key, out var kept) || !ReferenceEquals(kept.Connection, connection)
                || DateTime.UtcNow - kept.Since < _idleLimit - TimeSpan.FromMilliseconds(50)) return;
            _idle.Remove(key);
        }
        connection.Dispose();
    }
}
