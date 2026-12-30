// FILE: src/GreatEmailApp.Core/Rules/RulesEngine.cs
// Created: 2026-05-01 | Revised: 2026-12-30 | Rev: 14
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 14: ReadyToShow keeps mail a rule will file out of the Inbox list (FIX-2026-12-30-008).
// Rev 13: ApplyAsync reports MovedIds (FIX-2026-12-30-003).
// Rev 12: public Matches(rule, message) for the quick-rule pop-up (P2-1i).
// Rev 10: every rule action and spam sweep written to ActivityLog.
// Rev 11: MailMoved after a run that filed mail (sidebar unread counts).
// Rev 9: "Delete permanently" goes to Trash while RuleActionItem.PermanentDeletePaused.
//
// Manual mail-rules engine. v1 — conditions on From/To/Subject/Body, actions
// MoveToFolder/MarkRead/Flag/Delete. Plays the rules in declaration order;
// StopOnMatch lets a rule short-circuit further evaluation per-message.
//
// Hookup: subscribes to NewMailPoller.MessagesPolled. The poller already does
// the IMAP fetch; we piggy-back on its message set so rules apply with no
// additional network round-trip per cycle. The "Run rules now" UI button
// calls ApplyAsync directly with whatever the user wants reprocessed.
// After each poll: PollProcessed hands the unmatched mail to the spam filter
// (P2-1e), and every 30 min per account the Spam-category rules sweep the
// spam folders (P2-1d).

using System.Collections.Concurrent;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Rules;

public sealed class RulesEngine : IRulesEngine
{
    private readonly IRulesStore _rules;
    private readonly IAccountStore _accounts;
    private readonly ICredentialStore _creds;
    private readonly IImapService _imap;
    private readonly INewMailPoller _poller;
    private bool _running;

    /// <summary>
    /// A "Mark priority" rule just marked a NEWLY ARRIVED message (never the
    /// re-scanned backlog or a manual run). The tray shows its own alert for
    /// these. Raised on a worker thread.
    /// </summary>
    public event EventHandler<PriorityMailEvent>? PriorityMailArrived;

    /// <summary>Raised after a run in which any Flag / Mark priority action succeeded.</summary>
    public event EventHandler? MarksApplied;

    /// <inheritdoc/>
    public event EventHandler<MailMovedEvent>? MailMoved;

    /// <inheritdoc/>
    public event EventHandler<MessagesPolledEvent>? PollProcessed;

    private void RaisePriority(Account account, Message msg, MailRule rule)
    {
        try { PriorityMailArrived?.Invoke(this, new PriorityMailEvent(account, msg, rule.Name)); }
        catch { /* a UI handler must never break rule processing */ }
    }

    public RulesEngine(
        IRulesStore rules,
        IAccountStore accounts,
        ICredentialStore creds,
        IImapService imap,
        INewMailPoller poller)
    {
        _rules = rules;
        _accounts = accounts;
        _creds = creds;
        _imap = imap;
        _poller = poller;
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        _poller.MessagesPolled += OnMessagesPolled;
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        _poller.MessagesPolled -= OnMessagesPolled;
    }

    private async void OnMessagesPolled(object? sender, MessagesPolledEvent ev)
    {
        IReadOnlyCollection<string> handled = Array.Empty<string>();
        try
        {
            var r = await ApplyAsync(ev.Account, ev.FolderPath, ev.Messages, newUids: ev.NewUids);
            if (r is Result<RuleApplyResult>.Ok ok) handled = ok.Value.HandledIds;
        }
        catch { /* best-effort; the next poll will try again */ }
        MarkProcessed(ev);

        // P2-1e: the spam filter runs after rules, on what no rule claimed.
        var rest = handled.Count == 0 ? ev.Messages
            : ev.Messages.Where(m => !handled.Contains(m.Id)).ToList();
        try { PollProcessed?.Invoke(this, ev with { Messages = rest }); }
        catch { /* a subscriber must never break rule processing */ }

        // P2-1d: now and then, let the spam rules clean the server's spam folders.
        if (SpamSweepDue(ev.Account.Id))
        {
            try { await SweepSpamFoldersAsync(ev.Account); }
            catch (Exception ex) { Console.Error.WriteLine($"[RulesEngine.SpamSweep] {ex.Message}"); }
        }
    }

