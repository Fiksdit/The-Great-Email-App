// FILE: src/GreatEmailApp.Core/Spam/SpamFilterEngine.cs
// Created: 2026-05-15 | Revised: 2026-12-31 | Rev: 15
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 15: gmail.com etc. never count as the user's own company, and the learning
// filter's bar is lower for mail the keyword checks already suspect
// (FIX-2026-12-31-001). It never judges customers writing about their own
// device (FIX-2026-12-31-002).
// Rev 14: ReadyToShow keeps spam out of the lists until it's checked (FIX-2026-12-30-010).
// Rev 13: training skips Needs Reviewed and Not Spam folders (FIX-2026-12-30-001).
// Rev 12: IsSelfSpoof waits for that address's own Sent scan, and an account
// added mid-session gets scanned (FIX-2026-12-22-002).
// Rev 11: passes a SpamContext (own addresses, Sent-mail name words, known
// companies) to the filter; brand-in-text catches count as the Brand layer.
//
// Orchestrates the spam filter. Classifies each polled message and acts on
// Spam verdicts by setting \Seen then moving to SpamFilterConfig.DestinationFolder
// (default "All Spam/TGEA", created if missing; empty = the server's Junk folder).
// P2-1e: given the rules engine, it runs AFTER rules — it listens to
// IRulesEngine.PollProcessed, which carries only the messages no rule matched,
// instead of racing the rules on NewMailPoller.MessagesPolled. Without one
// (tests, older wiring) it subscribes to the poller directly.
//
// First-run bootstrap: if TrustedSenders is empty and TrustedBootstrapDone is
// false, kick off a background scan of each account's Sent folder (one-time)
// to extract recipient addresses into TrustedSenders. Avoids false positives
// on anyone the user has already corresponded with.

using System.Text.RegularExpressions;
using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Spam;

public sealed class SpamFilterEngine : ISpamFilterEngine
{
    // Email-address extractor used for the Sent-folder bootstrap. Conservative
    // regex: no IDN, no quoted local-parts. "Name <user@host.tld>" -> "user@host.tld";
    // "user@host.tld" -> itself.
    private static readonly Regex EmailRegex = new(
        @"[A-Za-z0-9._%+\-]+@[A-Za-z0-9.\-]+\.[A-Za-z]{2,}",
        RegexOptions.Compiled);

    private readonly ISpamConfigStore _configStore;
    private readonly ISpamFilter _filter;
    private readonly IAccountStore _accounts;
    private readonly ICredentialStore _creds;
    private readonly IImapService _imap;
    private readonly INewMailPoller _poller;
    private readonly Rules.IRulesEngine? _rules;
    private bool _running;

    // Learning filter — see SpamLearningModel. Local file, never synced.
    private readonly string _modelPath;
    private readonly SpamLearningModel _model;

    public SpamFilterEngine(
        ISpamConfigStore configStore,
        ISpamFilter filter,
        IAccountStore accounts,
        ICredentialStore creds,
        IImapService imap,
        INewMailPoller poller,
        string? modelPath = null,
        Rules.IRulesEngine? rules = null)
    {
        _configStore = configStore;
        _filter = filter;
        _accounts = accounts;
        _creds = creds;
        _imap = imap;
        _poller = poller;
        _rules = rules;
        // A custom model path (tests, tools) keeps stats in memory, so they
        // never write the real spam-stats.json.
        _stats = new SpamStatsStore(modelPath is null ? Storage.AppPaths.SpamStatsJson : null);
        _modelPath = modelPath ?? Storage.AppPaths.SpamModelJson;
        _model = SpamLearningModel.Load(_modelPath);
    }

    public void Start()
    {
        if (_running) return;
        _running = true;
        if (_rules is not null) _rules.PollProcessed += OnMessagesPolled;
        else _poller.MessagesPolled += OnMessagesPolled;

        // Kick off trusted-list bootstrap if it hasn't run yet. Fire-and-forget;
        // the engine works fine without it (just more permissive false-positive
        // risk on senders the user knows but hasn't received from recently).
        _ = Task.Run(BootstrapTrustedSendersAsync);

        // First-time training of the learning filter (no-op once trained).
        _ = Task.Run(() => EnsureModelTrainedAsync(force: false, CancellationToken.None));
    }

