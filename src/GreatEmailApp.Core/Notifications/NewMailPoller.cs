// FILE: src/GreatEmailApp.Core/Notifications/NewMailPoller.cs
// Created: 2026-04-30 | Revised: 2026-12-31 | Rev: 5
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 5: new = a higher UID than any seen; old Inbox mail no longer counts as new on every poll. Accounts
//        are checked side by side, so a slow one doesn't hold up the rest (FIX-2026-12-31-003).
// Rev 4: each poll written to ActivityLog (duration, new UIDs, skips, failures).
//
// Background poller: every Settings.SyncIntervalMinutes, walks each account's
// inbox and diffs the recent UID list against the per-account "last seen"
// snapshot. New UIDs fan out as NewMailEvent for the UI layer to surface.
//
// Polling is ALWAYS on while the app is open (memory: "app open implies
// polling on"). The EnableNewMailNotifications setting gates only the toast
// balloon delivery in TrayNotifier — not the poll itself. Before Rev 2 that
// flag silently gated the whole poll loop, which meant the search index,
// spam filter, rules engine, and mail-list auto-refresh all went dormant
// whenever the user turned off balloons. Decoupled here.
//
// Why polling and not IMAP IDLE: IDLE keeps a connection open per account, is
// touchier across mobile-NAT / sleep / wake transitions, and would belong with
// a proper background sync engine in a future phase. Polling at 5-min cadence
// is good enough for "tell me when something arrives while I'm coding" and
// can be replaced wholesale without touching consumers.
//
// State persistence: notifications-state.json is local-only. Sync intentionally
// excludes it (rulebook §7B sibling — per-PC seen state shouldn't roam).

using System.Collections.Concurrent;
using System.Text.Json;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Storage;

namespace GreatEmailApp.Core.Notifications;

public interface INewMailPoller
{
    /// <summary>Fires once per detected new message, on a background thread.
    /// Subscribers must marshal to the UI thread themselves.</summary>
    event EventHandler<NewMailEvent>? NewMailDetected;

    /// <summary>Fires once per successful poll per account with the full envelope set.
    /// Used by the search indexer (and anyone else) to piggyback off the IMAP fetch.</summary>
    event EventHandler<MessagesPolledEvent>? MessagesPolled;

    void Start();
    void Stop();

    /// <summary>Force a poll right now (e.g. after the user clicks Send/Receive).</summary>
    Task PollOnceAsync(CancellationToken ct = default);
}

public sealed class NewMailPoller : INewMailPoller, IDisposable
{
    // Cap the per-account fetch so a brand-new install doesn't surface 10k
    // messages as "new". The first poll seeds the seen-set; we only notify on
    // UIDs that appear AFTER the seed.
    private const int RecentMessageLimit = 50;

    private readonly AppSettings _settings;
    private readonly IAccountStore _accountStore;
    private readonly ICredentialStore _creds;
    private readonly IImapService _imap;
    private readonly string _statePath;

    private readonly System.Timers.Timer _timer = new() { AutoReset = false };
    private readonly SemaphoreSlim _pollGate = new(1, 1);
    private readonly ConcurrentDictionary<string, HashSet<uint>> _seen = new();
    private bool _stateLoaded;
    private bool _running;

    public event EventHandler<NewMailEvent>? NewMailDetected;
    public event EventHandler<MessagesPolledEvent>? MessagesPolled;

    public NewMailPoller(
        AppSettings settings,
        IAccountStore accountStore,
        ICredentialStore creds,
        IImapService imap,
        string? statePath = null)
    {
        _settings = settings;
        _accountStore = accountStore;
        _creds = creds;
        _imap = imap;
        _statePath = statePath ?? AppPaths.NotificationsStateJson;
        _timer.Elapsed += async (_, _) => await PollOnceAsync().ConfigureAwait(false);
    }