    // --------------------------------------------------------------------- //
    // What a mail list may show (FIX-2026-12-30-008)
    // --------------------------------------------------------------------- //

    /// <summary>Longest a message is held back when the rules don't get to it (server down).</summary>
    internal static readonly TimeSpan HoldLimit = TimeSpan.FromMinutes(2);

    // Highest Inbox uid the rules have run on, per account. Uids only go up.
    private readonly ConcurrentDictionary<string, uint> _processed = new();
    private readonly ConcurrentDictionary<string, DateTimeOffset> _heldSince = new();
    private readonly ConcurrentDictionary<string, byte> _moved = new();

    private static string KeyOf(string accountId, string folderPath, string id) =>
        $"{accountId}|{folderPath.ToUpperInvariant()}|{id}";

    private void MarkProcessed(MessagesPolledEvent ev)
    {
        if (!IsInbox(ev.FolderPath)) return;
        foreach (var m in ev.Messages) _heldSince.TryRemove(KeyOf(ev.Account.Id, ev.FolderPath, m.Id), out _);
        var top = ev.Messages.Select(m => uint.TryParse(m.Id, out var u) ? u : 0u).DefaultIfEmpty(0u).Max();
        _processed.AddOrUpdate(ev.Account.Id, top, (_, was) => Math.Max(was, top));
    }

    private static bool IsInbox(string path) => string.Equals(path, "INBOX", StringComparison.OrdinalIgnoreCase);

    /// <inheritdoc/>
    public List<Message> ReadyToShow(IEnumerable<Message> messages)
    {
        List<MailRule>? rules = null;
        var show = new List<Message>();
        foreach (var m in messages)
        {
            var key = KeyOf(m.AccountId, m.FolderId, m.Id);
            if (_moved.ContainsKey(key)) continue;
            if (IsInbox(m.FolderId) && uint.TryParse(m.Id, out var uid)
                && !(_processed.TryGetValue(m.AccountId, out var done) && uid <= done)
                && RemovedBy(rules ??= _rules.LoadAll().ToList(), m) is not null
                && Now() - _heldSince.GetOrAdd(key, _ => Now()) < HoldLimit) continue;
            show.Add(m);
        }
        return show;
    }

    /// <inheritdoc/>
    public string? FilesInto(Message message) =>
        RemovedBy(_rules.LoadAll(), message) is { Type: RuleAction.MoveToFolder } a ? a.Value?.Trim() : null;

    /// <summary>The action that takes this message out of its folder, walking the rules as ApplyAsync does.</summary>
    private static RuleActionItem? RemovedBy(IEnumerable<MailRule> rules, Message m)
    {
        foreach (var rule in rules)
        {
            if (!rule.IsEnabled || (!string.IsNullOrEmpty(rule.AccountId) && rule.AccountId != m.AccountId)) continue;
            if (!Evaluate(rule, m)) continue;
            var away = rule.Actions.FirstOrDefault(a => a.Type == RuleAction.Delete
                || (a.Type == RuleAction.MoveToFolder && !string.IsNullOrWhiteSpace(a.Value)
                    && !string.Equals(a.Value.Trim(), m.FolderId, StringComparison.OrdinalIgnoreCase)));
            if (away is not null) return away;
            if (rule.StopOnMatch) return null;
        }
        return null;
    }

    // --------------------------------------------------------------------- //
    // Spam-folder sweep (P2-1d)
    // --------------------------------------------------------------------- //

    /// <summary>How often each account's spam folders are swept (first poll after start, then this).</summary>
    public static readonly TimeSpan SpamSweepInterval = TimeSpan.FromMinutes(30);

