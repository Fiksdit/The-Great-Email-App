// FILE: src/GreatEmailApp.Core/Services/IImapService.cs
// Created: 2026-04-29 | Revised: 2026-12-23 | Rev: 9
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 9: ListFilteredAsync + FolderFilter (filter pills reach mail of any age).
// Rev 8: ListFolderSendersAsync + FolderSender (rule learning, P2-1h);
//        EmptyFolderAsync deleteSubfolders (Empty Trash).
// Rev 7: MoveManyAsync — move a selection or a whole folder in one connection (P1-12, P1-18).
// Rev 6: FetchBodiesAsync — prefetch many bodies over one connection (P1-17).
// Rev 5: MarkAllSeenAsync.

using GreatEmailApp.Core.Models;

namespace GreatEmailApp.Core.Services;

/// <summary>Live IMAP/SMTP operations. All async, all returning Result&lt;T&gt;.</summary>
public interface IImapService
{
    /// <summary>Open a connection and authenticate. Used by Test Connection in Add Account dialog.</summary>
    Task<Result<bool>> TestConnectionAsync(Account account, string password, CancellationToken ct = default);

    /// <summary>Top-level folder list for the account, with unread/total counts.</summary>
    Task<Result<List<Folder>>> ListFoldersAsync(Account account, string password, CancellationToken ct = default);

    /// <summary>
    /// Fetch the most recent <paramref name="limit"/> messages in <paramref name="folderFullPath"/>.
    /// Headers + preview only — body comes via <see cref="FetchBodyAsync"/>.
    /// </summary>
    Task<Result<List<Message>>> ListMessagesAsync(
        Account account, string password, string folderFullPath,
        int limit = 200, CancellationToken ct = default);

    /// <summary>Fetch the full body for a single message UID.</summary>
    Task<Result<(string PlainText, string Html)>> FetchBodyAsync(
        Account account, string password, string folderFullPath, uint uid,
        CancellationToken ct = default);

    /// <summary>
    /// Fetch several bodies over one connection, for prefetch (P1-17). Emails
    /// larger than <paramref name="maxBytes"/> (big attachments) are skipped.
    /// Doesn't mark anything read. Returns what it got; a failure part-way
    /// returns the bodies fetched so far.
    /// </summary>
    Task<Result<Dictionary<uint, (string PlainText, string Html)>>> FetchBodiesAsync(
        Account account, string password, string folderFullPath,
        IReadOnlyList<uint> uids, long maxBytes, CancellationToken ct = default);

    /// <summary>Add or remove the \Seen flag.</summary>
    Task<Result<bool>> SetSeenAsync(Account account, string password,
        string folderFullPath, uint uid, bool seen, CancellationToken ct = default);

    /// <summary>
    /// Mark every unread message in the folder read, on the server, in one
    /// connection (SEARCH UNSEEN + STORE \Seen). Returns how many it marked.
    /// </summary>
    Task<Result<int>> MarkAllSeenAsync(Account account, string password,
        string folderFullPath, CancellationToken ct = default);

    /// <summary>Add or remove the \Flagged flag.</summary>
    Task<Result<bool>> SetFlaggedAsync(Account account, string password,
        string folderFullPath, uint uid, bool flagged, CancellationToken ct = default);

    /// <summary>
    /// Download a message's attachments into <paramref name="destDir"/> (created
    /// if missing) and return the saved file paths. Used by Forward so the
    /// original attachments go along with the forwarded message.
    /// </summary>
    Task<Result<List<string>>> SaveAttachmentsAsync(Account account, string password,
        string folderFullPath, uint uid, string destDir, CancellationToken ct = default);

    /// <summary>Add or remove a <see cref="MailMark"/> (\Flagged or the Priority keyword).</summary>
    Task<Result<bool>> SetMarkAsync(Account account, string password,
        string folderFullPath, uint uid, MailMark mark, bool on, CancellationToken ct = default);

    /// <summary>
    /// Add or remove a mark on many messages over ONE connection (grouped by
    /// folder). Returns how many messages were changed. Backs "Unflag all" /
    /// "Clear all priority".
    /// </summary>
    Task<Result<int>> SetMarkBulkAsync(Account account, string password,
        IReadOnlyList<(string FolderFullPath, uint Uid)> messages, MailMark mark, bool on,
        CancellationToken ct = default);

    /// <summary>
    /// Move several messages, or every message in the folder (<paramref name="uids"/>
    /// null), over one connection, in batches of 500 (P1-12 multi-select, P1-18
    /// Delete all). The destination is a special-use folder (<paramref name="dstSpecial"/>,
    /// e.g. Trash) or a full path (<paramref name="dstFolderFullPath"/>). Moves, never
    /// expunges. Returns how many moved and the destination's full path.
    /// </summary>
    Task<Result<(int Moved, string Destination)>> MoveManyAsync(Account account, string password,
        string srcFolderFullPath, IReadOnlyList<uint>? uids,
        SpecialFolder? dstSpecial, string? dstFolderFullPath, CancellationToken ct = default);

    /// <summary>Move a message to a destination folder by full path.</summary>
    Task<Result<bool>> MoveToFolderAsync(Account account, string password,
        string srcFolderFullPath, uint uid, string dstFolderFullPath,
        CancellationToken ct = default);