    public void Stop()
    {
        if (!_running) return;
        _running = false;
        if (_rules is not null) _rules.PollProcessed -= OnMessagesPolled;
        else _poller.MessagesPolled -= OnMessagesPolled;
    }

    private async void OnMessagesPolled(object? sender, MessagesPolledEvent ev)
    {
        // Retry an unfinished trusted-list bootstrap (e.g. it first ran before
        // the passwords were restored on a new PC). Cheap no-op once done.
        _ = Task.Run(BootstrapTrustedSendersAsync);
        // Same for first-time learning-model training (needs every password).
        _ = Task.Run(() => EnsureModelTrainedAsync(force: false, CancellationToken.None));

        try { await ApplyAsync(ev.Account, ev.FolderPath, ev.Messages); }
        catch (Exception ex) { Console.Error.WriteLine($"[SpamFilterEngine.OnMessagesPolled] {ex.Message}"); }
        _hold.Checked(ev);
        try { PollChecked?.Invoke(this, ev); }
        catch { /* UI handler only */ }
    }

    /// <inheritdoc/>
    public event EventHandler<MessagesPolledEvent>? PollChecked;

    private readonly InboxHold _hold = new();

    // Test seam for the hold limit.
    internal Func<DateTimeOffset> Now { get; set; } = () => DateTimeOffset.UtcNow;

    /// <inheritdoc/>
    public List<Message> ReadyToShow(IEnumerable<Message> messages)
    {
        var config = _configStore.Load();
        HashSet<string>? own = null;
        SpamContext? context = null;
        // NOTE: read mail is judged too. A caught email is marked read just before it's
        // moved, and a list loaded in between must not show it.
        return _hold.Ready(messages, m =>
        {
            if (!config.Enabled) return false;
            own ??= OwnDomains();
            return CaughtBy(m, config, own, context ??= BuildContext(config, own)) is not null;
        }, Now());
    }

    // --------------------------------------------------------------------- //
    // Learning filter
    // --------------------------------------------------------------------- //

    public SpamModelStatus LearningStatus => _model.Status;
    public bool IsTraining => Volatile.Read(ref _trainingRunning) == 1;
    public event EventHandler? LearningStatusChanged;

    // 0 = idle, 1 = training from folders.
    private int _trainingRunning;

    // NOTE: shared providers are left out. An added Gmail account must not make
    // every gmail.com sender count as a colleague, which skips the pitch checks.
    private HashSet<string> OwnDomains() =>
        _accounts.LoadAll()
            .Select(a => (a.EmailAddress ?? "").Split('@').LastOrDefault() ?? "")
            .Where(d => d.Length > 0 && !SpamFilter.SharedMailDomains.Contains(d))
            .Select(d => d.ToLowerInvariant())
            .ToHashSet();

    /// <summary>
    /// Learning-filter verdict. Trusted senders are never flagged; the model
    /// only judges once it has enough examples of both kinds.
    /// </summary>
    // NOTE 2026-12-04: tried halving this bar when the sender name doesn't match
    // the address. On the owner's mail it caught 2 more of 853 spam but flagged
    // 24 more of 10,943 good messages (mostly NWIDA marketing), so the name
    // check only adds to the keyword score.
    // 2026-12-31: three quarters of the bar for a keyword score of 35+ is safe: of
    // 12,710 messages it caught 17 more: pitches, bulk ads and one trade-show ad.
    // At 10 instead of 12 it took an Ingram Micro invitation.
    private bool IsLearnedSpam(Message msg, SpamFilterConfig config, IReadOnlySet<string> own, int keywordScore)
    {
        if (!config.LearningEnabled) return false;
        if (SpamFilter.IsTrustedSender(msg.SenderEmail, config)) return false;
        if (IsKnownCorrespondentDomain(msg.SenderEmail, config, own, _model)) return false;
        if (SpamFilter.IsOwnDeviceMail(msg)) return false;
        var score = _model.Score(msg, own);
        return score is double s && s > LearnedBar(config, keywordScore);
    }