    /// <summary>Newest messages read per spam folder per sweep (§14 limit).</summary>
    public const int SpamSweepLimit = 200;

    // Test seam for the sweep interval.
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    private readonly Dictionary<string, DateTimeOffset> _lastSweep = new();

    private bool SpamSweepDue(string accountId)
    {
        lock (_lastSweep)
        {
            var now = Now();
            if (_lastSweep.TryGetValue(accountId, out var last) && now - last < SpamSweepInterval) return false;
            _lastSweep[accountId] = now; // claim it, so overlapping polls don't sweep twice
            return true;
        }
    }

    /// <summary>
    /// Run the Spam-category rules (e.g. "Delete junk domain extensions") over
    /// the newest <see cref="SpamSweepLimit"/> messages of each spam folder —
    /// the server's own (InMotion "spam", "All Spam/…") and this app's TGEA —
    /// which rules otherwise never see, since polling reads only the Inbox.
    /// A spam folder that only holds other spam folders ("All Spam") is a
    /// container and is skipped, like the learning filter does. "New incoming
    /// mail only" rules don't run here.
    /// </summary>
    public async Task<Result<RuleApplyResult>> SweepSpamFoldersAsync(Account account, CancellationToken ct = default)
    {
        static bool IsSpamRule(MailRule r) =>
            string.Equals(r.EffectiveCategory, MailRule.SpamCategory, StringComparison.OrdinalIgnoreCase);

        if (!_rules.LoadAll().Any(r => r.IsEnabled && IsSpamRule(r)))
            return Result.Ok(new RuleApplyResult(0, 0, 0, new List<string>()));
        var creds = _creds.Read(account.Id);
        if (creds is null)
            return Result.Fail<RuleApplyResult>($"No password stored for {account.EmailAddress}.");

        var sweepClock = System.Diagnostics.Stopwatch.StartNew();
        var folders = await _imap.ListFoldersAsync(account, creds.Value.Password, ct).ConfigureAwait(false);
        if (folders is not Result<List<Folder>>.Ok fOk)
            return Result.Fail<RuleApplyResult>($"Couldn't list folders for {account.EmailAddress}.");

        int considered = 0, matched = 0, actions = 0;
        var errors = new List<string>();
        var handled = new List<string>();
        foreach (var f in Flatten(fOk.Value).Where(IsSpamFolder))
        {
            ct.ThrowIfCancellationRequested();
            var list = await _imap.ListMessagesAsync(account, creds.Value.Password, f.FullPath, SpamSweepLimit, ct)
                .ConfigureAwait(false);
            if (list is not Result<List<Message>>.Ok mOk) { errors.Add($"Couldn't read {f.FullPath}."); continue; }
            var r = await ApplyAsync(account, f.FullPath, mOk.Value, ct, newUids: null, ruleFilter: IsSpamRule)
                .ConfigureAwait(false);
            if (r is not Result<RuleApplyResult>.Ok ok) continue;
            considered += ok.Value.Considered; matched += ok.Value.Matched; actions += ok.Value.ActionsRun;
            errors.AddRange(ok.Value.Errors);
            handled.AddRange(ok.Value.HandledIds.Select(id => f.FullPath + "|" + id));
        }
        if (matched > 0)
            Console.Error.WriteLine($"[RulesEngine.SpamSweep] {account.EmailAddress}: {matched} of {considered} matched, {actions} action(s).");
        ActivityLog.Write("SWEEP", $"{account.EmailAddress} spam folders: {matched} of {considered} matched, " +
            $"{actions} action(s), {errors.Count} error(s), {sweepClock.ElapsedMilliseconds} ms");
        return Result.Ok(new RuleApplyResult(considered, matched, actions, errors) { HandledIds = handled });
    }