    /// <summary>Move a message to the account's special-use folder
    /// (Archive / Trash / Junk). Returns the destination path actually used.</summary>
    Task<Result<string>> MoveToSpecialAsync(Account account, string password,
        string srcFolderFullPath, uint uid, SpecialFolder dst,
        CancellationToken ct = default);

    /// <summary>
    /// Permanently delete one message: mark it \Deleted and expunge it in place.
    /// It never goes to Trash and cannot be recovered. Expunges only this UID
    /// (UID EXPUNGE / UIDPLUS) so other messages already flagged \Deleted by
    /// another client are left alone.
    /// </summary>
    Task<Result<bool>> DeletePermanentlyAsync(Account account, string password,
        string folderFullPath, uint uid, CancellationToken ct = default);

    /// <summary>
    /// Move a message to a folder named by its path from the account root
    /// (e.g. ["All Spam", "TGEA"]) — delimiter- and namespace-agnostic, so the
    /// same setting works on every account. Missing folders along the path are
    /// created (and subscribed) when <paramref name="createIfMissing"/> is true.
    /// Returns the destination's full IMAP path.
    /// </summary>
    Task<Result<string>> MoveToNamedPathAsync(Account account, string password,
        string srcFolderFullPath, uint uid, IReadOnlyList<string> pathSegments,
        bool createIfMissing, CancellationToken ct = default);

    /// <summary>
    /// Append a sent copy to the account's Sent folder. SMTP doesn't do this for us.
    /// Best-effort — failure here doesn't fail the send (the message already left).
    /// </summary>
    Task<Result<bool>> AppendToSentAsync(Account account, string password,
        MimeKit.MimeMessage message, CancellationToken ct = default);

    /// <summary>
    /// Create a new folder. Pass empty <paramref name="parentFullPath"/> to create
    /// at the root of the account's personal namespace; otherwise the new folder
    /// is created as a child of that path. Returns the full path of the new folder.
    /// </summary>
    Task<Result<string>> CreateFolderAsync(Account account, string password,
        string parentFullPath, string name, CancellationToken ct = default);

    /// <summary>Rename a folder in place — keeps the same parent, changes the leaf name.
    /// Returns the new full path.</summary>
    Task<Result<string>> RenameFolderAsync(Account account, string password,
        string folderFullPath, string newName, CancellationToken ct = default);

    /// <summary>Delete a folder. Server semantics decide whether non-empty folders
    /// or folders with subfolders are refused — surfaced as a Fail result.</summary>
    Task<Result<bool>> DeleteFolderAsync(Account account, string password,
        string folderFullPath, CancellationToken ct = default);

    /// <summary>Mark every message in the folder \Deleted and expunge. The folder
    /// itself remains. With <paramref name="deleteSubfolders"/> (Empty Trash),
    /// every folder inside it is emptied and deleted too, deepest first.
    /// Returns the count of messages removed.</summary>
    Task<Result<int>> EmptyFolderAsync(Account account, string password,
        string folderFullPath, CancellationToken ct = default, bool deleteSubfolders = false);

    /// <summary>
    /// Search every selectable folder in the account for messages whose From
    /// header OR subject contains <paramref name="query"/>. Returns at most
    /// <paramref name="limit"/> results, ordered newest-first by envelope
    /// date. Used by the "Search server for more results" link in the mail
    /// list — the local in-memory filter only sees the latest 200 of the
    /// current folder, so anything older or in another folder needs this.
    /// </summary>
    Task<Result<List<Message>>> SearchAccountAsync(Account account, string password,
        string query, int limit = 200, CancellationToken ct = default);

    /// <summary>
    /// Every message carrying <paramref name="mark"/> in every selectable folder
    /// of the account (Trash and Junk skipped), newest first, at most
    /// <paramref name="limit"/>. Backs the sidebar's "Flagged" and "Priority"
    /// views, which show marks from all folders and accounts at once.
    /// </summary>
    Task<Result<List<Message>>> SearchMarkedAsync(Account account, string password,
        MailMark mark, int limit = 500, CancellationToken ct = default);

    /// <summary>
    /// The unread, flagged or priority messages of one folder, however old, newest
    /// first, at most <paramref name="limit"/>; Total counts them all. The mail list
    /// loads only the newest 200, so its filter pills ask here for the rest.
    /// </summary>
    Task<Result<(List<Message> Messages, int Total)>> ListFilteredAsync(Account account, string password,
        string folderFullPath, FolderFilter filter, int limit = 500, CancellationToken ct = default);

    /// <summary>
    /// The sender of the newest <paramref name="perFolderLimit"/> messages in
    /// every selectable folder (Trash, Junk, Sent, Drafts and Gmail's All Mail
    /// skipped), over one connection. Envelope only — no previews — so a whole
    /// mailbox is cheap. Feeds "Learn rules from my folders" (P2-1h).
    /// </summary>
    Task<Result<List<FolderSender>>> ListFolderSendersAsync(Account account, string password,
        int perFolderLimit = 500, CancellationToken ct = default);
}

/// <summary>What <see cref="IImapService.ListFilteredAsync"/> looks for.</summary>
public enum FolderFilter { Unread, Flagged, Priority }

/// <summary>One message's folder and sender, for rule learning.</summary>
public sealed record FolderSender(string FolderPath, string SenderName, string SenderEmail);
