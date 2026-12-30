// FILE: src/GreatEmailApp.Core/Spam/ISpamFilterEngine.cs
// Created: 2026-05-15 | Revised: 2026-12-30 | Rev: 5
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 5: PollChecked, ReadyToShow (FIX-2026-12-30-010).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Spam;

public sealed record SpamFilterResult(int Considered, int Filtered, List<string> Errors);

public interface ISpamFilterEngine
{
    /// <summary>Subscribe to NewMailPoller.MessagesPolled so every poll cycle
    /// classifies new messages and moves spam to Junk. Idempotent.</summary>
    void Start();
    void Stop();

    /// <summary>Run the filter manually against a supplied message set. Used
    /// by future "Re-filter inbox" Settings action — not wired in Phase 1.</summary>
    Task<Result<SpamFilterResult>> ApplyAsync(Account account, string folderPath,
        IEnumerable<Message> messages, CancellationToken ct = default);

    /// <summary>Raised (on a worker thread) when a poll has been through the rules and
    /// this filter, whether or not either worked: lists can load it now.</summary>
    event EventHandler<Notifications.MessagesPolledEvent>? PollChecked;

    /// <summary>The messages a list may show: leaves out Inbox mail this filter is about
    /// to move, and mail it has moved. Mail whose move failed is shown, and nothing is
    /// held back for more than 2 minutes.</summary>
    List<Message> ReadyToShow(IEnumerable<Message> messages);

    // ----- Learning filter ----- //

    /// <summary>Current size/readiness of the learning model.</summary>
    SpamModelStatus LearningStatus { get; }

    /// <summary>True while the learning model is (re)training from folders.</summary>
    bool IsTraining { get; }

    /// <summary>Raised (any thread) when training starts/finishes or the model changes.</summary>
    event EventHandler? LearningStatusChanged;

    /// <summary>Teach the model from a user decision (Mark as spam / Not spam).</summary>
    void Learn(Message message, bool isSpam);

    /// <summary>What the filter has caught on this PC, by layer, and the user's corrections.</summary>
    SpamStats Stats { get; }

    /// <summary>Raised (any thread) after <see cref="Stats"/> changes.</summary>
    event EventHandler? StatsChanged;

    /// <summary>Start the counts over from now.</summary>
    void ResetStats();

    /// <summary>Add the people the user just wrote to (To/Cc/Bcc) to the
    /// trusted list. Own addresses are skipped. Called after a send.</summary>
    void TrustRecipients(IEnumerable<string> addresses);

    /// <summary>What each filter layer makes of this message right now (for the spam review log).</summary>
    SpamExplanation Explain(Message message);

    /// <summary>Discard the model and rebuild it from the accounts' spam and filed folders.</summary>
    Task<Result<SpamModelStatus>> RetrainAsync(CancellationToken ct = default);
}