    private static bool IsSpamFolder(Folder f)
    {
        if (string.IsNullOrEmpty(f.FullPath)) return false; // synthetic (Outbox)
        bool spamName = f.FullPath.Contains("spam", StringComparison.OrdinalIgnoreCase)
                     || f.FullPath.Contains("junk", StringComparison.OrdinalIgnoreCase);
        if (f.Special == SpecialFolder.Junk) return true;
        return spamName && f.Children.Count == 0;
    }

    private static IEnumerable<Folder> Flatten(IEnumerable<Folder> folders)
    {
        foreach (var f in folders)
        {
            yield return f;
            foreach (var c in Flatten(f.Children)) yield return c;
        }
    }

    // --------------------------------------------------------------------- //
    // Public surface
    // --------------------------------------------------------------------- //

    public async Task<Result<RuleApplyResult>> ApplyAsync(
        Account account, string folderPath, IEnumerable<Message> messages,
        CancellationToken ct = default, IReadOnlySet<uint>? newUids = null,
        Func<MailRule, bool>? ruleFilter = null)
    {
        var creds = _creds.Read(account.Id);
        if (creds is null)
            return Result.Fail<RuleApplyResult>($"No password stored for {account.EmailAddress}.");

        var rules = _rules.LoadAll()
            .Where(r => r.IsEnabled)
            .Where(r => string.IsNullOrEmpty(r.AccountId) || r.AccountId == account.Id)
            .Where(r => ruleFilter is null || ruleFilter(r))
            .ToList();
        if (rules.Count == 0)
            return Result.Ok(new RuleApplyResult(0, 0, 0, new List<string>()));

        var msgList = messages.ToList();
        int matched = 0, actionsRun = 0;
        bool anyMarked = false;
        var errors = new List<string>();
        var handled = new HashSet<string>();
        var movedTo = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var movedIds = new HashSet<string>();

        foreach (var msg in msgList)
        {
            ct.ThrowIfCancellationRequested();
            if (!uint.TryParse(msg.Id, out var uid)) continue;

            // Walk rules in declaration order — first match still gets to fire
            // every action in its list; StopOnMatch only halts the OUTER loop.
            foreach (var rule in rules)
            {
                // Incoming-only rules touch just-arrived mail, never the
                // re-scanned backlog or a manual "Run rules now".
                if (rule.IncomingOnly && (newUids is null || !newUids.Contains(uid))) continue;
                if (!Evaluate(rule, msg)) continue;
                // Running rules over a folder that a rule files INTO (e.g. "Run
                // rules now" on Ads, with a rule "@walmart → Ads"): the mail is
                // already where it belongs — leave it alone rather than moving
                // it onto itself.
                if (rule.Actions.Any(a => a.Type == RuleAction.MoveToFolder
                        && string.Equals(a.Value?.Trim(), folderPath, StringComparison.OrdinalIgnoreCase)))
                {
                    handled.Add(msg.Id);
                    if (rule.StopOnMatch) break;
                    continue;
                }
                matched++;
                handled.Add(msg.Id);
                foreach (var action in rule.Actions)
                {
                    var sw = System.Diagnostics.Stopwatch.StartNew();
                    var ran = await ExecuteAsync(account, creds.Value.Password, folderPath, uid,
                        msg, action, ct).ConfigureAwait(false);
                    ActivityLog.Write("RULE", $"{account.EmailAddress} {folderPath} uid {uid} " +
                        $"\"{msg.Subject}\" from {msg.SenderEmail}" +
                        (msg.SentAt is { } sent ? $" (sent {sent.ToLocalTime():HH:mm:ss})" : "") +
                        $" [{rule.Name}] {Describe(action)}: " +
                        (ran is Result<bool>.Fail rf ? $"FAILED {rf.Error}" : "ok") + $" ({sw.ElapsedMilliseconds} ms)");
                    if (ran is Result<bool>.Ok && action.IsPriority && newUids is not null && newUids.Contains(uid))
                        RaisePriority(account, msg, rule);
                    if (ran is Result<bool>.Ok) actionsRun++;
                    if (ran is Result<bool>.Ok && action.Type == RuleAction.MoveToFolder && !string.IsNullOrWhiteSpace(action.Value))
                        movedTo.Add(action.Value.Trim());
                    if (ran is Result<bool>.Ok && action.Type is (RuleAction.MoveToFolder or RuleAction.Delete))
                    {
                        movedIds.Add(msg.Id);
                        _moved.TryAdd(KeyOf(account.Id, folderPath, msg.Id), 0);
                    }
                    // Only new arrivals or a manual run — the per-poll re-scan of
                    // recent inbox mail would otherwise re-fire this every cycle.
                    if (ran is Result<bool>.Ok && action.Type == RuleAction.Flag
                        && (newUids is null || newUids.Contains(uid))) anyMarked = true;
                    else if (ran is Result<bool>.Fail f) errors.Add($"[{rule.Name}] {f.Error}");

                    // A move makes the original UID invalid for subsequent actions
                    // on the same message in this folder. Break out so we don't
                    // try to flag/delete a message that's no longer here.
                    if (action.Type == RuleAction.MoveToFolder || action.Type == RuleAction.Delete)
                        break;
                }
                if (rule.StopOnMatch) break;
            }
        }

        if (anyMarked)
        {
            try { MarksApplied?.Invoke(this, EventArgs.Empty); } catch { /* UI handler only */ }
        }
        if (movedTo.Count > 0)
        {
            try { MailMoved?.Invoke(this, new MailMovedEvent(account, folderPath, movedTo.ToList())); }
            catch { /* UI handler only */ }
        }
        return Result.Ok(new RuleApplyResult(msgList.Count, matched, actionsRun, errors) { HandledIds = handled, MovedIds = movedIds });
    }

