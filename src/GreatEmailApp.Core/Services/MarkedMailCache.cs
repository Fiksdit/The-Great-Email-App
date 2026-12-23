// FILE: src/GreatEmailApp.Core/Services/MarkedMailCache.cs
// Created: 2026-11-27 | Revised: 2026-12-23 | Rev: 3
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 3: Unread too; one account or all (Get / Count); saves off the UI thread.
//
// Last known Unread / Flagged / Priority messages per account, so the sidebar's
// all-folders views open instantly instead of waiting 10–15 s for an IMAP
// search of every folder. Kept in memory and in marked-mail.json (local-only,
// never synced). The server stays the source of truth: RefreshAsync re-runs
// the full search in the background (startup, after rules mark mail, on a
// timer) and replaces an account's list; local actions (flag, unflag, move,
// delete) patch it immediately in between.

using System.Text.Json;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Storage;

namespace GreatEmailApp.Core.Services;

public sealed class MarkedMailCache
{
    private readonly IImapService _imap;
    private readonly IAccountStore _accounts;
    private readonly ICredentialStore _creds;
    private readonly object _lock = new();
    private readonly SemaphoreSlim _refreshGate = new(1, 1);

    // key: accountId|mark → messages (bodies stripped)
    private Dictionary<string, List<Message>> _lists = new();
    // key: accountId|mark → error from that account's last refresh ("" = ok)
    private readonly Dictionary<string, string> _errors = new();
    // Local edits, replayed over a refresh that started before them so a
    // search already in flight can't undo a flag the user just set.
    private readonly List<(DateTimeOffset At, Message Msg, MailMark? Mark, bool On)> _edits = new();

    /// <summary>Raised (any thread) after a background refresh changed a list.</summary>
    public event EventHandler<MailMark>? Refreshed;

    /// <summary>Raised (any thread) when any list may have changed: a refresh or a local edit.</summary>
    public event EventHandler? Changed;

    private readonly string _path;

    public DateTimeOffset? LastRefreshed { get; private set; }

    public MarkedMailCache(IImapService imap, IAccountStore accounts, ICredentialStore creds, string? path = null)
    {
        _path = path ?? AppPaths.MarkedMailJson;
        _imap = imap;
        _accounts = accounts;
        _creds = creds;
        Load();
    }

    private static string Key(string accountId, MailMark mark) => accountId + "|" + mark;

    /// <summary>True once this mark has a stored list for the account (null = for any account).</summary>
    public bool HasData(MailMark mark, string? accountId = null)
    {
        lock (_lock) return _lists.Keys.Any(k => InScope(k, mark, accountId));
    }

    /// <summary>Most messages kept per account (§14). Marks are short lists; unread piles up.</summary>
    private static int LimitFor(MailMark mark) => mark == MailMark.Unread ? 2000 : 500;

    private static bool InScope(string key, MailMark mark, string? accountId) => accountId is null
        ? key.EndsWith("|" + mark, StringComparison.Ordinal)
        : key == Key(accountId, mark);

    /// <summary>How many messages carry this mark, in one account or (null) all of them.</summary>
    public int Count(MailMark mark, string? accountId = null)
    {
        lock (_lock) return _lists.Where(kv => InScope(kv.Key, mark, accountId)).Sum(kv => kv.Value.Count);
    }

    /// <summary>Cached messages with this mark, in one account or (null) all, newest first (copies).</summary>
    public List<Message> Get(MailMark mark, string? accountId = null)
    {
        lock (_lock)
            return _lists.Where(kv => InScope(kv.Key, mark, accountId))
                .SelectMany(kv => kv.Value)
                .OrderByDescending(m => m.SentAt ?? DateTimeOffset.MinValue)
                .Select(Clone)
                .ToList();
    }

    /// <summary>Problems from the last refresh, e.g. an account that couldn't be searched.</summary>
    public string Problems(MailMark mark, string? accountId = null)
    {
        lock (_lock)
            return string.Join(" ", _errors.Where(kv => InScope(kv.Key, mark, accountId)
                && kv.Value.Length > 0).Select(kv => kv.Value));
    }

