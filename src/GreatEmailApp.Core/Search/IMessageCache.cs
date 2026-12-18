// FILE: src/GreatEmailApp.Core/Search/IMessageCache.cs
// Created: 2026-04-30 | Revised: 2026-12-17 | Rev: 4
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 4: saved email bodies (plain + HTML) for instant preview (P1-17).

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;

namespace GreatEmailApp.Core.Search;

public sealed record SearchHit(
    string AccountId,
    string AccountEmail,
    string FolderPath,
    uint Uid,
    string Sender,
    string SenderEmail,
    string Subject,
    string Snippet,
    DateTimeOffset? SentAt);

/// <summary>
/// An email body saved on this PC (P1-17). Subject and SentAt are kept so a
/// saved body is only shown for the email it came from: a folder whose UIDs
/// were renumbered by the server must not show another email's body.
/// </summary>
public sealed record CachedBody(string Subject, DateTimeOffset? SentAt, string PlainText, string Html)
{
    /// <summary>True when this saved body belongs to <paramref name="m"/>.</summary>
    public bool Matches(Message m)
    {
        if (!string.Equals(Subject ?? "", m.Subject ?? "", StringComparison.Ordinal)) return false;
        if (SentAt is { } a && m.SentAt is { } b && Math.Abs((a - b).TotalSeconds) > 1) return false;
        return true;
    }
}

public interface IMessageCache
{
    /// <summary>Create the schema if it doesn't exist. Idempotent. Call once at startup.</summary>
    Task InitAsync(CancellationToken ct = default);

    /// <summary>
    /// Insert or update message envelopes in bulk. Body fields are NOT touched
    /// here — UpsertBodyAsync writes those when a message is opened.
    /// </summary>
    Task<Result<bool>> UpsertEnvelopesAsync(string accountId, string accountEmail, string folderPath,
        IEnumerable<Message> messages, CancellationToken ct = default);

    /// <summary>
    /// Drop cached rows for a folder that a fresh server listing shows are gone
    /// (moved or deleted, here or in another program). <paramref name="present"/>
    /// = the UIDs the listing returned. <paramref name="complete"/> = the listing
    /// covered the whole folder; otherwise only rows from its lowest UID up are
    /// judged (older ones may simply be beyond the listing's limit). Returns
    /// the number of rows removed.
    /// </summary>
    Task<Result<int>> PruneFolderAsync(string accountId, string folderPath,
        IReadOnlyCollection<uint> present, bool complete, CancellationToken ct = default);

    /// <summary>Drop one cached row — the user just moved or deleted that message.</summary>
    Task<Result<int>> RemoveAsync(string accountId, string folderPath, uint uid, CancellationToken ct = default);

    /// <summary>Persist a message body so future searches can find on body text.</summary>
    Task<Result<bool>> UpsertBodyAsync(string accountId, string folderPath, uint uid,
        string bodyPlain, CancellationToken ct = default);

    /// <summary>
    /// Save an opened or prefetched body (plain + HTML) so the next click on
    /// that email shows it at once, with no trip to the mail server (P1-17).
    /// Removed with its envelope row when the email leaves the folder.
    /// </summary>
    Task<Result<bool>> SaveBodyAsync(string accountId, string folderPath, uint uid,
        string subject, DateTimeOffset? sentAt, string plainText, string html,
        CancellationToken ct = default);

    /// <summary>The saved body for one email, or null when there is none.</summary>
    Task<CachedBody?> GetBodyAsync(string accountId, string folderPath, uint uid,
        CancellationToken ct = default);

    /// <summary>UIDs in a folder that already have a saved body (prefetch skips them).</summary>
    Task<HashSet<uint>> GetSavedBodyUidsAsync(string accountId, string folderPath,
        CancellationToken ct = default);

    /// <summary>
    /// Return the most recent <paramref name="limit"/> cached envelopes for a
    /// folder, newest first. Used to paint the mail list instantly while the
    /// live IMAP fetch is in flight (typically 0.5–3s on first open) — without
    /// this the user stares at an empty list every time they click a folder.
    /// </summary>
    Task<Result<List<Message>>> GetEnvelopesAsync(string accountId, string folderPath,
        int limit, CancellationToken ct = default);

    /// <summary>Run a full-text search across cached messages. Returns ranked hits.</summary>
    Task<Result<List<SearchHit>>> SearchAsync(string query, int limit = 30, CancellationToken ct = default);

    /// <summary>
    /// Group cached messages by sender domain over the last <paramref name="days"/> days
    /// and return any group with at least <paramref name="minCount"/> messages.
    /// Drives the rule-suggestion engine.
    /// </summary>
    Task<Result<List<SenderFrequency>>> GetSenderFrequenciesAsync(int days, int minCount, CancellationToken ct = default);
}

public sealed record SenderFrequency(
    string Domain,
    string ExampleSenderName,
    string ExampleSenderEmail,
    string ExampleAccountId,
    string ExampleAccountEmail,
    int Count,
    DateTimeOffset MostRecent);