    // --------------------------------------------------------------------- //
    // Evaluation
    // --------------------------------------------------------------------- //

    /// <summary>True when the rule's conditions match the message (ignores IsEnabled / account).</summary>
    public static bool Matches(MailRule rule, Message m) => Evaluate(rule, m);

    private static bool Evaluate(MailRule rule, Message m)
    {
        if (rule.Conditions.Count == 0) return false;
        return rule.Match == RuleMatch.All
            ? rule.Conditions.All(c => MatchOne(c, m))
            : rule.Conditions.Any(c => MatchOne(c, m));
    }

    internal static bool MatchOne(RuleCondition c, Message m) // internal: unit tests
    {
        var hay = c.Field switch
        {
            RuleField.From    => $"{m.Sender} {m.SenderEmail}",
            RuleField.To      => m.To ?? "",
            RuleField.Subject => m.Subject ?? "",
            RuleField.Body    => m.Preview ?? "",
            _ => "",
        };
        var needle = (c.Value ?? "").Trim();
        if (string.IsNullOrEmpty(needle)) return false;
        var cmp = StringComparison.OrdinalIgnoreCase;

        // "From ends with" takes a comma/semicolon/newline-separated list and
        // matches if the sender's address ends with ANY entry — e.g.
        // ".pro, .xyz, .top" blocks whole domain extensions in one condition.
        // The old whole-string check is kept so existing single-value rules
        // behave exactly as before. (Older clients see the list as one string,
        // match nothing, and skip the rule — safe degrade over sync.)
        if (c.Field == RuleField.From && c.Op == RuleOp.EndsWith)
        {
            if (hay.EndsWith(needle, cmp)) return true;
            var addr = (m.SenderEmail ?? "").Trim().TrimEnd('>');
            if (addr.Length == 0) return false;
            return SplitList(needle).Any(entry => addr.EndsWith(entry, cmp));
        }

        return c.Op switch
        {
            // Contains is smart: tokenize on whitespace (respecting "quoted phrases")
            // and require every token to appear in the haystack. So:
            //   "mobile sentrix"  → both words must appear, any order
            //   "james@fiksdit.com" → one token, plain substring
            //   "\"order shipped\""  → exact phrase
            // A comma/semicolon/newline list matches if ANY entry does (each
            // entry tokenized as above): "a@x.com, b@y.com" used to require
            // both addresses in one sender, so it never matched.
            RuleOp.Contains   => SplitList(needle).Any(e => Tokenize(e).All(t => hay.Contains(t, cmp))),
            RuleOp.Equals     => hay.Equals(needle, cmp),
            RuleOp.StartsWith => hay.StartsWith(needle, cmp),
            RuleOp.EndsWith   => hay.EndsWith(needle, cmp),
            _ => false,
        };
    }

