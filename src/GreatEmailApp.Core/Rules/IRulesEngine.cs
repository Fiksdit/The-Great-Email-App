// FILE: src/GreatEmailApp.Core/Rules/IRulesEngine.cs
// Created: 2026-05-01 | Revised: 2026-12-30 | Rev: 8
// Rev 8: ReadyToShow, FilesInto (FIX-2026-12-30-008, -007).
// Rev 7: RuleApplyResult.MovedIds.
// Rev 6: MailMoved — lets the sidebar refresh unread counts after rules file mail.
// Changed by: Claude Opus 5.6 on behalf of James Reed

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Notifications;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Rules;

public sealed record RuleApplyResult(int Considered, int Matched, int ActionsRun, List<string> Errors)
{
    /// <summary>Ids of messages at least one rule matched (acted on, or already
    /// filed where the rule puts them). The spam filter leaves these alone.</summary>
    public IReadOnlyCollection<string> HandledIds { get; init; } = Array.Empty<string>();

    /// <summary>Ids that really left the folder (filed or sent to Trash), so a list
    /// showing it can drop those rows.</summary>
    public IReadOnlyCollection<string> MovedIds { get; init; } = Array.Empty<string>();
}

/// <summary>Rules moved mail out of <paramref name="SourceFolder"/> into these folders.</summary>
public sealed record MailMovedEvent(Account Account, string SourceFolder, IReadOnlyCollection<string> Destinations);

/// <summary>A "Mark priority" rule matched a message that just arrived.</summary>
public sealed record PriorityMailEvent(Account Account, Message Message, string RuleName);

public interface IRulesEngine
{
    /// <summary>
    /// Raised (on a worker thread) when a "Mark priority" rule marks newly
    /// arrived mail — drives the priority alert. Not raised for re-scans or
    /// "Run rules now".
    /// </summary>
    event EventHandler<PriorityMailEvent>? PriorityMailArrived;

    /// <summary>Raised after a rules run that flagged or marked priority on any message.</summary>
    event EventHandler? MarksApplied;

    /// <summary>Raised (on a worker thread) after a rules run that moved any mail
    /// into another folder, so the sidebar can refresh unread counts.</summary>
    event EventHandler<MailMovedEvent>? MailMoved;

    /// <summary>
    /// Raised after rules have run on a poll, carrying the polled messages no
    /// rule matched (P2-1e). The spam filter listens to this instead of the
    /// poller, so a rule always gets a message first. Raised even when the
    /// rules run failed (no password, server error) — then with every message.
    /// </summary>
    event EventHandler<MessagesPolledEvent>? PollProcessed;

    /// <summary>
    /// The messages a list may show: leaves out Inbox mail a rule is about to file
    /// away (until the rules have run on it) and mail a rule has already moved.
    /// Mail whose move failed is shown, and nothing is held back for more than 2 minutes.
    /// </summary>
    List<Message> ReadyToShow(IEnumerable<Message> messages);

    /// <summary>The folder the rules file this message into, or null.</summary>
    string? FilesInto(Message message);

    /// <summary>Subscribe to NewMailPoller.MessagesPolled at startup so rules
    /// run on every freshly-arrived inbox listing. Idempotent.</summary>
    void Start();
    void Stop();

    /// <summary>Run all enabled rules against the given message set, returning
    /// a summary. Used by the "Run rules now" button + the auto-run on poll.
    /// <paramref name="newUids"/>: UIDs that just arrived (from the poller) —
    /// rules marked IncomingOnly act only on these. Null (manual run, or a
    /// first poll with no baseline) means IncomingOnly rules are skipped.
    /// <paramref name="ruleFilter"/>: optional extra filter (e.g. "Spam rules
    /// only" from the Run rules now dialog).</summary>
    Task<Result<RuleApplyResult>> ApplyAsync(Account account, string folderPath,
        IEnumerable<Message> messages, CancellationToken ct = default,
        IReadOnlySet<uint>? newUids = null, Func<MailRule, bool>? ruleFilter = null);
}