    private const int SuspectKeywordScore = 35;

    /// <summary>
    /// The learned score a message must exceed. Lower when the keyword checks
    /// already suspect it: two layers that each nearly caught it agree
    /// ("Approval Granted" from pearlmont.co: 40 of 70 and 12.6 of 16).
    /// </summary>
    public static double LearnedBar(SpamFilterConfig config, int keywordScore) =>
        keywordScore >= SuspectKeywordScore ? config.LearningThreshold * 0.75 : config.LearningThreshold;

    /// <summary>What the filter needs to know about the user (own addresses, names, known companies).</summary>
    internal SpamContext BuildContext(SpamFilterConfig config, IReadOnlySet<string> own)
    {
        var addresses = _accounts.LoadAll()
            .Select(a => (a.EmailAddress ?? "").Trim().ToLowerInvariant())
            .Where(a => a.Length > 0)
            .ToHashSet();
        var names = new HashSet<string>(_ownNameWords.Keys, StringComparer.OrdinalIgnoreCase);
        return new SpamContext(addresses, own, names,
            domain => IsKnownCorrespondentDomain("x@" + domain, config, own, _model));
    }

    /// <summary>
    /// FIX-2026-11-25-001: the learning filter judged a reply from a new
    /// Federated Service address as spam on its wording alone ("told", "going",
    /// "just" are common in the owner's spam), although 104 filed messages come
    /// from that company. A sender's domain counts as known — and the learning
    /// layer stays out of it — when someone at that domain is trusted, or the
    /// user has filed plenty of its mail and almost none of it was spam.
    /// Never for the user's own domains (spoofed in phishing) or shared mailbox
    /// providers. The keyword filter and blocked list still apply.
    /// </summary>
    public static bool IsKnownCorrespondentDomain(string? email, SpamFilterConfig config,
        IReadOnlySet<string> ownDomains, SpamLearningModel model)
    {
        var e = (email ?? "").Trim().ToLowerInvariant();
        var at = e.LastIndexOf('@');
        if (at <= 0 || at == e.Length - 1) return false;
        var domain = e[(at + 1)..];
        if (ownDomains.Contains(domain) || SpamFilter.SharedMailDomains.Contains(domain)) return false;

        // Someone at this domain is trusted (an address, or the domain itself).
        foreach (var entry in config.TrustedSenders)
        {
            var t = (entry ?? "").Trim();
            var tAt = t.LastIndexOf('@');
            if (tAt >= 0 && t[(tAt + 1)..].Equals(domain, StringComparison.OrdinalIgnoreCase)) return true;
        }

        // Filed history: at least 10 kept messages, and good outnumbers spam 10 to 1.
        var (spam, good) = model.DomainCounts(domain);
        return good >= 10 && good >= spam * 10;
    }

    /// <summary>
    /// What each layer of the filter made of <paramref name="msg"/> right now,
    /// in plain words: used when the user marks spam by hand, so every miss
    /// leaves a record of WHY it got through (keyword score below threshold,
    /// learned score below threshold, trusted sender, known company domain,
    /// learning not ready, filter off).
    /// </summary>
    public SpamExplanation Explain(Message msg)
    {
        var config = _configStore.Load();
        var own = OwnDomains();
        var verdict = _filter.Classify(msg, config, BuildContext(config, own));
        var learned = _model.Score(msg, own);
        var learnBar = LearnedBar(config, verdict.Score);
        var trusted = SpamFilter.IsTrustedSender(msg.SenderEmail, config);
        var known = IsKnownCorrespondentDomain(msg.SenderEmail, config, own, _model);

        var why = new List<string>();
        if (!config.Enabled) why.Add("spam filter is turned off");
        if (trusted) why.Add("sender is on the trusted list");
        if (known) why.Add("sender's domain counts as a known company (trusted contact there, or 10+ filed messages)");
        if (SpamFilter.IsOwnDeviceMail(msg)) why.Add("looks like a customer writing about their own device");
        if (verdict.Kind != SpamKind.Spam)
            why.Add($"keyword score {verdict.Score} is below the spam threshold");
        if (!config.LearningEnabled) why.Add("learning filter is turned off");
        else if (learned is null) why.Add("learning filter isn't trained yet");
        else if (learned <= learnBar)
            why.Add($"learned score {learned:0.0} is at or below the threshold {learnBar}");

        return new SpamExplanation(verdict.Kind.ToString(), verdict.Score, verdict.Reasons.ToList(),
            learned, learnBar, trusted, known, why);
    }

