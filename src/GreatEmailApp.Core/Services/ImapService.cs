// FILE: src/GreatEmailApp.Core/Services/ImapService.cs
// Created: 2026-04-29 | Revised: 2026-12-31 | Rev: 22
// Changed by: Claude Opus 5.6 on behalf of James Reed
// Rev 22: one signed-in Gmail connection is kept for new-mail checks, folders and emails (P1-17).
// Rev 21: opening a folder or an email closes without waiting for the log-out (FIX-2026-12-31-004).
// Rev 20: lists download each message's row once, then only ids and flags (FIX-2026-12-31-003).
// Rev 19: SearchMarkedAsync finds Unread too, for the all-unread views (P1-23).
// Rev 18: ListFilteredAsync: a folder's unread / flagged / priority mail of any age (FIX-2026-12-23-001).
// Rev 17: connects through ServerDialer: a hung connection is dialed again (FIX-2026-12-22-004).
// Rev 16: ListMessagesAsync also fetches References + Authentication-Results so
//         Map can set Message.IsReply / DkimSigned for the spam filter.
// Rev 15: ListFolderSendersAsync — senders of every folder over one connection (P2-1h).
//         EmptyFolderAsync(deleteSubfolders): Empty Trash removes the folders inside it.
// Rev 14: MoveManyAsync — selection / whole-folder moves over one connection (P1-12, P1-18).
// Rev 13: FetchBodiesAsync — prefetch bodies over one connection for instant preview (P1-17).
// Rev 12: no Sent copy where the server saves its own (Gmail, Outlook.com / Microsoft 365);
//         server search skips Gmail's All Mail / Starred / Important copies of a hit
//         already found in a real folder.
// Rev 11: AppendToSentAsync picks the Sent folder by name before \Sent special-use (KI-3).
// Rev 10: XOAUTH2 login for Microsoft / Google accounts (P3-4).
// Rev 9: MarkAllSeenAsync — whole-folder mark read in one connection.
// MailKit-backed IMAP. Single-shot operations: open → do → close, except Gmail reads (Rev 22). We do NOT
// hold a long-lived connection in Phase 2 — IDLE / push lands in Phase 5.

using MailKit;
using MailKit.Net.Imap;
using MailKit.Search;
using MailKit.Security;
using GreatEmailApp.Core.Auth;
using GreatEmailApp.Core.Models;
using MimeKit;

namespace GreatEmailApp.Core.Services;

public sealed class ImapService : IImapService
{
    private readonly IMailTokenSource? _tokens;

    /// <param name="tokens">Access tokens for OAuth accounts; null = password accounts only.</param>
    public ImapService(IMailTokenSource? tokens = null) => _tokens = tokens;

    public async Task<Result<bool>> TestConnectionAsync(Account account, string password, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex)
        {
            return Result.Fail<bool>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<List<Folder>>> ListFoldersAsync(Account account, string password, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var result = new List<Folder>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            // NOTE: many servers (Dovecot, fiksdit.com) place INBOX OUTSIDE the personal
            // namespace's subfolder tree — it sits at the root. Always include it explicitly.
            try
            {
                var inbox = client.Inbox;
                await inbox.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
                result.Add(new Folder
                {
                    Id = inbox.FullName,
                    Name = "Inbox",
                    AccountId = account.Id,
                    FullPath = inbox.FullName,
                    Special = Models.SpecialFolder.Inbox,
                    UnreadCount = inbox.Unread,
                    TotalCount = inbox.Count,
                    IsNested = false,
                });
                seen.Add(inbox.FullName);
            }
            catch { /* if INBOX is genuinely missing the recursion below will catch it */ }

            var personal = client.GetFolder(client.PersonalNamespaces[0]);
            await CollectFoldersTreeAsync(personal, result, account.Id, isNested: false, ct, seen);

            await client.DisconnectAsync(true, ct);
            return Result.Ok(result);
        }
        catch (Exception ex)
        {
            return Result.Fail<List<Folder>>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<List<Message>>> ListMessagesAsync(
        Account account, string password, string folderFullPath,
        int limit = 200, CancellationToken ct = default)
    {
        try
        {
            return Result.Ok(await ReadFolderAsync(account, password, folderFullPath, async folder =>
            {
                int total = folder.Count;
                if (total == 0) return new List<Message>();

                // §14 — fetch the most recent `limit` items by sequence number.
                int start = Math.Max(0, total - limit);
                var current = await folder.FetchAsync(start, -1, RowStateItems, ct);
                var rows = await FetchRowsAsync(folder, account.Id, current, ct);

                return rows
                    .OrderByDescending(r => r.Row.Date)
                    .Take(limit) // §14
                    .Select(r => Map(r.Row, r.State, account.Id, folderFullPath))
                    .ToList();
            }, ct));
        }
        catch (Exception ex)
        {
            return Result.Fail<List<Message>>(SanitizeError(ex), ex);
        }
    }

    /// <summary>Longer than any gap between new-mail checks at the usual settings.</summary>
    private readonly KeptConnections<ImapClient> _kept = new(TimeSpan.FromMinutes(10));

    /// <summary>A kept connection that doesn't open a folder in this time is taken for dead.</summary>
    private static readonly TimeSpan KeptAnswerLimit = TimeSpan.FromSeconds(12);

    /// <summary>
    /// Opens a folder read-only and runs <paramref name="read"/> on it. Gmail delays every
    /// command of a busy account, and signing in takes four, so its connection is kept and
    /// used again (P1-17). If the kept one fails, the read runs again on a new connection.
    /// </summary>
    private async Task<T> ReadFolderAsync<T>(Account account, string password, string folderFullPath,
        Func<IMailFolder, Task<T>> read, CancellationToken ct)
    {
        string? key = account.ImapHost.EndsWith(".gmail.com", StringComparison.OrdinalIgnoreCase)
            ? string.Join('\n', account.Id, account.ImapHost, account.ImapPort, account.Username, account.EmailAddress, account.AuthMethod, password)
            : null;

        if (key is not null && _kept.Take(key) is { } kept)
        {
            try
            {
                IMailFolder folder;
                using (var limit = CancellationTokenSource.CreateLinkedTokenSource(ct))
                {
                    limit.CancelAfter(KeptAnswerLimit);
                    folder = await kept.GetFolderAsync(folderFullPath, limit.Token);
                    await folder.OpenAsync(FolderAccess.ReadOnly, limit.Token);
                }
                var result = await read(folder);
                _ = KeepAsync(key, kept, folder);
                return result;
            }
            catch (Exception ex)
            {
                kept.Dispose();
                if (ct.IsCancellationRequested || ex is MessageNotFoundException) throw;
            }
        }

        var client = new ImapClient();
        bool keeping = false;
        try
        {
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folder = await GetFolderByPathAsync(client, folderFullPath, ct)
                ?? throw new FolderNotFoundException(folderFullPath);
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            var result = await read(folder);
            if (key is not null)
            {
                keeping = true;
                _ = KeepAsync(key, client, folder);
            }
            else await client.DisconnectAsync(false, ct); // the user is waiting: no log-out round trip
            return result;
        }
        finally { if (!keeping) client.Dispose(); }
    }

    /// <summary>
    /// Closes the folder, then keeps the connection. A folder that is opened anew reports the
    /// mail that arrived meanwhile; one left open might not. The caller doesn't wait for this.
    /// </summary>
    private async Task KeepAsync(string key, ImapClient client, IMailFolder folder)
    {
        try
        {
            using var limit = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await folder.CloseAsync(false, limit.Token).ConfigureAwait(false);
            _kept.Keep(key, client);
        }
        catch (Exception) { client.Dispose(); } // the next read signs in again
    }

    /// <summary>Everything a mail-list row and the spam filter need, without the body.</summary>
    private static FetchRequest ListRowRequest() => new(
        MessageSummaryItems.Envelope |
        MessageSummaryItems.Flags |
        MessageSummaryItems.UniqueId |
        MessageSummaryItems.PreviewText |
        MessageSummaryItems.BodyStructure)
    {
        // For the spam filter's fake-reply and unsigned-sender checks.
        Headers = new HeaderSet(new[] { "References", "Authentication-Results" }),
    };

    /// <summary>What can change on a message after it arrives; read fresh every time.</summary>
    private const MessageSummaryItems RowStateItems = MessageSummaryItems.UniqueId | MessageSummaryItems.Flags;

    private readonly MailRowCache<IMessageSummary> _rows = new();

    /// <summary>
    /// The list rows for messages whose ids and flags were just read
    /// (<paramref name="current"/>), downloading only those not seen before.
    /// </summary>
    private async Task<List<(IMessageSummary Row, IMessageSummary State)>> FetchRowsAsync(
        IMailFolder folder, string accountId, IList<IMessageSummary> current, CancellationToken ct)
    {
        var have = _rows.Get(accountId, folder.FullName, folder.UidValidity, current.Select(s => s.UniqueId.Id));
        // In batches, so a connection the server drops halfway keeps what it already got.
        foreach (var batch in current.Select(s => s.UniqueId).Where(u => !have.ContainsKey(u.Id))
                     .OrderByDescending(u => u.Id).Chunk(200))
        {
            var fetched = (await folder.FetchAsync(batch, ListRowRequest(), ct))
                .GroupBy(s => s.UniqueId.Id).ToDictionary(g => g.Key, g => g.Last());
            _rows.Add(accountId, folder.FullName, folder.UidValidity, fetched);
            foreach (var (uid, row) in fetched) have[uid] = row;
        }
        // A message deleted between the two reads has no row and is left out.
        return current.Where(s => have.ContainsKey(s.UniqueId.Id))
            .Select(s => (have[s.UniqueId.Id], s)).ToList();
    }

    private static SearchQuery QueryFor(MailMark mark) => mark switch
    {
        MailMark.Unread  => SearchQuery.NotSeen,
        MailMark.Flagged => SearchQuery.Flagged,
        _                => SearchQuery.HasKeyword(MailMarks.PriorityKeyword),
    };

    public async Task<Result<(List<Message> Messages, int Total)>> ListFilteredAsync(
        Account account, string password, string folderFullPath, MailMark filter,
        int limit = 500, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folder = await GetFolderByPathAsync(client, folderFullPath, ct);
            if (folder is null) return Result.Fail<(List<Message>, int)>($"Folder not found: {folderFullPath}");
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);

            var uids = await folder.SearchAsync(QueryFor(filter), ct);
            var newest = uids.OrderByDescending(u => u.Id).Take(limit).ToList(); // §14
            var messages = newest.Count == 0
                ? new List<Message>()
                : (await FetchRowsAsync(folder, account.Id, await folder.FetchAsync(newest, RowStateItems, ct), ct))
                    .OrderByDescending(r => r.Row.Date)
                    .Select(r => Map(r.Row, r.State, account.Id, folderFullPath))
                    .ToList();

            await client.DisconnectAsync(true, ct);
            return Result.Ok((messages, uids.Count));
        }
        catch (Exception ex) { return Result.Fail<(List<Message>, int)>(SanitizeError(ex), ex); }
    }

