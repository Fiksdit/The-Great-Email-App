// FILE: src/GreatEmailApp.Core/Services/MailRowCache.cs
// Created: 2026-12-31 | Revised: 2026-12-31 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rows (envelope, preview, attachment names) already downloaded, per folder.
// These never change on the server, so ImapService asks for each one once and
// re-reads only ids and flags after that. Gmail slows an account down when the
// same previews are fetched over and over (FIX-2026-12-31-003). Memory only.

using System.Collections.Concurrent;

namespace GreatEmailApp.Core.Services;

internal sealed class MailRowCache<TRow> where TRow : class
{
    /// <summary>Most rows kept per folder (§14): twice the longest list, the 2,000 unread.</summary>
    internal const int PerFolderLimit = 4000;

    private sealed class FolderRows
    {
        public uint Validity;
        public Dictionary<uint, TRow> Rows = new();
    }

    private readonly ConcurrentDictionary<string, FolderRows> _folders = new();

    private FolderRows For(string accountId, string folderPath) =>
        _folders.GetOrAdd(accountId + "|" + folderPath, _ => new FolderRows());

    /// <summary>The rows already here. Empty when the server has renumbered the folder
    /// (<paramref name="validity"/>, the IMAP UIDVALIDITY, changed): old uids then mean other mail.</summary>
    public Dictionary<uint, TRow> Get(string accountId, string folderPath, uint validity, IEnumerable<uint> uids)
    {
        var f = For(accountId, folderPath);
        lock (f)
        {
            var found = new Dictionary<uint, TRow>();
            if (f.Validity != validity) return found;
            foreach (var uid in uids)
                if (f.Rows.TryGetValue(uid, out var row)) found[uid] = row;
            return found;
        }
    }

    public void Add(string accountId, string folderPath, uint validity, IEnumerable<KeyValuePair<uint, TRow>> rows)
    {
        var f = For(accountId, folderPath);
        lock (f)
        {
            if (f.Validity != validity) { f.Rows.Clear(); f.Validity = validity; }
            foreach (var (uid, row) in rows) f.Rows[uid] = row;
            if (f.Rows.Count > PerFolderLimit)
                f.Rows = f.Rows.OrderByDescending(r => r.Key).Take(PerFolderLimit).ToDictionary(r => r.Key, r => r.Value);
        }
    }
}