    /// <summary>
    /// Re-run the server search for one mark across all accounts with a saved
    /// password, replace the cached lists, save, and raise <see cref="Refreshed"/>.
    /// One refresh at a time; a call that arrives during one waits for it and
    /// then runs (so its result is never older than the request).
    /// </summary>
    public async Task RefreshAsync(MailMark mark, CancellationToken ct = default)
    {
        await _refreshGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var started = DateTimeOffset.UtcNow;
            string summary;
            var accounts = _accounts.LoadAll();
            var work = accounts.Select(async a =>
            {
                var c = _creds.Read(a.Id);
                if (c is null) return (a, (Result<List<Message>>?)null);
                return (a, (Result<List<Message>>?)await _imap.SearchMarkedAsync(a, c.Value.Password, mark, LimitFor(mark), ct)
                    .ConfigureAwait(false));
            });
            var results = await Task.WhenAll(work).ConfigureAwait(false);

            lock (_lock)
            {
                foreach (var (a, res) in results)
                {
                    var k = Key(a.Id, mark);
                    switch (res)
                    {
                        case null:
                            _errors[k] = $"No saved password on this PC for {a.EmailAddress}.";
                            break;
                        case Result<List<Message>>.Ok ok:
                            _lists[k] = ok.Value.Select(Strip).ToList();
                            _errors[k] = "";
                            break;
                        case Result<List<Message>>.Fail f:
                            // Keep the last good list; just report the problem.
                            _errors[k] = $"{a.EmailAddress} couldn't be searched ({f.Error}).";
                            break;
                    }
                }
                // Drop lists for accounts that no longer exist.
                var ids = accounts.Select(a => a.Id).ToHashSet();
                foreach (var k in _lists.Keys.Where(k => !ids.Contains(k.Split('|')[0])).ToList())
                    _lists.Remove(k);
                // Re-apply edits made since this search started; forget older ones.
                _edits.RemoveAll(e => e.At < started.AddMinutes(-5));
                // (10 s margin: the server write for an edit may still have been
                // in flight when the search began.)
                foreach (var e in _edits.Where(e => e.At >= started.AddSeconds(-10)))
                    ApplyUnlocked(e.Msg, e.Mark, e.On);
                LastRefreshed = DateTimeOffset.UtcNow;
                summary = string.Join(", ", accounts.Select(x => $"{x.EmailAddress} {(_lists.TryGetValue(Key(x.Id, mark), out var n) ? n.Count : 0)}"));
            }
            ActivityLog.Write("MARKS", $"{mark}: {summary} in {(DateTimeOffset.UtcNow - started).TotalSeconds:0.0} s");
            Save();
        }
        finally { _refreshGate.Release(); }
        Refreshed?.Invoke(this, mark);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public Task RefreshAllAsync(CancellationToken ct = default) =>
        Task.WhenAll(RefreshAsync(MailMark.Priority, ct), RefreshAsync(MailMark.Flagged, ct), RefreshAsync(MailMark.Unread, ct));

    private Timer? _debounce;
    private Timer? _periodic;

    /// <summary>
    /// Refresh the given lists (none named = all) after <paramref name="delay"/>. Calls
    /// inside that window collapse into one refresh (a burst of rule hits = one search).
    /// </summary>
    public void ScheduleRefresh(TimeSpan delay, params MailMark[] marks)
    {
        lock (_lock)
        {
            _due.UnionWith(marks.Length > 0 ? marks : Enum.GetValues<MailMark>());
            _debounce?.Dispose();
            _debounce = new Timer(_ => _ = RefreshDueAsync(), null, delay, Timeout.InfiniteTimeSpan);
        }
    }

    private readonly HashSet<MailMark> _due = new();

