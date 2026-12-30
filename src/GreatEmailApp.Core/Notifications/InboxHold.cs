// FILE: src/GreatEmailApp.Core/Notifications/InboxHold.cs
// Created: 2026-12-30 | Revised: 2026-12-30 | Rev: 1
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Keeps new Inbox mail out of the lists while the rules or the spam filter are
// about to move it (FIX-2026-12-30-008, -010). Each of the two has its own.

using System.Collections.Concurrent;
using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Notifications;

internal sealed class InboxHold
{
    /// <summary>Longest a message is held back when its check never runs (server down).</summary>
    internal static readonly TimeSpan Limit = TimeSpan.FromMinutes(2);

    // Highest Inbox uid already checked, per account. Uids only go up.
    private readonly ConcurrentDictionary<string, uint> _checked = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _heldSince = new();
    private readonly ConcurrentDictionary<string, byte> _moved = new();

    private static string KeyOf(string accountId, string folderPath, string id) =>
        $"{accountId}|{folderPath.ToUpperInvariant()}|{id}";

    private static bool IsInbox(string path) => string.Equals(path, "INBOX", StringComparison.OrdinalIgnoreCase);

    /// <summary>This one really left the folder: never list it there again.</summary>
    public void Moved(string accountId, string folderPath, string id) =>
        _moved.TryAdd(KeyOf(accountId, folderPath, id), 0);

    /// <summary>The check has run on this poll. Whatever it left in the Inbox may be shown.</summary>
    public void Checked(MessagesPolledEvent ev)
    {
        if (!IsInbox(ev.FolderPath)) return;
        foreach (var m in ev.Messages) _heldSince.TryRemove(KeyOf(ev.Account.Id, ev.FolderPath, m.Id), out _);
        _checked.AddOrUpdate(ev.Account.Id, ev.TopUid, (_, was) => Math.Max(was, ev.TopUid));
    }

    /// <summary>The messages a list may show. <paramref name="willLeave"/>: would the check move this one?</summary>
    public List<Message> Ready(IEnumerable<Message> messages, Func<Message, bool> willLeave, DateTimeOffset now) =>
        messages.Where(m =>
        {
            var key = KeyOf(m.AccountId, m.FolderId, m.Id);
            if (_moved.ContainsKey(key)) return false;
            if (!IsInbox(m.FolderId) || !uint.TryParse(m.Id, out var uid)) return true;
            if (_checked.TryGetValue(m.AccountId, out var done) && uid <= done) return true;
            return !willLeave(m) || now - _heldSince.GetOrAdd(key, now) >= Limit;
        }).ToList();
}