    public async Task<Result<bool>> SetSeenAsync(
        Account account, string password, string folderFullPath, uint uid, bool seen,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folder = await GetFolderByPathAsync(client, folderFullPath, ct);
            if (folder is null) return Result.Fail<bool>($"Folder not found: {folderFullPath}");
            await folder.OpenAsync(FolderAccess.ReadWrite, ct);

            var ids = new[] { new UniqueId(uid) };
            if (seen)
                await folder.AddFlagsAsync(ids, MessageFlags.Seen, silent: true, ct);
            else
                await folder.RemoveFlagsAsync(ids, MessageFlags.Seen, silent: true, ct);

            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex) { return Result.Fail<bool>(SanitizeError(ex), ex); }
    }

    public async Task<Result<int>> MarkAllSeenAsync(
        Account account, string password, string folderFullPath, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(folderFullPath)) return Result.Fail<int>("No folder.");
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folder = await GetFolderByPathAsync(client, folderFullPath, ct);
            if (folder is null) return Result.Fail<int>($"Folder not found: {folderFullPath}");
            await folder.OpenAsync(FolderAccess.ReadWrite, ct);

            // §14: no fixed limit here — the point is "all of them"; the work is
            // chunked (~500 per STORE) so one huge command never trips the server.
            var unseen = await folder.SearchAsync(MailKit.Search.SearchQuery.NotSeen, ct);
            foreach (var chunk in unseen.Chunk(500))
                await folder.AddFlagsAsync(chunk, MessageFlags.Seen, silent: true, ct);

            await client.DisconnectAsync(true, ct);
            return Result.Ok(unseen.Count);
        }
        catch (Exception ex) { return Result.Fail<int>(SanitizeError(ex), ex); }
    }

    public Task<Result<bool>> SetFlaggedAsync(
        Account account, string password, string folderFullPath, uint uid, bool flagged,
        CancellationToken ct = default)
        => SetMarkAsync(account, password, folderFullPath, uid, MailMark.Flagged, flagged, ct);

    public async Task<Result<List<string>>> SaveAttachmentsAsync(
        Account account, string password, string folderFullPath, uint uid, string destDir,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folder = await GetFolderByPathAsync(client, folderFullPath, ct);
            if (folder is null) return Result.Fail<List<string>>($"Folder not found: {folderFullPath}");
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);
            var msg = await folder.GetMessageAsync(new UniqueId(uid), ct);
            await client.DisconnectAsync(true, ct);

            Directory.CreateDirectory(destDir);
            var saved = new List<string>();
            int n = 0;
            foreach (var part in msg.Attachments)
            {
                n++;
                var name = part.ContentDisposition?.FileName ?? part.ContentType?.Name;
                if (string.IsNullOrWhiteSpace(name))
                    name = part is MessagePart ? $"attached-message-{n}.eml" : $"attachment-{n}";
                foreach (var bad in Path.GetInvalidFileNameChars()) name = name.Replace(bad, '_');

                // Same name twice in one message → "name (2).ext".
                var path = Path.Combine(destDir, name);
                for (int i = 2; File.Exists(path); i++)
                    path = Path.Combine(destDir, $"{Path.GetFileNameWithoutExtension(name)} ({i}){Path.GetExtension(name)}");

                await using (var fs = File.Create(path))
                {
                    if (part is MessagePart mp) await mp.Message.WriteToAsync(fs, ct);
                    else if (part is MimePart p && p.Content is not null) await p.Content.DecodeToAsync(fs, ct);
                }
                saved.Add(path);
            }
            return Result.Ok(saved);
        }
        catch (Exception ex) { return Result.Fail<List<string>>(SanitizeError(ex), ex); }
    }

    public async Task<Result<bool>> SetMarkAsync(
        Account account, string password, string folderFullPath, uint uid, MailMark mark, bool on,
        CancellationToken ct = default)
    {
        var res = await SetMarkBulkAsync(account, password, new[] { (folderFullPath, uid) }, mark, on, ct);
        return res switch
        {
            Result<int>.Ok => Result.Ok(true),
            Result<int>.Fail f => Result.Fail<bool>(f.Error, f.Inner),
            _ => Result.Fail<bool>("unknown result"),
        };
    }

    public async Task<Result<int>> SetMarkBulkAsync(
        Account account, string password, IReadOnlyList<(string FolderFullPath, uint Uid)> messages,
        MailMark mark, bool on, CancellationToken ct = default)
    {
        if (messages.Count == 0) return Result.Ok(0);
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            int changed = 0;
            foreach (var group in messages.GroupBy(m => m.FolderFullPath))
            {
                var folder = await GetFolderByPathAsync(client, group.Key, ct);
                if (folder is null) return Result.Fail<int>($"Folder not found: {group.Key}");
                await folder.OpenAsync(FolderAccess.ReadWrite, ct);

                var ids = group.Select(m => new UniqueId(m.Uid)).ToList();
                if (mark is MailMark.Flagged or MailMark.Unread)
                {
                    // Unread is the absence of \Seen, so it's set by removing the flag.
                    var flag = mark == MailMark.Flagged ? MessageFlags.Flagged : MessageFlags.Seen;
                    if (on == (mark == MailMark.Flagged)) await folder.AddFlagsAsync(ids, flag, silent: true, ct);
                    else await folder.RemoveFlagsAsync(ids, flag, silent: true, ct);
                }
                else
                {
                    var req = new StoreFlagsRequest(on ? StoreAction.Add : StoreAction.Remove,
                        new[] { MailMarks.PriorityKeyword }) { Silent = true };
                    await folder.StoreAsync(ids, req, ct);
                }
                changed += ids.Count;
                await folder.CloseAsync(false, ct);
            }

            await client.DisconnectAsync(true, ct);
            return Result.Ok(changed);
        }
        catch (Exception ex) { return Result.Fail<int>(SanitizeError(ex), ex); }
    }

    public async Task<Result<(int Moved, string Destination)>> MoveManyAsync(
        Account account, string password, string srcFolderFullPath, IReadOnlyList<uint>? uids,
        Models.SpecialFolder? dstSpecial, string? dstFolderFullPath, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            IMailFolder? dst = null;
            if (dstSpecial is { } special)
            {
                dst = TryGetSpecial(client, special) ?? await FindByNameAsync(client, special, ct);
                if (dst is null) return Result.Fail<(int, string)>($"No {special} folder found on this account.");
            }
            else if (!string.IsNullOrEmpty(dstFolderFullPath))
            {
                dst = await GetFolderByPathAsync(client, dstFolderFullPath, ct);
                if (dst is null) return Result.Fail<(int, string)>($"Destination folder not found: {dstFolderFullPath}");
            }
            else return Result.Fail<(int, string)>("No destination folder given.");

            var src = await GetFolderByPathAsync(client, srcFolderFullPath, ct);
            if (src is null) return Result.Fail<(int, string)>($"Source folder not found: {srcFolderFullPath}");
            if (string.Equals(src.FullName, dst.FullName, StringComparison.Ordinal))
                return Result.Ok((0, dst.FullName));

            await src.OpenAsync(FolderAccess.ReadWrite, ct);
            IList<UniqueId> all = uids is null
                ? await src.SearchAsync(SearchQuery.All, ct)
                : uids.Select(u => new UniqueId(u)).ToList();

            // NOTE: batches of 500 per rulebook §19 (bulk IMAP moves); one huge
            // UID set can time out on cPanel/Dovecot.
            int moved = 0;
            foreach (var batch in all.Chunk(500))
            {
                ct.ThrowIfCancellationRequested();
                await src.MoveToAsync(batch, dst, ct);
                moved += batch.Length;
            }
            await client.DisconnectAsync(true, ct);
            return Result.Ok((moved, dst.FullName));
        }
        catch (Exception ex) { return Result.Fail<(int, string)>(SanitizeError(ex), ex); }
    }

    public async Task<Result<bool>> MoveToFolderAsync(
        Account account, string password, string srcFolderFullPath, uint uid, string dstFolderFullPath,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var src = await GetFolderByPathAsync(client, srcFolderFullPath, ct);
            if (src is null) return Result.Fail<bool>($"Source folder not found: {srcFolderFullPath}");
            var dst = await GetFolderByPathAsync(client, dstFolderFullPath, ct);
            if (dst is null) return Result.Fail<bool>($"Destination folder not found: {dstFolderFullPath}");

            await src.OpenAsync(FolderAccess.ReadWrite, ct);
            await src.MoveToAsync(new UniqueId(uid), dst, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex) { return Result.Fail<bool>(SanitizeError(ex), ex); }
    }

    public async Task<Result<bool>> AppendToSentAsync(
        Account account, string password, MimeKit.MimeMessage message,
        CancellationToken ct = default)
    {
        // NOTE: Gmail and Outlook.com / Microsoft 365 put every message sent through
        // their SMTP server into Sent themselves; a second copy here shows twice
        // (Outlook.com) or collides with Gmail's own (2026-12-17, P3-4 prep).
        if (ServerSavesSentCopy(account)) return Result.Ok(true);

        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            // Name first, then \Sent special-use (KI-3). cPanel/Dovecot flags both
            // "Sent" and "Sent Messages" as \Sent, and the special-use lookup landed
            // on "Sent Messages" while Outlook and webmail file into "Sent". Gmail
            // has no top-level "Sent", so it still falls through to special-use.
            var sent = await FindByNameAsync(client, Models.SpecialFolder.Sent, ct)
                       ?? TryGetSpecial(client, Models.SpecialFolder.Sent);
            if (sent is null) return Result.Fail<bool>("No Sent folder found on this account.");

            await sent.OpenAsync(FolderAccess.ReadWrite, ct);
            await sent.AppendAsync(message, MessageFlags.Seen, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex) { return Result.Fail<bool>(SanitizeError(ex), ex); }
    }

    /// <summary>
    /// True when the account's SMTP server files sent mail in Sent by itself
    /// (Gmail, Outlook.com / Hotmail / Live, Microsoft 365), so the app must not
    /// append its own copy.
    /// </summary>
    public static bool ServerSavesSentCopy(Account account)
    {
        var host = (account.SmtpHost ?? "").Trim().TrimEnd('.').ToLowerInvariant();
        return host is "smtp.gmail.com" or "smtp.googlemail.com"
                    or "smtp-mail.outlook.com" or "smtp.office365.com" or "smtp.outlook.com";
    }

    public async Task<Result<string>> CreateFolderAsync(
        Account account, string password, string parentFullPath, string name,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(name))
                return Result.Fail<string>("Folder name is required.");

            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            // Empty parent path → root of the account's personal namespace.
            IMailFolder parent = string.IsNullOrEmpty(parentFullPath)
                ? client.GetFolder(client.PersonalNamespaces[0])
                : await client.GetFolderAsync(parentFullPath, ct);

            // isMessageFolder: true → child can hold messages (vs container-only).
            var created = await parent.CreateAsync(name, isMessageFolder: true, ct);
            await SubscribeQuietlyAsync(created, ct); // FIX-2026-11-25-002
            await client.DisconnectAsync(true, ct);
            return Result.Ok(created.FullName);
        }
        catch (Exception ex) { return Result.Fail<string>(SanitizeError(ex), ex); }
    }

    public async Task<Result<string>> RenameFolderAsync(
        Account account, string password, string folderFullPath, string newName,
        CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(newName))
                return Result.Fail<string>("New name is required.");

            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var folder = await client.GetFolderAsync(folderFullPath, ct);
            // RenameAsync(parent, name) — passing the existing parent keeps it in
            // place and only changes the leaf name.
            var parent = folder.ParentFolder;
            if (parent is null)
                return Result.Fail<string>("Cannot rename a root namespace folder.");

            await UnsubscribeQuietlyAsync(folder, ct);
            await folder.RenameAsync(parent, newName, ct);
            await SubscribeQuietlyAsync(folder, ct); // FIX-2026-11-25-002
            var newPath = folder.FullName; // MailKit updates this on success
            await client.DisconnectAsync(true, ct);
            return Result.Ok(newPath);
        }
        catch (Exception ex) { return Result.Fail<string>(SanitizeError(ex), ex); }
    }

    public async Task<Result<bool>> DeleteFolderAsync(
        Account account, string password, string folderFullPath,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var folder = await client.GetFolderAsync(folderFullPath, ct);
            // NOTE: many servers refuse DELETE on a folder with children. Surface
            // that verbatim via SanitizeError rather than recursing — the caller
            // already shows a confirm prompt, and silent recursive deletion would
            // be a footgun.
            if (folder.IsOpen) await folder.CloseAsync(expunge: false, ct);
            await UnsubscribeQuietlyAsync(folder, ct); // no dangling subscription
            await folder.DeleteAsync(ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex) { return Result.Fail<bool>(SanitizeError(ex), ex); }
    }

    public async Task<Result<int>> EmptyFolderAsync(
        Account account, string password, string folderFullPath,
        CancellationToken ct = default, bool deleteSubfolders = false)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var folder = await client.GetFolderAsync(folderFullPath, ct);
            int count = 0;

            // Empty Trash takes the folders inside it too (owner, 2026-12-21:
            // "the two folders that were in the trash stayed there"). Deepest
            // first: servers refuse to delete a folder that still has children.
            if (deleteSubfolders)
            {
                var nested = new List<IMailFolder>();
                await CollectSubfoldersAsync(folder, nested, ct);
                foreach (var sub in nested.OrderByDescending(f => f.FullName.Length))
                {
                    ct.ThrowIfCancellationRequested();
                    if ((sub.Attributes & (FolderAttributes.NoSelect | FolderAttributes.NonExistent)) == 0)
                    {
                        await sub.OpenAsync(FolderAccess.ReadWrite, ct);
                        count += await DeleteAllInOpenFolderAsync(sub, ct);
                        await sub.CloseAsync(expunge: false, ct);
                    }
                    await UnsubscribeQuietlyAsync(sub, ct);
                    await sub.DeleteAsync(ct);
                }
            }

            await folder.OpenAsync(FolderAccess.ReadWrite, ct);
            count += await DeleteAllInOpenFolderAsync(folder, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(count);
        }
        catch (Exception ex) { return Result.Fail<int>(SanitizeError(ex), ex); }
    }

    private static async Task<int> DeleteAllInOpenFolderAsync(IMailFolder folder, CancellationToken ct)
    {
        var uids = await folder.SearchAsync(SearchQuery.All, ct);
        if (uids.Count == 0) return 0;
        await folder.AddFlagsAsync(uids, MessageFlags.Deleted, silent: true, ct);
        await folder.ExpungeAsync(ct);
        return uids.Count;
    }

    private static async Task CollectSubfoldersAsync(IMailFolder parent, List<IMailFolder> output, CancellationToken ct)
    {
        foreach (var c in await parent.GetSubfoldersAsync(false, ct))
        {
            output.Add(c);
            await CollectSubfoldersAsync(c, output, ct);
        }
    }

    public async Task<Result<bool>> DeletePermanentlyAsync(
        Account account, string password, string folderFullPath, uint uid,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var folder = await client.GetFolderAsync(folderFullPath, ct);
            await folder.OpenAsync(FolderAccess.ReadWrite, ct);

            var ids = new[] { new UniqueId(uid) };
            await folder.AddFlagsAsync(ids, MessageFlags.Deleted, silent: true, ct);

            // UID EXPUNGE removes only this message. Without UIDPLUS, a plain
            // EXPUNGE would also purge anything another client had flagged
            // \Deleted but not yet expunged — so in that case we leave the flag
            // set and close with expunge:false; the server/next client purges it.
            if (client.Capabilities.HasFlag(ImapCapabilities.UidPlus))
                await folder.ExpungeAsync(ids, ct);

            await folder.CloseAsync(expunge: false, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(true);
        }
        catch (Exception ex) { return Result.Fail<bool>(SanitizeError(ex), ex); }
    }

    public async Task<Result<string>> MoveToNamedPathAsync(
        Account account, string password, string srcFolderFullPath, uint uid,
        IReadOnlyList<string> pathSegments, bool createIfMissing,
        CancellationToken ct = default)
    {
        try
        {
            if (pathSegments.Count == 0)
                return Result.Fail<string>("Destination folder path is empty.");

            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            // Start at the personal namespace root (INBOX on Dovecot/InMotion,
            // "" elsewhere) and walk/create each segment by display name.
            IMailFolder current = client.GetFolder(client.PersonalNamespaces[0]);
            foreach (var seg in pathSegments)
            {
                var subs = await current.GetSubfoldersAsync(false, ct);
                var next = subs.FirstOrDefault(f => string.Equals(f.Name, seg, StringComparison.OrdinalIgnoreCase));
                if (next is null)
                {
                    if (!createIfMissing)
                        return Result.Fail<string>($"Folder not found: {string.Join("/", pathSegments)}");
                    next = await current.CreateAsync(seg, isMessageFolder: true, ct);
                    await SubscribeQuietlyAsync(next, ct);
                }
                current = next;
            }
            // FIX-2026-11-25-002: re-subscribe the destination on every move, so
            // a folder left unsubscribed (jreed@'s TGEA was) heals itself and
            // shows in Outlook / webmail, which list only subscribed folders.
            await SubscribeQuietlyAsync(current, ct);

            var src = await GetFolderByPathAsync(client, srcFolderFullPath, ct);
            if (src is null) return Result.Fail<string>($"Source folder not found: {srcFolderFullPath}");
            await src.OpenAsync(FolderAccess.ReadWrite, ct);
            await src.MoveToAsync(new UniqueId(uid), current, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(current.FullName);
        }
        catch (Exception ex) { return Result.Fail<string>(SanitizeError(ex), ex); }
    }

    public async Task<Result<string>> MoveToSpecialAsync(
        Account account, string password, string srcFolderFullPath, uint uid,
        Models.SpecialFolder dst, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            // Find the destination folder by IMAP \Special-Use, with a fallback
            // to common name patterns since not every server flags them.
            IMailFolder? dstFolder = TryGetSpecial(client, dst);
            dstFolder ??= await FindByNameAsync(client, dst, ct);
            if (dstFolder is null)
                return Result.Fail<string>($"No {dst} folder found on this account.");

            var src = await GetFolderByPathAsync(client, srcFolderFullPath, ct);
            if (src is null) return Result.Fail<string>($"Source folder not found: {srcFolderFullPath}");

            await src.OpenAsync(FolderAccess.ReadWrite, ct);
            await src.MoveToAsync(new UniqueId(uid), dstFolder, ct);
            await client.DisconnectAsync(true, ct);
            return Result.Ok(dstFolder.FullName);
        }
        catch (Exception ex) { return Result.Fail<string>(SanitizeError(ex), ex); }
    }

    /// <summary>
    /// FIX-2026-11-25-002: Outlook and webmail (Roundcube) show only SUBSCRIBED
    /// folders, so a folder this app creates must be subscribed or it exists on
    /// the server but is invisible everywhere except this app. Best-effort: a
    /// refused SUBSCRIBE must not fail the create/move that called it.
    /// </summary>
    private static async Task SubscribeQuietlyAsync(IMailFolder folder, CancellationToken ct)
    {
        try { await folder.SubscribeAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Console.Error.WriteLine($"[ImapService.Subscribe] {folder.FullName}: {ex.Message}"); }
    }

    private static async Task UnsubscribeQuietlyAsync(IMailFolder folder, CancellationToken ct)
    {
        try { await folder.UnsubscribeAsync(ct); }
        catch (Exception ex) when (ex is not OperationCanceledException)
        { Console.Error.WriteLine($"[ImapService.Unsubscribe] {folder.FullName}: {ex.Message}"); }
    }

    private static IMailFolder? TryGetSpecial(ImapClient client, Models.SpecialFolder s)
    {
        try
        {
            return s switch
            {
                // INBOX is always present and addressable directly — no \Special-Use
                // flag needed. Lets "Not spam" move a message back out of Junk.
                Models.SpecialFolder.Inbox   => client.Inbox,
                Models.SpecialFolder.Archive => client.GetFolder(MailKit.SpecialFolder.Archive),
                Models.SpecialFolder.Drafts  => client.GetFolder(MailKit.SpecialFolder.Drafts),
                Models.SpecialFolder.Sent    => client.GetFolder(MailKit.SpecialFolder.Sent),
                Models.SpecialFolder.Junk    => client.GetFolder(MailKit.SpecialFolder.Junk),
                Models.SpecialFolder.Deleted => client.GetFolder(MailKit.SpecialFolder.Trash),
                _ => null,
            };
        }
        catch { return null; }
    }

    private static async Task<IMailFolder?> FindByNameAsync(
        ImapClient client, Models.SpecialFolder s, CancellationToken ct)
    {
        var personal = client.GetFolder(client.PersonalNamespaces[0]);
        var candidates = s switch
        {
            Models.SpecialFolder.Archive => new[] { "Archive", "Archives", "All Mail" },
            Models.SpecialFolder.Drafts  => new[] { "Drafts" },
            Models.SpecialFolder.Sent    => new[] { "Sent", "Sent Items", "Sent Messages" },
            Models.SpecialFolder.Junk    => new[] { "Junk", "Spam", "Junk Email" },
            Models.SpecialFolder.Deleted => new[] { "Trash", "Deleted", "Deleted Items", "Deleted Messages" },
            _ => Array.Empty<string>(),
        };

        var children = await personal.GetSubfoldersAsync(false, ct);
        foreach (var name in candidates)
        {
            var match = children.FirstOrDefault(c => c.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
            if (match is not null) return match;
        }
        return null;
    }

    public async Task<Result<Dictionary<uint, (string PlainText, string Html)>>> FetchBodiesAsync(
        Account account, string password, string folderFullPath,
        IReadOnlyList<uint> uids, long maxBytes, CancellationToken ct = default)
    {
        var got = new Dictionary<uint, (string PlainText, string Html)>();
        if (uids.Count == 0) return Result.Ok(got);
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            var folder = await GetFolderByPathAsync(client, folderFullPath, ct);
            if (folder is null)
            {
                await client.DisconnectAsync(true, ct);
                return Result.Fail<Dictionary<uint, (string, string)>>($"Folder not found: {folderFullPath}");
            }
            await folder.OpenAsync(FolderAccess.ReadOnly, ct);

            // Sizes first, so one email with a 20 MB attachment can't hold up the rest.
            var sizes = await folder.FetchAsync(uids.Select(u => new UniqueId(u)).ToList(),
                MessageSummaryItems.UniqueId | MessageSummaryItems.Size, ct);
            var wanted = sizes.Where(s => (s.Size ?? 0) <= maxBytes).Select(s => s.UniqueId).ToHashSet();

            foreach (var uid in uids)   // caller's order: newest first
            {
                ct.ThrowIfCancellationRequested();
                var id = new UniqueId(uid);
                if (!wanted.Contains(id)) continue;
                try
                {
                    // GetMessageAsync fetches BODY.PEEK[]: the email stays unread.
                    var msg = await folder.GetMessageAsync(id, ct);
                    got[uid] = (msg.TextBody ?? "", msg.HtmlBody ?? "");
                }
                catch (MessageNotFoundException) { /* deleted meanwhile */ }
            }

            await client.DisconnectAsync(true, ct);
            return Result.Ok(got);
        }
        catch (Exception ex)
        {
            if (got.Count > 0 && ex is not OperationCanceledException) return Result.Ok(got);
            return Result.Fail<Dictionary<uint, (string, string)>>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<(string PlainText, string Html)>> FetchBodyAsync(
        Account account, string password, string folderFullPath, uint uid,
        CancellationToken ct = default)
    {
        try
        {
            return Result.Ok(await ReadFolderAsync(account, password, folderFullPath, async folder =>
            {
                var msg = await folder.GetMessageAsync(new UniqueId(uid), ct);
                return (msg.TextBody ?? "", msg.HtmlBody ?? "");
            }, ct));
        }
        catch (Exception ex)
        {
            return Result.Fail<(string, string)>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<List<Message>>> SearchAccountAsync(
        Account account, string password, string query, int limit = 200,
        CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);

            // Match Outlook's basic-search semantics: substring on From OR
            // Subject. From-header substring covers both display name and
            // address ("Doug Miller <doug@exioacquire.com>" matches "exio"
            // or "Doug"). MailKit translates these to IMAP SEARCH FROM /
            // SUBJECT terms; servers handle the heavy lifting.
            var imapQuery = SearchQuery.FromContains(query)
                .Or(SearchQuery.SubjectContains(query));
            return Result.Ok(await SearchAllFoldersAsync(client, account, imapQuery,
                perFolderCap: 50, limit, skip: null, ct));
        }
        catch (Exception ex)
        {
            return Result.Fail<List<Message>>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<List<Message>>> SearchMarkedAsync(
        Account account, string password, MailMark mark, int limit = 500, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            // Marked mail is a short list by nature, so no per-folder cap;
            // a marked message that was later deleted or junked stays out.
            return Result.Ok(await SearchAllFoldersAsync(client, account, QueryFor(mark), perFolderCap: limit, limit,
                skip: f => mark == MailMark.Unread
                    ? (f.Attributes & (FolderAttributes.Trash | FolderAttributes.Junk | FolderAttributes.Sent | FolderAttributes.Drafts)) != 0
                        || MailMarks.HiddenFromUnread(f.FullName)
                    : (f.Attributes & (FolderAttributes.Trash | FolderAttributes.Junk)) != 0,
                ct));
        }
        catch (Exception ex)
        {
            return Result.Fail<List<Message>>(SanitizeError(ex), ex);
        }
    }

    public async Task<Result<List<FolderSender>>> ListFolderSendersAsync(
        Account account, string password, int perFolderLimit = 500, CancellationToken ct = default)
    {
        try
        {
            using var client = new ImapClient();
            await ConnectAndAuthenticateAsync(client, account, password, ct);
            var folders = new List<IMailFolder>();
            try { folders.Add(client.Inbox); } catch { /* edge case */ }
            try { await CollectSelectableFoldersAsync(client.GetFolder(client.PersonalNamespaces[0]), folders, ct); }
            catch { /* namespace unavailable: INBOX only */ }

            const FolderAttributes Skip = FolderAttributes.Trash | FolderAttributes.Junk | FolderAttributes.Sent
                                          | FolderAttributes.Drafts | FolderAttributes.All
                                          | FolderAttributes.Flagged | FolderAttributes.Important;
            var result = new List<FolderSender>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var folder in folders)
            {
                ct.ThrowIfCancellationRequested();
                if ((folder.Attributes & Skip) != 0 || !seen.Add(folder.FullName)) continue;
                try
                {
                    await folder.OpenAsync(FolderAccess.ReadOnly, ct);
                    var total = folder.Count;
                    if (total == 0) continue;
                    var start = Math.Max(0, total - perFolderLimit); // §14
                    var summaries = await folder.FetchAsync(start, -1, MessageSummaryItems.Envelope, ct);
                    foreach (var s in summaries)
                    {
                        var from = s.Envelope?.From?.Mailboxes.FirstOrDefault();
                        if (from is null || string.IsNullOrWhiteSpace(from.Address)) continue;
                        result.Add(new FolderSender(folder.FullName, from.Name ?? "", from.Address.Trim().ToLowerInvariant()));
                    }
                }
                catch (OperationCanceledException) { throw; }
                catch { /* one unreadable folder must not stop the scan */ }
            }
            await client.DisconnectAsync(true, ct);
            return Result.Ok(result);
        }
        catch (Exception ex)
        {
            return Result.Fail<List<FolderSender>>(SanitizeError(ex), ex);
        }
    }

    /// <summary>
    /// Run one IMAP SEARCH in every selectable folder of a connected client and
    /// return the hits newest-first. Disconnects the client when done.
    /// </summary>
    private async Task<List<Message>> SearchAllFoldersAsync(ImapClient client, Account account,
        SearchQuery imapQuery, int perFolderCap, int limit, Func<IMailFolder, bool>? skip, CancellationToken ct)
    {
        {
            // Gather every selectable folder. INBOX sits outside the personal
            // namespace on many servers (Dovecot, fiksdit.com) — include it
            // explicitly. Skip non-selectable container folders.
            var foldersToSearch = new List<IMailFolder>();
            try { foldersToSearch.Add(client.Inbox); } catch { /* edge case */ }
            try
            {
                var personal = client.GetFolder(client.PersonalNamespaces[0]);
                await CollectSelectableFoldersAsync(personal, foldersToSearch, ct);
            }
            catch { /* if namespace unavailable, fall back to INBOX-only */ }

            // Gmail's All Mail / Starred / Important (\All, \Flagged, \Important)
            // hold copies of mail that also sits in Inbox or a label. Search them
            // last and drop a hit whose Message-ID a real folder already returned,
            // so each email shows once. Mail only in All Mail (archived) still shows.
            const FolderAttributes VirtualCopies =
                FolderAttributes.All | FolderAttributes.Flagged | FolderAttributes.Important;
            foldersToSearch = foldersToSearch
                .OrderBy(f => (f.Attributes & VirtualCopies) != 0 ? 1 : 0)
                .ToList();
            var seenMessageIds = new HashSet<string>(StringComparer.Ordinal);

            var results = new List<Message>();
            var seenKeys = new HashSet<string>();
            foreach (var folder in foldersToSearch)
            {
                bool virtualCopies = (folder.Attributes & VirtualCopies) != 0;
                ct.ThrowIfCancellationRequested();
                if (skip?.Invoke(folder) == true) continue;
                try
                {
                    await folder.OpenAsync(FolderAccess.ReadOnly, ct);
                    var uids = await folder.SearchAsync(imapQuery, ct);
                    if (uids.Count > 0)
                    {
                        // Cap per-folder so one noisy folder (newsletters etc.)
                        // can't dominate the result set. Take newest UIDs.
                        var top = uids.OrderByDescending(u => u.Id).Take(perFolderCap).ToList();
                        var rows = await FetchRowsAsync(folder, account.Id,
                            await folder.FetchAsync(top, RowStateItems, ct), ct);
                        foreach (var (s, state) in rows)
                        {
                            // Dedupe across folders by (folder|uid). GMail-style
                            // virtual folders can return the same Message-ID
                            // from multiple labels; the (folder,uid) key keeps
                            // each occurrence distinct from the user's POV.
                            var key = folder.FullName + "|" + s.UniqueId.Id;
                            var messageId = s.Envelope?.MessageId;
                            if (virtualCopies && !string.IsNullOrEmpty(messageId)
                                && seenMessageIds.Contains(messageId))
                                continue;
                            if (seenKeys.Add(key))
                            {
                                results.Add(Map(s, state, account.Id, folder.FullName));
                                if (!string.IsNullOrEmpty(messageId)) seenMessageIds.Add(messageId);
                            }
                        }
                    }
                    if (folder.IsOpen)
                        await folder.CloseAsync(false, ct);
                }
                catch (Exception ex) when (ex is not OperationCanceledException)
                {
                    // Folder may be unopenable (\NoSelect that slipped through,
                    // permission denied, etc.). Skip — never let one bad folder
                    // sink the whole search.
                }

                if (results.Count >= limit) break;
            }

            await client.DisconnectAsync(true, ct);

            return results
                .OrderByDescending(m => m.SentAt ?? DateTimeOffset.MinValue)
                .Take(limit)
                .ToList();
        }
    }

    private static async Task CollectSelectableFoldersAsync(
        IMailFolder parent, List<IMailFolder> output, CancellationToken ct)
    {
        var children = await parent.GetSubfoldersAsync(false, ct);
        foreach (var c in children)
        {
            if ((c.Attributes & FolderAttributes.NonExistent) != 0) continue;
            if ((c.Attributes & FolderAttributes.NoSelect) == 0)
                output.Add(c);
            if ((c.Attributes & FolderAttributes.HasChildren) != 0)
                await CollectSelectableFoldersAsync(c, output, ct);
        }
    }

    // ─── helpers ──────────────────────────────────────────────────────

    private async Task ConnectAndAuthenticateAsync(
        ImapClient client, Account account, string password, CancellationToken ct)
    {
        var options = account.ImapEncryption switch
        {
            MailEncryption.SslTls   => SecureSocketOptions.SslOnConnect,
            MailEncryption.StartTls => SecureSocketOptions.StartTls,
            MailEncryption.None     => SecureSocketOptions.None,
            _                       => SecureSocketOptions.Auto,
        };

        var socket = await ServerDialer.DialAsync(account.ImapHost, account.ImapPort, ct);
        await client.ConnectAsync(socket, account.ImapHost, account.ImapPort, options, ct);
        if (MailAuthMethod.IsOAuth(account.AuthMethod))
        {
            // "password" is only the Credential Manager marker here.
            var token = await MailAuthMethod.RequireAccessTokenAsync(_tokens, account, ct);
            var user = string.IsNullOrWhiteSpace(account.Username) ? account.EmailAddress : account.Username;
            try
            {
                await client.AuthenticateAsync(new SaslMechanismOAuth2(user, token), ct);
            }
            catch (AuthenticationException)
            {
                // The generic "check your username and password" would mislead here.
                throw new System.Security.Authentication.AuthenticationException(
                    $"The mail server refused the {MailAuthMethod.ProviderName(account.AuthMethod)} sign-in for {account.EmailAddress}. " +
                    "Make sure IMAP is turned on for this mailbox, then try signing in again.");
            }
            return;
        }
        await client.AuthenticateAsync(account.Username, password, ct);
    }

    /// <summary>
    /// Recursively walks the IMAP folder tree, returning a hierarchical list:
    /// each folder's Children populated with its sub-folders. NoSelect parents
    /// are skipped but their children are flattened up to the next selectable
    /// ancestor.
    /// </summary>
    private static async Task CollectFoldersTreeAsync(
        IMailFolder parent, List<Folder> outList, string accountId, bool isNested,
        CancellationToken ct, HashSet<string> seen)
    {
        var children = await parent.GetSubfoldersAsync(false, ct);
        foreach (var c in children)
        {
            if (seen.Contains(c.FullName)) continue;
            if ((c.Attributes & FolderAttributes.NonExistent) != 0) continue;

            // Non-selectable container: skip the node itself, but keep walking
            // its children so they show up under whatever real parent we last had.
            if ((c.Attributes & FolderAttributes.NoSelect) != 0)
            {
                if ((c.Attributes & FolderAttributes.HasChildren) != 0)
                    await CollectFoldersTreeAsync(c, outList, accountId, isNested, ct, seen);
                continue;
            }

            try
            {
                await c.StatusAsync(StatusItems.Count | StatusItems.Unread, ct);
            }
            catch { /* status fetch is best-effort */ }

            var f = new Folder
            {
                Id = c.FullName,
                Name = c.Name,
                AccountId = accountId,
                FullPath = c.FullName,
                Special = MapSpecial(c),
                UnreadCount = c.Unread,
                TotalCount = c.Count,
                IsNested = isNested,
            };
            outList.Add(f);
            seen.Add(c.FullName);

            if ((c.Attributes & FolderAttributes.HasChildren) != 0)
            {
                await CollectFoldersTreeAsync(c, f.Children, accountId, isNested: true, ct, seen);
            }
        }
    }

    private static GreatEmailApp.Core.Models.SpecialFolder MapSpecial(IMailFolder f)
    {
        if ((f.Attributes & FolderAttributes.Inbox)   != 0) return Models.SpecialFolder.Inbox;
        if ((f.Attributes & FolderAttributes.Drafts)  != 0) return Models.SpecialFolder.Drafts;
        if ((f.Attributes & FolderAttributes.Sent)    != 0) return Models.SpecialFolder.Sent;
        if ((f.Attributes & FolderAttributes.Trash)   != 0) return Models.SpecialFolder.Deleted;
        if ((f.Attributes & FolderAttributes.Junk)    != 0) return Models.SpecialFolder.Junk;
        if ((f.Attributes & FolderAttributes.Archive) != 0) return Models.SpecialFolder.Archive;

        // Some servers (Dovecot defaults among them) don't set IMAP \Special-Use flags;
        // fall back to name matching for the obvious cases.
        return f.Name.ToLowerInvariant() switch
        {
            "inbox"           => Models.SpecialFolder.Inbox,
            "drafts"          => Models.SpecialFolder.Drafts,
            "sent" or "sent items" or "sent messages" => Models.SpecialFolder.Sent,
            "trash" or "deleted" or "deleted items"   => Models.SpecialFolder.Deleted,
            "junk" or "spam"  => Models.SpecialFolder.Junk,
            "archive"         => Models.SpecialFolder.Archive,
            _                 => Models.SpecialFolder.None,
        };
    }

    private static async Task<IMailFolder?> GetFolderByPathAsync(ImapClient client, string fullPath, CancellationToken ct)
    {
        try
        {
            return await client.GetFolderAsync(fullPath, ct);
        }
        catch (FolderNotFoundException)
        {
            // Try INBOX as a fallback so the UI can recover from stale paths.
            return client.Inbox;
        }
    }

    /// <param name="s">The row, perhaps downloaded earlier.</param>
    /// <param name="state">The same message's flags as they are now.</param>
    private static Message Map(IMessageSummary s, IMessageSummary state, string accountId, string folderPath)
    {
        var env = s.Envelope;
        var from = env?.From?.Mailboxes?.FirstOrDefault();
        var senderName  = from?.Name ?? from?.Address ?? "(unknown)";
        var senderEmail = from?.Address ?? "";

        var initials = MakeInitials(senderName);
        var color = ColorForString(senderEmail.Length > 0 ? senderEmail : senderName);

        var date = s.Date != default ? s.Date.LocalDateTime : DateTime.Now;
        var time = FormatShortTime(date);
        var fullTime = date.ToString("ddd, MMM d, yyyy, h:mm tt");
        var group = GroupFor(date);

        var to = string.Join(", ", env?.To?.Mailboxes?.Select(m => m.Address) ?? Array.Empty<string>());

        bool unread = (state.Flags & MessageFlags.Seen) == 0;
        bool flagged = (state.Flags & MessageFlags.Flagged) != 0;
        bool answered = (state.Flags & MessageFlags.Answered) != 0;

        var msg = new Message
        {
            Id = s.UniqueId.ToString(),
            AccountId = accountId,
            FolderId = folderPath,
            Group = group,
            Sender = senderName,
            SenderEmail = senderEmail,
            Avatar = initials,
            Color = color,
            Subject = env?.Subject ?? "(no subject)",
            Preview = s.PreviewText ?? "",
            Time = time,
            FullTime = fullTime,
            // Source of truth for chronological ordering. Cache reads/writes
            // pivot on this — FullTime is just a render-time string.
            SentAt = s.Date != default ? s.Date : null,
            Unread = unread,
            Flagged = flagged,
            Priority = state.Keywords?.Any(k => string.Equals(k, MailMarks.PriorityKeyword, StringComparison.OrdinalIgnoreCase)) == true,
            Important = false,
            To = to,
            // Names for the mail list's "To: …" line on mail the user sent.
            ToNames = string.Join(", ", env?.To?.Mailboxes?.Select(m =>
                string.IsNullOrWhiteSpace(m.Name) ? m.Address : m.Name) ?? Array.Empty<string>()),
            Cc = string.Join(", ", env?.Cc?.Mailboxes?.Select(m => m.Address) ?? Array.Empty<string>()),
        };

        if (s.Headers is { } headers)
        {
            msg.IsReply = IsRealReply(env?.InReplyTo, headers[HeaderId.References], senderEmail);
            msg.DkimSigned = DkimResult(headers);
        }

        // Mark attachments (only metadata, not the body).
        if (s.Attachments != null)
        {
            foreach (var a in s.Attachments)
            {
                var name = a.FileName ?? "attachment";
                var ext = Path.GetExtension(name).TrimStart('.').ToUpperInvariant();
                var size = FormatSize((long)a.Octets);
                msg.Attachments.Add(new Attachment
                {
                    Name = name,
                    Size = size,
                    Extension = string.IsNullOrEmpty(ext) ? "FILE" : ext,
                    Color = ColorForString(ext),
                });
            }
        }

        return msg;
    }

    /// <summary>
    /// True when In-Reply-To / References point at a message from someone other
    /// than the sender. Cold-pitch "follow-ups" reply only to the sender's own
    /// earlier pitch (every id at their domain), so they don't count as replies.
    /// </summary>
    internal static bool IsRealReply(string? inReplyTo, string? references, string senderEmail)
    {
        var at = senderEmail.LastIndexOf('@');
        var domain = at >= 0 ? senderEmail[(at + 1)..].Trim().ToLowerInvariant() : "";
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(
                     $"{inReplyTo} {references}", @"<?[^<>\s@]+@([^<>\s]+?)>?(?=\s|$)"))
        {
            var idDomain = m.Groups[1].Value.Trim().TrimEnd('>').ToLowerInvariant();
            if (domain.Length == 0 || (idDomain != domain && !idDomain.EndsWith("." + domain, StringComparison.Ordinal)))
                return true;
        }
        return false;
    }

    /// <summary>
    /// DKIM outcome from Authentication-Results: true if any says dkim=pass,
    /// false if one says dkim=none (not signed) and none passed, else null.
    /// </summary>
    internal static bool? DkimResult(HeaderList headers)
    {
        bool none = false;
        foreach (var h in headers)
        {
            if (!h.Field.Equals("Authentication-Results", StringComparison.OrdinalIgnoreCase)) continue;
            var v = h.Value ?? "";
            if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\bdkim\s*=\s*pass\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                return true;
            if (System.Text.RegularExpressions.Regex.IsMatch(v, @"\bdkim\s*=\s*none\b", System.Text.RegularExpressions.RegexOptions.IgnoreCase))
                none = true;
        }
        return none ? false : null;
    }

    private static string FormatShortTime(DateTime d)
    {
        var now = DateTime.Now;
        if (d.Date == now.Date) return d.ToString("h:mm tt");
        if (d.Date == now.Date.AddDays(-1)) return "Yesterday";
        if (d > now.AddDays(-7)) return d.ToString("ddd");
        return d.ToString("MMM d");
    }

    private static string GroupFor(DateTime d)
    {
        var now = DateTime.Now;
        if (d.Date == now.Date) return "Today";
        if (d.Date == now.Date.AddDays(-1)) return "Yesterday";
        if (d > now.AddDays(-7)) return "Last Week";
        if (d > now.AddDays(-30)) return "Earlier This Month";
        return d.ToString("MMMM yyyy");
    }

    private static string FormatSize(long bytes)
    {
        if (bytes <= 0) return "";
        if (bytes < 1024) return $"{bytes} B";
        if (bytes < 1024 * 1024) return $"{bytes / 1024.0:0.#} KB";
        return $"{bytes / (1024.0 * 1024.0):0.#} MB";
    }

    private static string MakeInitials(string name) => Monogram.From(name);

    // Stable hash → palette. Keeps the same sender always the same color.
    private static readonly string[] Palette = new[]
    {
        "#3A6FF8", "#14a37f", "#8a5cf5", "#d29014",
        "#d4406b", "#0ea5e9", "#f43f5e", "#22c55e",
    };
    private static string ColorForString(string s)
    {
        if (string.IsNullOrEmpty(s)) return Palette[0];
        unchecked
        {
            int h = 23;
            foreach (var c in s) h = h * 31 + c;
            return Palette[Math.Abs(h) % Palette.Length];
        }
    }

    private static string SanitizeError(Exception ex)
    {
        // Strip server-banner noise; never leak credentials in messages.
        // NOTE: rulebook §11 requires user-friendly messages, no stack traces in UI.
        return ex switch
        {
            AuthenticationException => "Authentication failed. Check your username and password.",
            SslHandshakeException   => "Could not establish a secure (TLS) connection.",
            ImapProtocolException   => "The IMAP server returned an unexpected response.",
            System.Net.Sockets.SocketException => "Could not reach the server. Check the host name and port.",
            TimeoutException        => "Connection timed out.",
            OperationCanceledException => "Cancelled.",
            _                       => ex.Message,
        };
    }
}