    private async Task RefreshDueAsync()
    {
        List<MailMark> due;
        lock (_lock) { due = _due.ToList(); _due.Clear(); }
        try { foreach (var mark in due) await RefreshAsync(mark).ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"[MarkedMailCache.Refresh] {ex.Message}"); }
    }

    /// <summary>Startup refresh after <paramref name="firstDelay"/>, then every <paramref name="every"/>.
    /// Catches marks changed elsewhere (Outlook, webmail, the other PC).</summary>
    public void StartBackgroundRefresh(TimeSpan firstDelay, TimeSpan every)
    {
        lock (_lock)
        {
            _periodic?.Dispose();
            _periodic = new Timer(_ => _ = RefreshAllSafeAsync(), null, firstDelay, every);
        }
    }

    private async Task RefreshAllSafeAsync()
    {
        try { await RefreshAllAsync().ConfigureAwait(false); }
        catch (Exception ex) { Console.Error.WriteLine($"[MarkedMailCache.Refresh] {ex.Message}"); }
    }

    /// <summary>A message was (un)marked here — patch the list now.</summary>
    public void SetMarked(Message m, MailMark mark, bool on)
    {
        if (mark == MailMark.Unread && MailMarks.HiddenFromUnread(m.FolderId)) on = false;
        lock (_lock)
        {
            _edits.Add((DateTimeOffset.UtcNow, Strip(m), mark, on));
            ApplyUnlocked(m, mark, on);
        }
        SaveSoon();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A whole folder was marked read: its messages leave the unread list.</summary>
    public void FolderRead(string accountId, string folderPath)
    {
        lock (_lock)
            if (_lists.TryGetValue(Key(accountId, MailMark.Unread), out var l)) l.RemoveAll(x => x.FolderId == folderPath);
        SaveSoon();
        Changed?.Invoke(this, EventArgs.Empty);
        ScheduleRefresh(TimeSpan.FromSeconds(5), MailMark.Unread);
    }

    /// <summary>A message left its folder (moved, deleted) — drop it from every list.</summary>
    public void Remove(Message m)
    {
        lock (_lock)
        {
            _edits.Add((DateTimeOffset.UtcNow, Strip(m), null, false));
            ApplyUnlocked(m, null, false);
        }
        SaveSoon();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    // mark null = message gone from its folder: remove from every list.
    private void ApplyUnlocked(Message m, MailMark? mark, bool on)
    {
        if (mark is not { } mk)
        {
            foreach (var list in _lists.Values) list.RemoveAll(x => Same(x, m));
            return;
        }
        // The other lists hold their own copy of this message; keep its icons right.
        foreach (var x in _lists.Values.SelectMany(v => v).Where(x => Same(x, m)))
        {
            if (mk == MailMark.Flagged) x.Flagged = on;
            else if (mk == MailMark.Priority) x.Priority = on;
            else x.Unread = on;
        }
        // No list yet (never searched): one started here would pass for the whole answer.
        if (!_lists.TryGetValue(Key(m.AccountId, mk), out var l)) return;
        l.RemoveAll(x => Same(x, m));
        if (on) l.Add(Strip(m));
    }

    private static bool Same(Message a, Message b) =>
        a.AccountId == b.AccountId && a.FolderId == b.FolderId && a.Id == b.Id;

    // Bodies aren't needed for the list and would bloat the file.
    private static Message Strip(Message m)
    {
        var c = Clone(m);
        c.BodyHtml = "";
        c.BodyPlain = "";
        return c;
    }

    private static Message Clone(Message m) => new()
    {
        Id = m.Id, AccountId = m.AccountId, FolderId = m.FolderId, Group = m.Group,
        Sender = m.Sender, SenderEmail = m.SenderEmail, Avatar = m.Avatar, Color = m.Color,
        Subject = m.Subject, Preview = m.Preview, Time = m.Time, FullTime = m.FullTime,
        SentAt = m.SentAt, Unread = m.Unread, Flagged = m.Flagged, Priority = m.Priority,
        Important = m.Important, To = m.To, Cc = m.Cc, ToNames = m.ToNames,
        Attachments = m.Attachments.ToList(),
        BodyHtml = m.BodyHtml, BodyPlain = m.BodyPlain,
    };

    // --------------------------------------------------------------------- //
    // Persistence
    // --------------------------------------------------------------------- //

    private void Load()
    {
        try
        {
            if (!File.Exists(_path)) return;
            var data = JsonSerializer.Deserialize<Dictionary<string, List<Message>>>(
                File.ReadAllText(_path));
            if (data is not null) lock (_lock) _lists = data;
        }
        catch (Exception ex)
        {
            // Corrupt cache → start empty; the background refresh rebuilds it.
            Console.Error.WriteLine($"[MarkedMailCache.Load] {ex.Message}");
        }
    }

    private Timer? _saveTimer;

    /// <summary>Save shortly, off the caller's thread: a click must not wait for the
    /// file, and a run of edits needs one write.</summary>
    private void SaveSoon()
    {
        lock (_lock)
        {
            _saveTimer?.Dispose();
            _saveTimer = new Timer(_ => Save(), null, TimeSpan.FromSeconds(1), Timeout.InfiniteTimeSpan);
        }
    }

    private readonly object _saveLock = new();

    private void Save()
    {
        lock (_saveLock)
        try
        {
            string json;
            lock (_lock) json = JsonSerializer.Serialize(_lists);
            AppPaths.EnsureRoot();
            var tmp = _path + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _path, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[MarkedMailCache.Save] {ex.Message}");
        }
    }
}