    private static IEnumerable<string> SplitList(string s) =>
        s.Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
         .Where(e => e.Length > 0);

    private static IEnumerable<string> Tokenize(string s)
    {
        // Whitespace tokenizer with double-quoted phrases as single tokens.
        var tokens = new List<string>();
        var buf = new System.Text.StringBuilder();
        bool inQuote = false;
        foreach (var ch in s)
        {
            if (ch == '"') { inQuote = !inQuote; continue; }
            if (!inQuote && char.IsWhiteSpace(ch))
            {
                if (buf.Length > 0) { tokens.Add(buf.ToString()); buf.Clear(); }
            }
            else buf.Append(ch);
        }
        if (buf.Length > 0) tokens.Add(buf.ToString());
        return tokens.Count == 0 ? new[] { s } : tokens;
    }

    // --------------------------------------------------------------------- //
    // Action execution
    // --------------------------------------------------------------------- //

    /// <summary>Short action label for the activity log.</summary>
    internal static string Describe(RuleActionItem a) => a.Type switch
    {
        RuleAction.MoveToFolder => $"move to {a.Value}",
        RuleAction.MarkRead => "mark read",
        RuleAction.Flag when a.IsPriority => "mark priority",
        RuleAction.Flag => "flag",
        RuleAction.Delete when a.ExpungesNow => "delete permanently",
        RuleAction.Delete when a.IsPermanentDelete => "delete permanently (paused: to Trash)",
        RuleAction.Delete => "move to Trash",
        _ => a.Type.ToString(),
    };

    private async Task<Result<bool>> ExecuteAsync(
        Account account, string password, string folderPath, uint uid, Message msg,
        RuleActionItem action, CancellationToken ct)
    {
        switch (action.Type)
        {
            case RuleAction.MarkRead:
                return await _imap.SetSeenAsync(account, password, folderPath, uid, true, ct).ConfigureAwait(false);

            case RuleAction.Flag when action.IsPriority:
                return await _imap.SetMarkAsync(account, password, folderPath, uid, MailMark.Priority, true, ct).ConfigureAwait(false);

            case RuleAction.Flag:
                return await _imap.SetFlaggedAsync(account, password, folderPath, uid, true, ct).ConfigureAwait(false);

            case RuleAction.Delete when action.ExpungesNow:
                // Expunged in place — never appears in Trash. Irreversible.
                // While PermanentDeletePaused, falls to the Trash case below.
                return await _imap.DeletePermanentlyAsync(account, password, folderPath, uid, ct).ConfigureAwait(false);

            case RuleAction.Delete:
                var del = await _imap.MoveToSpecialAsync(account, password, folderPath, uid,
                    SpecialFolder.Deleted, ct).ConfigureAwait(false);
                return del is Result<string>.Ok ? Result.Ok(true) : Result.Fail<bool>(del.AsError ?? "delete failed");

            case RuleAction.MoveToFolder:
                if (string.IsNullOrWhiteSpace(action.Value))
                    return Result.Fail<bool>("MoveToFolder action has no destination set.");
                return await _imap.MoveToFolderAsync(account, password, folderPath, uid, action.Value, ct).ConfigureAwait(false);

            default:
                return Result.Fail<bool>($"Unknown action: {action.Type}");
        }
    }
}