    public void Learn(Message message, bool isSpam)
    {
        // A user correction counts double — it's the most reliable label we get.
        _model.Learn(message, isSpam, OwnDomains(), weight: 2);
        try { _model.Save(_modelPath); }
        catch (Exception ex) { Console.Error.WriteLine($"[SpamFilterEngine.Learn] {ex.Message}"); }
        LearningStatusChanged?.Invoke(this, EventArgs.Empty);
        _stats.RecordCorrection(isSpam); // Learn is only called for the user's Mark as spam / Not spam
    }

    // ----- Stats (Settings → Spam) ----- //

    private readonly SpamStatsStore _stats;

    public SpamStats Stats => _stats.Snapshot();

    public event EventHandler? StatsChanged
    {
        add => _stats.Changed += value;
        remove => _stats.Changed -= value;
    }

    public void ResetStats() => _stats.Reset();

    public void TrustRecipients(IEnumerable<string> addresses)
    {
        // Never the user's own addresses — "from yourself" is a phishing pattern.
        var own = new HashSet<string>(_accounts.LoadAll().Select(a => a.EmailAddress ?? ""),
            StringComparer.OrdinalIgnoreCase);
        var add = addresses
            .Select(a => (a ?? "").Trim().ToLowerInvariant())
            .Where(a => EmailRegex.IsMatch(a) && !own.Contains(a))
            .Distinct()
            .ToList();
        if (add.Count == 0) return;

        var config = _configStore.Load();
        var merged = new HashSet<string>(config.TrustedSenders, StringComparer.OrdinalIgnoreCase);
        if (add.Count(a => merged.Add(a)) == 0) return;
        config.TrustedSenders = merged.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
        _configStore.Save(config);
    }

    public async Task<Result<SpamModelStatus>> RetrainAsync(CancellationToken ct = default)
    {
        var r = await EnsureModelTrainedAsync(force: true, ct).ConfigureAwait(false);
        return r;
    }