    public void Start()
    {
        _running = true;
        // Kick off an immediate poll, then the elapsed handler reschedules.
        _ = Task.Run(async () => await PollOnceAsync().ConfigureAwait(false));
    }

    public void Stop()
    {
        _running = false;
        _timer.Stop();
    }

    public async Task PollOnceAsync(CancellationToken ct = default)
    {
        if (!await _pollGate.WaitAsync(0, ct).ConfigureAwait(false))
        {
            ActivityLog.Write("POLL", "skipped: previous poll still running");
            return; // already polling
        }
        var cycle = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            EnsureStateLoaded();
            // NOTE: do NOT gate the poll on EnableNewMailNotifications here.
            // That setting controls balloon delivery (TrayNotifier.OnNewMail),
            // not whether we fetch from IMAP. Subscribers like the search
            // indexer, spam filter, rules engine, and UI auto-refresh all
            // depend on this cycle running regardless of the toast toggle.

            var polls = _accountStore.LoadAll().Select(a => PollUnlessBusyAsync(a, ct)).ToList();
            // An account still going after this finishes by itself; the next cycle
            // checks the others without waiting for it.
            await Task.WhenAny(Task.WhenAll(polls), Task.Delay(SlowAccountWait, ct)).ConfigureAwait(false);
            ct.ThrowIfCancellationRequested();
        }
        catch (Exception ex)
        {
            // Polling is best-effort. Don't let a transient network glitch take
            // down the timer loop.
            Console.Error.WriteLine($"[NewMailPoller] {ex.Message}");
            ActivityLog.Write("POLL", $"cycle error: {ex.Message}");
        }
        finally
        {
            ActivityLog.Write("POLL", $"cycle done in {cycle.ElapsedMilliseconds} ms; next in {Math.Max(1, _settings.SyncIntervalMinutes)} min");
            _pollGate.Release();
            Reschedule();
        }
    }

    /// <summary>How long a cycle waits for its slowest account.</summary>
    internal TimeSpan SlowAccountWait { get; set; } = TimeSpan.FromSeconds(15);

    private readonly ConcurrentDictionary<string, byte> _busy = new();

    // One account's result is handed out at a time: subscribers and the seen-sets
    // never see two at once.
    private readonly object _resultLock = new();

    private async Task PollUnlessBusyAsync(Account account, CancellationToken ct)
    {
        if (!_busy.TryAdd(account.Id, 0))
        {
            ActivityLog.Write("POLL", $"{account.EmailAddress}: still busy with the last check, skipped");
            return;
        }
        try { await PollOneAsync(account, ct).ConfigureAwait(false); }
        catch (Exception ex) { ActivityLog.Write("POLL", $"{account.EmailAddress}: error: {ex.Message}"); }
        finally { _busy.TryRemove(account.Id, out _); }
    }

    private async Task PollOneAsync(Account account, CancellationToken ct)
    {
        var creds = _creds.Read(account.Id);
        if (creds is null) { ActivityLog.Write("POLL", $"{account.EmailAddress}: no password on this PC, skipped"); return; }

        var inboxPath = "INBOX"; // MailKit: case-insensitive but uppercase is canonical
        var sw = System.Diagnostics.Stopwatch.StartNew();
        var result = await _imap.ListMessagesAsync(account, creds.Value.Password,
            inboxPath, RecentMessageLimit, ct).ConfigureAwait(false);
        if (result is not Result<List<Message>>.Ok ok)
        {
            ActivityLog.Write("POLL", $"{account.EmailAddress} {inboxPath}: failed after {sw.ElapsedMilliseconds} ms: {result.AsError}");
            return;
        }

        lock (_resultLock)
        {
            HandOut(account, inboxPath, ok.Value, sw.ElapsedMilliseconds);
            SaveState();
        }
    }

    private void HandOut(Account account, string inboxPath, List<Message> messages, long elapsedMs)
    {
        var seenSet = _seen.GetOrAdd(account.Id, _ => new HashSet<uint>());
        var uids = messages.Select(m => uint.TryParse(m.Id, out var u) ? u : 0u).Where(u => u > 0).ToList();
        // Nothing familiar and everything lower: the server renumbered the Inbox. Start over.
        if (uids.Count > 0 && seenSet.Count > 0 && uids.Max() < seenSet.Max() && !uids.Any(seenSet.Contains))
            seenSet.Clear();
        var firstSeed = seenSet.Count == 0;

        // A UID above every one seen before = a genuinely new arrival (servers only
        // count up). NOTE: "not in the seen-set" isn't enough. The set is trimmed to
        // 500, so old mail still in the Inbox drops out of it and looked new on every
        // poll. Computed BEFORE the seen-set is updated below. Null on the first-ever
        // poll for an account (no baseline), so "incoming only" rules don't treat the
        // whole existing inbox as new.
        var top = firstSeed ? 0u : seenSet.Max();
        IReadOnlySet<uint>? newUids = firstSeed ? null : uids.Where(u => u > top).ToHashSet();

        ActivityLog.Write("POLL", $"{account.EmailAddress} {inboxPath}: {messages.Count} msgs in {elapsedMs} ms, " +
            (newUids is null ? "first poll (baseline)" : newUids.Count == 0 ? "nothing new" : $"{newUids.Count} new: uid {string.Join(",", newUids)}"));

        // Hand the full envelope set to anyone listening (search indexer, etc.)
        // before we start filtering for notifications.
        try { MessagesPolled?.Invoke(this, new MessagesPolledEvent(account, inboxPath, messages, newUids)); }
        catch { /* listener errors must not break polling */ }

        foreach (var msg in messages)
        {
            if (!uint.TryParse(msg.Id, out var uid)) continue;
            seenSet.Add(uid);

            // First-ever poll for this account just seeds the set — don't blast
            // the user with 50 "new" notifications for what's just history.
            if (newUids is null || !newUids.Contains(uid)) continue;

            // Skip messages flagged as already read on the server — those aren't
            // really new to the user, just new to this PC.
            if (!msg.Unread) continue;

            NewMailDetected?.Invoke(this, new NewMailEvent(account, msg));
        }

        // Trim seen-set so it doesn't grow forever. Keep the most recent ~500 UIDs.
        if (seenSet.Count > 500)
        {
            var trimmed = seenSet.OrderByDescending(u => u).Take(500).ToHashSet();
            _seen[account.Id] = trimmed;
        }
    }

    private void Reschedule()
    {
        if (!_running) return;
        var minutes = Math.Max(1, _settings.SyncIntervalMinutes);
        _timer.Interval = TimeSpan.FromMinutes(minutes).TotalMilliseconds;
        _timer.Start();
    }

    // ----- Persistence ---------------------------------------------------- //

    private void EnsureStateLoaded()
    {
        if (_stateLoaded) return;
        _stateLoaded = true;
        try
        {
            if (!File.Exists(_statePath)) return;
            var json = File.ReadAllText(_statePath);
            var dict = JsonSerializer.Deserialize<Dictionary<string, List<uint>>>(json);
            if (dict is null) return;
            foreach (var kv in dict)
                _seen[kv.Key] = new HashSet<uint>(kv.Value);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[NewMailPoller.LoadState] {ex.Message}");
        }
    }

    private void SaveState()
    {
        try
        {
            AppPaths.EnsureRoot();
            var dict = _seen.ToDictionary(kv => kv.Key, kv => kv.Value.ToList());
            var json = JsonSerializer.Serialize(dict);
            var tmp = _statePath + ".tmp";
            File.WriteAllText(tmp, json);
            File.Move(tmp, _statePath, overwrite: true);
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[NewMailPoller.SaveState] {ex.Message}");
        }
    }

    public void Dispose()
    {
        Stop();
        _timer.Dispose();
        _pollGate.Dispose();
    }
}