    /// <summary>
    /// Train from the server folders. Spam examples: every folder whose path
    /// contains "spam" or "junk" (the user's All Spam/* filters, the server's
    /// spam folder, TGEA). Good examples: the user's own filed folders (not
    /// Inbox — it holds unfiltered spam — nor Trash/Sent/Drafts/Archive).
    /// Needs Reviewed and Not Spam teach neither (see IsUndecidedFolder).
    /// Read-only. Runs once (needs every account's password, so on a new PC it
    /// waits for the vault unlock and retries each poll), or on Retrain.
    /// </summary>
    private async Task<Result<SpamModelStatus>> EnsureModelTrainedAsync(bool force, CancellationToken ct)
    {
        if (!force && _model.Status.TrainedAt is not null)
            return Result.Ok(_model.Status);
        if (Interlocked.CompareExchange(ref _trainingRunning, 1, 0) != 0)
            return Result.Fail<SpamModelStatus>("Training is already running.");
        LearningStatusChanged?.Invoke(this, EventArgs.Empty);
        try
        {
            var accounts = _accounts.LoadAll();
            if (accounts.Count == 0) return Result.Fail<SpamModelStatus>("No accounts.");
            if (accounts.Any(a => _creds.Read(a.Id) is null))
                return Result.Fail<SpamModelStatus>("Waiting for every account's password before training.");

            var own = OwnDomains();
            var fresh = new SpamLearningModel();
            foreach (var account in accounts)
            {
                ct.ThrowIfCancellationRequested();
                var pw = _creds.Read(account.Id)!.Value.Password;
                var folders = await _imap.ListFoldersAsync(account, pw, ct).ConfigureAwait(false);
                if (folders is not Result<List<Folder>>.Ok fOk)
                    return Result.Fail<SpamModelStatus>($"Couldn't list folders for {account.EmailAddress}.");

                foreach (var f in Flatten(fOk.Value))
                {
                    var kind = TrainingKind(f);
                    if (kind is null) continue;
                    // §14 limits: newest 500 per spam folder, 60 per filed folder.
                    var list = await _imap.ListMessagesAsync(account, pw, f.FullPath,
                        kind.Value ? 500 : 60, ct).ConfigureAwait(false);
                    if (list is not Result<List<Message>>.Ok mOk) continue;
                    foreach (var m in mOk.Value) fresh.Learn(m, kind.Value, own);
                }
            }

            // Swap in the freshly trained counts (locked — the poller may be scoring).
            _model.ReplaceWith(fresh);
            _model.Save(_modelPath);
            Console.Error.WriteLine($"[SpamFilterEngine.Train] spam={fresh.SpamDocs} good={fresh.HamDocs}");
            return Result.Ok(_model.Status);
        }
        catch (OperationCanceledException) { return Result.Fail<SpamModelStatus>("Training cancelled."); }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[SpamFilterEngine.Train] {ex.Message}");
            return Result.Fail<SpamModelStatus>($"Training failed: {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _trainingRunning, 0);
            LearningStatusChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>true = spam example, false = good example, null = skip.</summary>
    private static bool? TrainingKind(Folder f)
    {
        if (string.IsNullOrEmpty(f.FullPath)) return null; // synthetic (Outbox)
        var path = f.FullPath;
        if (IsUndecidedFolder(path)) return null;
        if (path.Contains("spam", StringComparison.OrdinalIgnoreCase)
            || path.Contains("junk", StringComparison.OrdinalIgnoreCase)
            || f.Special == SpecialFolder.Junk)
        {
            // FIX-2026-11-25-001: a spam folder that holds other spam folders
            // (the owner's "All Spam") is a container, not a filter's target —
            // mail sitting directly in it isn't reliably spam (another mail
            // program moved ~100 order/work emails there in Nov 2026). Learning
            // from it would teach the filter that Amazon and clients are spam.
            if (f.Children.Count > 0 && f.Special != SpecialFolder.Junk) return null;
            return true;
        }
        if (f.Special != SpecialFolder.None) return null; // Inbox, Sent, Drafts, Trash, Archive
        if (f.Name.Equals("Trash", StringComparison.OrdinalIgnoreCase)
            || f.Name.StartsWith("Sent", StringComparison.OrdinalIgnoreCase)
            || f.Name.Equals("Drafts", StringComparison.OrdinalIgnoreCase)
            || f.Name.Equals("Deleted", StringComparison.OrdinalIgnoreCase))
            return null;
        return false;
    }

    /// <summary>
    /// FIX-2026-12-30-001: "All Spam/Needs Reviewed" holds mail the owner hasn't
    /// judged yet, and "All Spam/Not Spam" holds good mail. Their paths contain
    /// "spam", so any retrain learned them as spam. Folders inside them count too.
    /// </summary>
    private static bool IsUndecidedFolder(string path) =>
        path.Split('.', '/').Any(part =>
            part.Trim().Equals("Needs Reviewed", StringComparison.OrdinalIgnoreCase)
            || part.Trim().Equals("Not Spam", StringComparison.OrdinalIgnoreCase));

    private static IEnumerable<Folder> Flatten(IEnumerable<Folder> folders)
    {
        foreach (var f in folders)
        {
            yield return f;
            foreach (var c in Flatten(f.Children)) yield return c;
        }
    }

    // 0 = idle, 1 = a bootstrap scan is running (Start + every poll can trigger it).
    private int _bootstrapRunning;

    // Accounts already scanned successfully this session — a retry (after a
    // password is restored on one account) only re-scans the ones still missing.
    private readonly HashSet<string> _bootstrapScanned = new();

    /// <summary>
    /// Bootstrap still needed? Not done yet — or "done" with an EMPTY list,
    /// which is what the pre-fix bootstrap left behind when it ran before any
    /// account had a password (FIX-2026-11-21-003). Anyone with a Sent folder
    /// has recipients, so an empty completed list is never a real result.
    /// </summary>
    private static bool NeedsBootstrap(SpamFilterConfig c) =>
        !c.TrustedBootstrapDone || c.TrustedSenders.Count == 0;

    /// <summary>Which layer catches this message (first that applies, for Settings → Spam stats), or null.</summary>
    private string? CaughtBy(Message msg, SpamFilterConfig config, IReadOnlySet<string> own, SpamContext context)
    {
        var verdict = _filter.Classify(msg, config, context);
        return verdict.Kind == SpamKind.Spam
                ? verdict.Reasons.Contains("Sender is in blocked list") ? SpamLayer.BlockedList
                : verdict.Reasons.Any(r => r.StartsWith("Sender name claims", StringComparison.Ordinal)
                                        || r.StartsWith("Mentions ", StringComparison.Ordinal)) ? SpamLayer.Brand
                : SpamLayer.Keywords
            : IsLearnedSpam(msg, config, own, verdict.Score) ? SpamLayer.Learning
            : IsSelfSpoof(msg) ? SpamLayer.SelfSpoof
            : null;
    }

    public async Task<Result<SpamFilterResult>> ApplyAsync(
        Account account, string folderPath, IEnumerable<Message> messages,
        CancellationToken ct = default)
    {
        var config = _configStore.Load();
        if (!config.Enabled)
            return Result.Ok(new SpamFilterResult(0, 0, new List<string>()));

        var creds = _creds.Read(account.Id);
        if (creds is null)
            return Result.Fail<SpamFilterResult>($"No password stored for {account.EmailAddress}.");

        int considered = 0, filtered = 0;
        var errors = new List<string>();
        var own = OwnDomains();
        var context = BuildContext(config, own);

        foreach (var msg in messages)
        {
            ct.ThrowIfCancellationRequested();
            if (!uint.TryParse(msg.Id, out var uid)) continue;
            // Skip messages already marked read — those are old (the poller
            // surfaces unread-only as "new"), and re-filtering history is a
            // separate Phase 2 action.
            if (!msg.Unread) continue;
            considered++;

            var layer = CaughtBy(msg, config, own, context);
            if (layer is null) continue;

            // Mark seen FIRST so the user never sees a Junk unread count tick
            // up. The move below invalidates the UID, so order matters.
            var seen = await _imap.SetSeenAsync(account, creds.Value.Password, folderPath, uid, true, ct)
                .ConfigureAwait(false);
            if (seen is Result<bool>.Fail seenFail)
            {
                errors.Add($"SetSeen failed for uid={uid}: {seenFail.Error}");
                continue;
            }

            // App catches go to their own folder (default "All Spam/TGEA",
            // created if missing) so they're distinguishable from the server's
            // and Outlook's spam handling. Empty setting = server Junk folder.
            var segments = (config.DestinationFolder ?? "")
                .Split('/', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            var moved = segments.Length == 0
                ? await _imap.MoveToSpecialAsync(account, creds.Value.Password, folderPath, uid,
                    SpecialFolder.Junk, ct).ConfigureAwait(false)
                : await _imap.MoveToNamedPathAsync(account, creds.Value.Password, folderPath, uid,
                    segments, createIfMissing: true, ct).ConfigureAwait(false);
            if (moved is Result<string>.Ok)
            {
                filtered++;
                _hold.Moved(account.Id, folderPath, msg.Id);
                _stats.RecordCatch(account, msg, layer);
            }
            else if (moved is Result<string>.Fail moveFail)
            {
                errors.Add($"Move to spam folder failed for uid={uid}: {moveFail.Error}");
            }
        }

        return Result.Ok(new SpamFilterResult(considered, filtered, errors));
    }

    // --------------------------------------------------------------------- //
    // Trusted-from-Sent bootstrap. One-shot. Best-effort.
    // --------------------------------------------------------------------- //

    // Words of the display names on the user's own Sent mail ("james",
    // "reed"), gathered by the Sent scan below. Empty until it has run.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _ownNameWords =
        new(StringComparer.OrdinalIgnoreCase);

    // Own addresses whose Sent mail has been read this session, so the names
    // used on them are in _ownNameWords. Set after the names are added.
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte> _sentNamesReadFor =
        new(StringComparer.OrdinalIgnoreCase);

    private static IEnumerable<string> NameWords(string? name) =>
        EmailRegex.Replace(name ?? "", " ")
            .Split(new[] { ' ', ',', '.', '(', ')', '"', '\'', '-', '|', '<', '>' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length >= 3);

    /// <summary>
    /// FIX-2026-12-02-002: mail "from" one of the user's own addresses under a
    /// name the user never sends as ("Digital License Center" from
    /// jreed@fiksdit.com) is spoofed. Real self-mail carries no name, the bare
    /// address, or a name seen on the user's Sent mail. Judged only once
    /// that address's own Sent mail has been read: with only the other accounts
    /// read, "Fiks'd IT" from a just-added info@ looked spoofed (FIX-2026-12-22-002).
    /// </summary>
    internal bool IsSelfSpoof(Message m) // internal: unit tests
    {
        if (_ownNameWords.IsEmpty) return false;
        var addr = (m.SenderEmail ?? "").Trim();
        if (!_accounts.LoadAll().Any(a => addr.Equals(a.EmailAddress, StringComparison.OrdinalIgnoreCase)))
            return false;
        if (!_sentNamesReadFor.ContainsKey(addr)) return false;
        var words = NameWords(m.Sender).ToList();
        if (words.Count == 0) return false; // no name, or just an address
        return !words.Any(_ownNameWords.ContainsKey);
    }

    // Set once this session's Sent rescan (or the first-run bootstrap) has
    // reached every account; until then each poll retries the missing ones.
    // An account added later is picked up by the unscanned check below.
    private bool _sentRescanDone;
    private DateTimeOffset? _sentRescanStarted;

    internal async Task BootstrapTrustedSendersAsync() // internal: unit tests
    {
        if (Interlocked.CompareExchange(ref _bootstrapRunning, 1, 0) != 0) return;
        try
        {
            // First run: the newest 500 Sent messages. After that, once per
            // session, only Sent mail newer than the last completed scan (a
            // day of overlap; re-adding an address is harmless). Picks up
            // people written to from other programs since the bootstrap —
            // FIX-2026-12-02-003: a new client thread (Petfolk) was never
            // trusted, so the learning filter kept moving its replies to spam.
            var startCfg = _configStore.Load();
            bool bootstrap = NeedsBootstrap(startCfg);
            var accounts = _accounts.LoadAll();
            if (!bootstrap && _sentRescanDone && accounts.All(a => _bootstrapScanned.Contains(a.Id))) return;
            _sentRescanStarted ??= DateTimeOffset.UtcNow;
            var since = bootstrap ? null : startCfg.TrustedSentScanThrough?.AddDays(-1);

            var found = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // Never trust the user's own addresses: spoofed "from yourself"
            // mailbox-quota phishing is a known pattern, and a self-addressed
            // message in Sent would otherwise whitelist it.
            var own = new HashSet<string>(accounts.Select(a => a.EmailAddress), StringComparer.OrdinalIgnoreCase);

            // FIX-2026-11-21-003: only a scan that actually reached every
            // account counts as done. The old code `continue`d past accounts
            // with no password yet (new PC, before vault unlock), then marked
            // the bootstrap done with an empty list — permanently.
            bool complete = true;

            foreach (var account in accounts)
            {
                if (_bootstrapScanned.Contains(account.Id)) continue;
                var creds = _creds.Read(account.Id);
                if (creds is null) { complete = false; continue; }

                // Find the Sent folder for this account. ListFoldersAsync's
                // Folder.Special is populated from the server's \Sent flag.
                var folders = await _imap.ListFoldersAsync(account, creds.Value.Password).ConfigureAwait(false);
                if (folders is not Result<List<Folder>>.Ok foldersOk) { complete = false; continue; }

                var sent = FindSent(foldersOk.Value);
                if (sent is null) // nothing to learn from — still counts as scanned
                {
                    _bootstrapScanned.Add(account.Id);
                    _sentNamesReadFor.TryAdd(account.EmailAddress.Trim(), 0);
                    continue;
                }

                // Pull a generous slice — first 500 Sent envelopes is plenty
                // to seed a useful trust list without dragging on for minutes.
                var msgs = await _imap.ListMessagesAsync(account, creds.Value.Password,
                    sent.FullPath, 500).ConfigureAwait(false);
                if (msgs is not Result<List<Message>>.Ok msgsOk) { complete = false; continue; }
                _bootstrapScanned.Add(account.Id);

                foreach (var m in msgsOk.Value)
                {
                    // Names the user really sends under — for IsSelfSpoof.
                    if (own.Contains((m.SenderEmail ?? "").Trim()))
                        foreach (var w in NameWords(m.Sender)) _ownNameWords.TryAdd(w, 0);
                    if (since is not null && m.SentAt is { } at && at < since) continue;
                    // Outgoing message: To/Cc fields hold recipients we trust.
                    foreach (Match match in EmailRegex.Matches($"{m.To} {m.Cc}"))
                    {
                        var addr = match.Value.ToLowerInvariant();
                        if (!own.Contains(addr)) found.Add(addr);
                    }
                }
                _sentNamesReadFor.TryAdd(account.EmailAddress.Trim(), 0);
            }

            // Re-load right before saving and MERGE, so edits made in Settings
            // (or pulled by sync) during the scan aren't overwritten.
            var config = _configStore.Load();
            var merged = new HashSet<string>(config.TrustedSenders, StringComparer.OrdinalIgnoreCase);
            int added = found.Count(a => merged.Add(a));
            if (complete) _sentRescanDone = true;
            if (added == 0 && !complete) return; // nothing new; retry next poll
            // Nothing new and the watermark would barely move: skip the save
            // (each save pushes the whole config to the cloud).
            if (added == 0 && !bootstrap && config.TrustedSentScanThrough is { } prev
                && _sentRescanStarted - prev < TimeSpan.FromHours(12)) return;

            config.TrustedSenders = merged.OrderBy(a => a, StringComparer.OrdinalIgnoreCase).ToList();
            if (bootstrap) config.TrustedBootstrapDone = complete;
            if (complete) config.TrustedSentScanThrough = _sentRescanStarted;
            _configStore.Save(config);

            Console.Error.WriteLine($"[SpamFilterEngine.Bootstrap] Added {added} trusted sender(s) (total {merged.Count}); bootstrap={bootstrap} complete={complete}.");
        }
        catch (Exception ex)
        {
            // Failure here is non-fatal — the filter just runs with whatever
            // trust list is present. Done stays false, so the next poll retries.
            Console.Error.WriteLine($"[SpamFilterEngine.Bootstrap] {ex.Message}");
        }
        finally
        {
            Interlocked.Exchange(ref _bootstrapRunning, 0);
        }
    }

    private static Folder? FindSent(IEnumerable<Folder> folders)
    {
        foreach (var f in folders)
        {
            if (f.Special == SpecialFolder.Sent) return f;
            var nested = FindSent(f.Children);
            if (nested is not null) return nested;
        }
        return null;
    }
}
