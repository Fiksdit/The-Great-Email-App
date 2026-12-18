// FILE: src/GreatEmailApp.Core/Search/SqliteMessageCache.cs
// Created: 2026-04-30 | Revised: 2026-12-18 | Rev: 6
// Changed by: Claude Opus 5.5 on behalf of James Reed
// Rev 6: self-repair (FIX-2026-12-18-002). A damaged cache.db made every search
//        fail silently. InitAsync runs quick_check and, like SearchAsync on a
//        corruption error, moves the damaged file aside and starts a fresh one —
//        it's only a cache; the mail server has everything. Dropped shared-cache
//        mode (SQLite recommends against it).
// Rev 5: message_bodies — saved plain + HTML bodies for instant preview (P1-17).
//        A separate table, so big HTML never goes through the FTS triggers;
//        a trigger drops a body when its envelope row is deleted (prune/move).
//
// SQLite-backed message envelope + body cache, with FTS5 for search.
// Schema:
//   messages(account_id, account_email, folder_path, uid, sender, sender_email,
//            subject, preview, body_plain, sent_at, has_attachments, unread,
//            indexed_at, PRIMARY KEY(account_id, folder_path, uid))
//   messages_fts (FTS5 virtual table over sender+subject+preview+body_plain,
//                 with content='messages' for external-content storage)
//
// We use external-content FTS5 + manual sync (INSERT/DELETE on triggers) so
// the row content lives once in `messages` and FTS just indexes it. Saves
// disk and avoids out-of-date FTS rows when envelopes get re-upserted.

using GreatEmailApp.Core.Models;
using GreatEmailApp.Core.Services;
using GreatEmailApp.Core.Storage;
using Microsoft.Data.Sqlite;

namespace GreatEmailApp.Core.Search;

public sealed class SqliteMessageCache : IMessageCache
{
    public const string SearchIndexRebuiltMessage =
        "The saved copy of your mail was damaged, so it has been reset. Search fills up again as you open folders. Until then, search the server below.";

    private readonly string _connStr;
    private readonly SemaphoreSlim _writeGate = new(1, 1);

    /// <param name="dbPath">Database file; default the app's cache.db (tests pass a temp file).</param>
    public SqliteMessageCache(string? dbPath = null)
    {
        AppPaths.EnsureRoot();
        _dbPath = dbPath ?? AppPaths.CacheDb;
        _connStr = new SqliteConnectionStringBuilder
        {
            DataSource = _dbPath,
            Mode = SqliteOpenMode.ReadWriteCreate,
        }.ToString();
    }

    private readonly string _dbPath;

    /// <summary>When the cache was last found damaged and replaced (null = never, this run).</summary>
    public DateTimeOffset? RebuiltAt { get; private set; }

    public async Task InitAsync(CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (!await IsHealthyAsync(ct).ConfigureAwait(false))
                MoveDamagedFilesAside();
            await CreateSchemaAsync(ct).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    // --- Damage detection / repair ---------------------------------------- //

    /// <summary>SQLITE_CORRUPT (11) or SQLITE_NOTADB (26).</summary>
    internal static bool IsCorruption(Exception ex) =>
        ex is SqliteException se && (se.SqliteErrorCode == 11 || se.SqliteErrorCode == 26);

    private async Task<bool> IsHealthyAsync(CancellationToken ct)
    {
        if (!File.Exists(_dbPath)) return true;
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "PRAGMA quick_check;";
            var first = (await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false)) as string;
            return string.Equals(first, "ok", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (IsCorruption(ex))
        {
            return false;
        }
    }

    /// <summary>
    /// Move cache.db (+ -wal / -shm) to cache.db.damaged so a fresh one is made.
    /// Keeps the last damaged copy for diagnosis; an older one is replaced.
    /// Caller holds _writeGate.
    /// </summary>
    private void MoveDamagedFilesAside()
    {
        SqliteConnection.ClearAllPools();
        foreach (var suffix in new[] { "", "-wal", "-shm" })
        {
            var src = _dbPath + suffix;
            if (!File.Exists(src)) continue;
            var dst = _dbPath + ".damaged" + suffix;
            try
            {
                File.Copy(src, dst, overwrite: true);
                File.Delete(src);
            }
            catch (IOException) { /* best effort; a locked -shm is recreated anyway */ }
        }
        RebuiltAt = DateTimeOffset.Now;
    }

    /// <summary>Replace a damaged cache with an empty one. Takes the write gate.</summary>
    private async Task RebuildAsync(CancellationToken ct)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            // Another caller may have rebuilt it already.
            if (await IsHealthyAsync(ct).ConfigureAwait(false)) return;
            MoveDamagedFilesAside();
            await CreateSchemaAsync(ct).ConfigureAwait(false);
        }
        finally { _writeGate.Release(); }
    }

    private async Task CreateSchemaAsync(CancellationToken ct)
    {
        await using var conn = new SqliteConnection(_connStr);
        await conn.OpenAsync(ct).ConfigureAwait(false);

        // WAL keeps reads from blocking writes during indexing.
        await Exec(conn, "PRAGMA journal_mode=WAL;", ct);
        await Exec(conn, "PRAGMA synchronous=NORMAL;", ct);

        await Exec(conn, @"
            CREATE TABLE IF NOT EXISTS messages (
                account_id        TEXT NOT NULL,
                account_email     TEXT NOT NULL,
                folder_path       TEXT NOT NULL,
                uid               INTEGER NOT NULL,
                sender            TEXT NOT NULL DEFAULT '',
                sender_email      TEXT NOT NULL DEFAULT '',
                subject           TEXT NOT NULL DEFAULT '',
                preview           TEXT NOT NULL DEFAULT '',
                body_plain        TEXT NOT NULL DEFAULT '',
                sent_at           TEXT,
                has_attachments   INTEGER NOT NULL DEFAULT 0,
                unread            INTEGER NOT NULL DEFAULT 0,
                indexed_at        TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (account_id, folder_path, uid)
            );", ct);

        await Exec(conn, @"
            CREATE VIRTUAL TABLE IF NOT EXISTS messages_fts USING fts5(
                sender, sender_email, subject, preview, body_plain,
                content='messages',
                content_rowid='rowid',
                tokenize='unicode61'
            );", ct);

        // Manual triggers — keep FTS in lockstep with `messages`.
        await Exec(conn, @"
            CREATE TRIGGER IF NOT EXISTS messages_ai AFTER INSERT ON messages BEGIN
                INSERT INTO messages_fts(rowid, sender, sender_email, subject, preview, body_plain)
                VALUES (new.rowid, new.sender, new.sender_email, new.subject, new.preview, new.body_plain);
            END;", ct);
        await Exec(conn, @"
            CREATE TRIGGER IF NOT EXISTS messages_ad AFTER DELETE ON messages BEGIN
                INSERT INTO messages_fts(messages_fts, rowid, sender, sender_email, subject, preview, body_plain)
                VALUES ('delete', old.rowid, old.sender, old.sender_email, old.subject, old.preview, old.body_plain);
            END;", ct);
        await Exec(conn, @"
            CREATE TRIGGER IF NOT EXISTS messages_au AFTER UPDATE ON messages BEGIN
                INSERT INTO messages_fts(messages_fts, rowid, sender, sender_email, subject, preview, body_plain)
                VALUES ('delete', old.rowid, old.sender, old.sender_email, old.subject, old.preview, old.body_plain);
                INSERT INTO messages_fts(rowid, sender, sender_email, subject, preview, body_plain)
                VALUES (new.rowid, new.sender, new.sender_email, new.subject, new.preview, new.body_plain);
            END;", ct);

        // Saved bodies for instant preview (P1-17). Same key as messages.
        await Exec(conn, @"
            CREATE TABLE IF NOT EXISTS message_bodies (
                account_id   TEXT NOT NULL,
                folder_path  TEXT NOT NULL,
                uid          INTEGER NOT NULL,
                subject      TEXT NOT NULL DEFAULT '',
                sent_at      TEXT,
                body_plain   TEXT NOT NULL DEFAULT '',
                body_html    TEXT NOT NULL DEFAULT '',
                saved_at     TEXT NOT NULL DEFAULT CURRENT_TIMESTAMP,
                PRIMARY KEY (account_id, folder_path, uid)
            );", ct);
        await Exec(conn, @"
            CREATE TRIGGER IF NOT EXISTS messages_bodies_ad AFTER DELETE ON messages BEGIN
                DELETE FROM message_bodies
                WHERE account_id = old.account_id AND folder_path = old.folder_path AND uid = old.uid;
            END;", ct);
    }

    public async Task<Result<bool>> UpsertEnvelopesAsync(
        string accountId, string accountEmail, string folderPath,
        IEnumerable<Message> messages, CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);

            await using var cmd = conn.CreateCommand();
            cmd.Transaction = tx;
            // ON CONFLICT preserves body_plain — it's expensive to refetch and the
            // envelope upsert path doesn't have it.
            cmd.CommandText = @"
                INSERT INTO messages
                    (account_id, account_email, folder_path, uid, sender, sender_email,
                     subject, preview, sent_at, has_attachments, unread, indexed_at)
                VALUES
                    (@aid, @aemail, @folder, @uid, @sender, @semail,
                     @subject, @preview, @sent, @hasAtt, @unread, CURRENT_TIMESTAMP)
                ON CONFLICT(account_id, folder_path, uid) DO UPDATE SET
                    account_email = excluded.account_email,
                    sender        = excluded.sender,
                    sender_email  = excluded.sender_email,
                    subject       = excluded.subject,
                    preview       = excluded.preview,
                    sent_at       = excluded.sent_at,
                    has_attachments = excluded.has_attachments,
                    unread        = excluded.unread,
                    indexed_at    = CURRENT_TIMESTAMP;";

            var pAid    = cmd.CreateParameter(); pAid.ParameterName    = "@aid";    cmd.Parameters.Add(pAid);
            var pAemail = cmd.CreateParameter(); pAemail.ParameterName = "@aemail"; cmd.Parameters.Add(pAemail);
            var pFolder = cmd.CreateParameter(); pFolder.ParameterName = "@folder"; cmd.Parameters.Add(pFolder);
            var pUid    = cmd.CreateParameter(); pUid.ParameterName    = "@uid";    cmd.Parameters.Add(pUid);
            var pSender = cmd.CreateParameter(); pSender.ParameterName = "@sender"; cmd.Parameters.Add(pSender);
            var pSemail = cmd.CreateParameter(); pSemail.ParameterName = "@semail"; cmd.Parameters.Add(pSemail);
            var pSubj   = cmd.CreateParameter(); pSubj.ParameterName   = "@subject"; cmd.Parameters.Add(pSubj);
            var pPrev   = cmd.CreateParameter(); pPrev.ParameterName   = "@preview"; cmd.Parameters.Add(pPrev);
            var pSent   = cmd.CreateParameter(); pSent.ParameterName   = "@sent";   cmd.Parameters.Add(pSent);
            var pAtt    = cmd.CreateParameter(); pAtt.ParameterName    = "@hasAtt"; cmd.Parameters.Add(pAtt);
            var pUn     = cmd.CreateParameter(); pUn.ParameterName     = "@unread"; cmd.Parameters.Add(pUn);

            foreach (var m in messages)
            {
                if (!uint.TryParse(m.Id, out var uid)) continue;
                pAid.Value    = accountId;
                pAemail.Value = accountEmail;
                pFolder.Value = folderPath;
                pUid.Value    = uid;
                pSender.Value = m.Sender ?? "";
                pSemail.Value = m.SenderEmail ?? "";
                pSubj.Value   = m.Subject ?? "";
                pPrev.Value   = m.Preview ?? "";
                // Store ISO 8601 UTC so SQLite's lexicographic sort is also
                // chronological. The previous version stored m.FullTime, a
                // human-display string ("Wed, May 13, 2026, 3:22 PM"), which
                // sorted alphabetically by day-of-week prefix — surfacing
                // Tuesday-dated emails above today's Friday-dated ones.
                pSent.Value   = m.SentAt.HasValue
                    ? (object)m.SentAt.Value.UtcDateTime.ToString("o", System.Globalization.CultureInfo.InvariantCulture)
                    : DBNull.Value;
                pAtt.Value    = (m.Attachments?.Count ?? 0) > 0 ? 1 : 0;
                pUn.Value     = m.Unread ? 1 : 0;
                await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }

            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result.Ok(true);
        }
        catch (Exception ex)
        {
            return Result.Fail<bool>($"UpsertEnvelopes failed: {ex.Message}", ex);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<Result<int>> PruneFolderAsync(string accountId, string folderPath,
        IReadOnlyCollection<uint> present, bool complete, CancellationToken ct = default)
    {
        // An incomplete listing (newest N) only vouches for UIDs from its lowest
        // one up; older cached rows may still be on the server.
        if (present.Count == 0 && !complete) return Result.Ok(0);
        var floor = complete || present.Count == 0 ? 0u : present.Min();
        var keep = present as IReadOnlySet<uint> ?? present.ToHashSet();

        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);

            var gone = new List<long>();
            await using (var sel = conn.CreateCommand())
            {
                sel.CommandText = @"SELECT uid FROM messages
                    WHERE account_id = @aid AND folder_path = @folder AND uid >= @floor;";
                sel.Parameters.AddWithValue("@aid", accountId);
                sel.Parameters.AddWithValue("@folder", folderPath);
                sel.Parameters.AddWithValue("@floor", (long)floor);
                await using var rdr = await sel.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await rdr.ReadAsync(ct).ConfigureAwait(false))
                {
                    var uid = rdr.GetInt64(0);
                    if (!keep.Contains((uint)uid)) gone.Add(uid);
                }
            }

            // Saved bodies (P1-17) whose email left the folder before its
            // envelope row was written: the envelope trigger can't catch these.
            var goneBodies = new List<long>();
            await using (var selB = conn.CreateCommand())
            {
                selB.CommandText = @"SELECT uid FROM message_bodies
                    WHERE account_id = @aid AND folder_path = @folder AND uid >= @floor;";
                selB.Parameters.AddWithValue("@aid", accountId);
                selB.Parameters.AddWithValue("@folder", folderPath);
                selB.Parameters.AddWithValue("@floor", (long)floor);
                await using var rdrB = await selB.ExecuteReaderAsync(ct).ConfigureAwait(false);
                while (await rdrB.ReadAsync(ct).ConfigureAwait(false))
                {
                    var uid = rdrB.GetInt64(0);
                    if (!keep.Contains((uint)uid)) goneBodies.Add(uid);
                }
            }
            if (goneBodies.Count > 0)
            {
                await using var delB = conn.CreateCommand();
                delB.CommandText = "DELETE FROM message_bodies WHERE account_id = @aid AND folder_path = @folder AND uid = @uid;";
                delB.Parameters.AddWithValue("@aid", accountId);
                delB.Parameters.AddWithValue("@folder", folderPath);
                var pB = delB.Parameters.Add("@uid", SqliteType.Integer);
                foreach (var uid in goneBodies)
                {
                    pB.Value = uid;
                    await delB.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
                }
            }

            if (gone.Count == 0) return Result.Ok(0);

            await using var tx = (SqliteTransaction)await conn.BeginTransactionAsync(ct).ConfigureAwait(false);
            await using var del = conn.CreateCommand();
            del.Transaction = tx;
            del.CommandText = "DELETE FROM messages WHERE account_id = @aid AND folder_path = @folder AND uid = @uid;";
            del.Parameters.AddWithValue("@aid", accountId);
            del.Parameters.AddWithValue("@folder", folderPath);
            var pUid = del.Parameters.Add("@uid", SqliteType.Integer);
            foreach (var uid in gone)
            {
                pUid.Value = uid;
                await del.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            }
            await tx.CommitAsync(ct).ConfigureAwait(false);
            return Result.Ok(gone.Count);
        }
        catch (Exception ex)
        {
            return Result.Fail<int>($"PruneFolder failed: {ex.Message}", ex);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<Result<int>> RemoveAsync(string accountId, string folderPath, uint uid, CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "DELETE FROM messages WHERE account_id = @aid AND folder_path = @folder AND uid = @uid;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            cmd.Parameters.AddWithValue("@uid", (long)uid);
            return Result.Ok(await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false));
        }
        catch (Exception ex)
        {
            return Result.Fail<int>($"Remove failed: {ex.Message}", ex);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<Result<bool>> UpsertBodyAsync(
        string accountId, string folderPath, uint uid, string bodyPlain,
        CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                UPDATE messages SET body_plain = @body
                WHERE account_id = @aid AND folder_path = @folder AND uid = @uid;";
            cmd.Parameters.AddWithValue("@body", bodyPlain ?? "");
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            cmd.Parameters.AddWithValue("@uid", uid);
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result.Ok(true);
        }
        catch (Exception ex)
        {
            return Result.Fail<bool>($"UpsertBody failed: {ex.Message}", ex);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<Result<bool>> SaveBodyAsync(
        string accountId, string folderPath, uint uid,
        string subject, DateTimeOffset? sentAt, string plainText, string html,
        CancellationToken ct = default)
    {
        await _writeGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                INSERT INTO message_bodies (account_id, folder_path, uid, subject, sent_at, body_plain, body_html, saved_at)
                VALUES (@aid, @folder, @uid, @subject, @sent, @plain, @html, CURRENT_TIMESTAMP)
                ON CONFLICT(account_id, folder_path, uid) DO UPDATE SET
                    subject = excluded.subject, sent_at = excluded.sent_at,
                    body_plain = excluded.body_plain, body_html = excluded.body_html,
                    saved_at = excluded.saved_at;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            cmd.Parameters.AddWithValue("@uid", (long)uid);
            cmd.Parameters.AddWithValue("@subject", subject ?? "");
            cmd.Parameters.AddWithValue("@sent", sentAt is { } s ? s.ToUniversalTime().ToString("O") : DBNull.Value);
            cmd.Parameters.AddWithValue("@plain", plainText ?? "");
            cmd.Parameters.AddWithValue("@html", html ?? "");
            await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
            return Result.Ok(true);
        }
        catch (Exception ex)
        {
            return Result.Fail<bool>($"SaveBody failed: {ex.Message}", ex);
        }
        finally { _writeGate.Release(); }
    }

    public async Task<CachedBody?> GetBodyAsync(
        string accountId, string folderPath, uint uid, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT subject, sent_at, body_plain, body_html FROM message_bodies
                WHERE account_id = @aid AND folder_path = @folder AND uid = @uid;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            cmd.Parameters.AddWithValue("@uid", (long)uid);
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            if (!await r.ReadAsync(ct).ConfigureAwait(false)) return null;
            DateTimeOffset? sent = r.IsDBNull(1) ? null
                : DateTimeOffset.TryParse(r.GetString(1), System.Globalization.CultureInfo.InvariantCulture,
                    System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : null;
            return new CachedBody(r.GetString(0), sent, r.GetString(2), r.GetString(3));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;   // a cache miss just means "fetch from the server"
        }
    }

    public async Task<HashSet<uint>> GetSavedBodyUidsAsync(
        string accountId, string folderPath, CancellationToken ct = default)
    {
        var uids = new HashSet<uint>();
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT uid FROM message_bodies WHERE account_id = @aid AND folder_path = @folder;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            await using var r = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await r.ReadAsync(ct).ConfigureAwait(false)) uids.Add((uint)r.GetInt64(0));
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { /* empty = prefetch everything */ }
        return uids;
    }

    public async Task<Result<List<Message>>> GetEnvelopesAsync(
        string accountId, string folderPath, int limit, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            // Filter to ISO-formatted sent_at entries only (YYYY-MM-DDT…). Legacy
            // rows from before Rev 3 stored a localized display string like
            // "Wed, May 13, 2026, 3:22 PM" which sorts lexicographically by
            // day-of-week and surfaces stale dates (e.g. Tuesday-May-6 ahead
            // of today). Those legacy rows get re-upserted with ISO format on
            // the next poll cycle; until then we skip them so the cache-paint
            // never shows the wrong "newest" mail.
            cmd.CommandText = @"
                SELECT uid, sender, sender_email, subject, preview, sent_at,
                       has_attachments, unread
                FROM messages
                WHERE account_id = @aid AND folder_path = @folder
                  AND sent_at IS NOT NULL
                  AND sent_at LIKE '____-__-__T%'
                ORDER BY sent_at DESC
                LIMIT @limit;";
            cmd.Parameters.AddWithValue("@aid", accountId);
            cmd.Parameters.AddWithValue("@folder", folderPath);
            cmd.Parameters.AddWithValue("@limit", limit);

            var messages = new List<Message>();
            await using var rdr = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rdr.ReadAsync(ct).ConfigureAwait(false))
            {
                var uid = (uint)rdr.GetInt64(0);
                var sender = rdr.GetString(1);
                var senderEmail = rdr.GetString(2);
                var subject = rdr.GetString(3);
                var preview = rdr.GetString(4);
                DateTimeOffset? sentAt = null;
                string fullTime = "";
                string shortTime = "";
                if (!rdr.IsDBNull(5))
                {
                    var s = rdr.GetString(5);
                    if (DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                            System.Globalization.DateTimeStyles.AssumeUniversal, out var dt))
                    {
                        sentAt = dt;
                        fullTime = dt.LocalDateTime.ToString("ddd, MMM d, yyyy, h:mm tt");
                        shortTime = dt.LocalDateTime.ToString("MMM d");
                    }
                }
                var hasAtt = !rdr.IsDBNull(6) && rdr.GetInt64(6) != 0;
                var unread = !rdr.IsDBNull(7) && rdr.GetInt64(7) != 0;

                messages.Add(new Message
                {
                    Id = uid.ToString(),
                    AccountId = accountId,
                    FolderId = folderPath,
                    Sender = sender,
                    SenderEmail = senderEmail,
                    Subject = subject,
                    Preview = preview,
                    Time = shortTime,
                    FullTime = fullTime,
                    SentAt = sentAt,
                    Unread = unread,
                    Attachments = hasAtt ? new List<Attachment> { new() { Name = "", Size = "" } } : new(),
                });
            }
            return Result.Ok(messages);
        }
        catch (Exception ex)
        {
            return Result.Fail<List<Message>>($"GetEnvelopes failed: {ex.Message}", ex);
        }
    }

    public async Task<Result<List<SearchHit>>> SearchAsync(
        string query, int limit = 30, CancellationToken ct = default)
    {
        try
        {
            if (string.IsNullOrWhiteSpace(query)) return Result.Ok(new List<SearchHit>());
            var fts = BuildFtsQuery(query);
            if (string.IsNullOrEmpty(fts)) return Result.Ok(new List<SearchHit>());

            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT m.account_id, m.account_email, m.folder_path, m.uid,
                       m.sender, m.sender_email, m.subject, m.preview, m.sent_at,
                       snippet(messages_fts, 4, '[', ']', '…', 12) AS snip
                FROM messages_fts
                JOIN messages m ON m.rowid = messages_fts.rowid
                WHERE messages_fts MATCH @q
                ORDER BY bm25(messages_fts), m.sent_at DESC
                LIMIT @limit;";
            cmd.Parameters.AddWithValue("@q", fts);
            cmd.Parameters.AddWithValue("@limit", limit);

            var hits = new List<SearchHit>();
            await using var rdr = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rdr.ReadAsync(ct).ConfigureAwait(false))
            {
                DateTimeOffset? sentAt = null;
                if (!rdr.IsDBNull(8))
                {
                    var s = rdr.GetString(8);
                    if (DateTimeOffset.TryParse(s, out var dt)) sentAt = dt;
                }
                hits.Add(new SearchHit(
                    AccountId:    rdr.GetString(0),
                    AccountEmail: rdr.GetString(1),
                    FolderPath:   rdr.GetString(2),
                    Uid:          (uint)rdr.GetInt64(3),
                    Sender:       rdr.GetString(4),
                    SenderEmail:  rdr.GetString(5),
                    Subject:      rdr.GetString(6),
                    Snippet:      rdr.IsDBNull(9) ? rdr.GetString(7) : rdr.GetString(9),
                    SentAt:       sentAt));
            }
            return Result.Ok(hits);
        }
        catch (Exception ex) when (IsCorruption(ex))
        {
            try { await RebuildAsync(CancellationToken.None).ConfigureAwait(false); } catch { /* reported below */ }
            return Result.Fail<List<SearchHit>>(SearchIndexRebuiltMessage, ex);
        }
        catch (Exception ex)
        {
            return Result.Fail<List<SearchHit>>($"Search failed: {ex.Message}", ex);
        }
    }

    public async Task<Result<List<SenderFrequency>>> GetSenderFrequenciesAsync(
        int days, int minCount, CancellationToken ct = default)
    {
        try
        {
            await using var conn = new SqliteConnection(_connStr);
            await conn.OpenAsync(ct).ConfigureAwait(false);

            // Pull rows newer than the cutoff, then bucket by domain in C# —
            // SQLite's substring/lower trickery for the @-split is not worth
            // it when a few thousand rows fit in memory comfortably.
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = @"
                SELECT account_id, account_email, sender, sender_email, sent_at
                FROM messages
                WHERE sender_email != ''
                  AND (sent_at IS NULL OR sent_at >= @cutoff)";
            cmd.Parameters.AddWithValue("@cutoff", DateTimeOffset.UtcNow.AddDays(-days).UtcDateTime.ToString("o"));

            var byDomain = new Dictionary<string, (string name, string email, string accountId, string accountEmail, int count, DateTimeOffset latest)>(StringComparer.OrdinalIgnoreCase);
            await using var rdr = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
            while (await rdr.ReadAsync(ct).ConfigureAwait(false))
            {
                var senderEmail = rdr.GetString(3);
                var at = senderEmail.IndexOf('@');
                if (at <= 0 || at >= senderEmail.Length - 1) continue;
                var domain = senderEmail[(at + 1)..];

                DateTimeOffset sentAt = DateTimeOffset.MinValue;
                if (!rdr.IsDBNull(4))
                {
                    var s = rdr.GetString(4);
                    DateTimeOffset.TryParse(s, out sentAt);
                }

                if (byDomain.TryGetValue(domain, out var cur))
                {
                    var newer = sentAt > cur.latest ? sentAt : cur.latest;
                    byDomain[domain] = (cur.name, cur.email, cur.accountId, cur.accountEmail, cur.count + 1, newer);
                }
                else
                {
                    byDomain[domain] = (rdr.GetString(2), senderEmail, rdr.GetString(0), rdr.GetString(1), 1, sentAt);
                }
            }

            var hits = byDomain
                .Where(kv => kv.Value.count >= minCount)
                .Select(kv => new SenderFrequency(
                    Domain: kv.Key,
                    ExampleSenderName: kv.Value.name,
                    ExampleSenderEmail: kv.Value.email,
                    ExampleAccountId: kv.Value.accountId,
                    ExampleAccountEmail: kv.Value.accountEmail,
                    Count: kv.Value.count,
                    MostRecent: kv.Value.latest))
                .OrderByDescending(s => s.Count)
                .ThenByDescending(s => s.MostRecent)
                .ToList();
            return Result.Ok(hits);
        }
        catch (Exception ex)
        {
            return Result.Fail<List<SenderFrequency>>($"Sender frequency query failed: {ex.Message}", ex);
        }
    }

    /// <summary>
    /// Translate a free-form user query to FTS5 syntax. Splits on whitespace,
    /// drops anything that looks like FTS5 punctuation, ANDs the rest with a
    /// trailing prefix wildcard for type-as-you-go matching.
    /// </summary>
    private static string BuildFtsQuery(string query)
    {
        var tokens = query
            .Split(new[] { ' ', '\t', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(t => new string(t.Where(c => char.IsLetterOrDigit(c) || c == '@' || c == '-' || c == '.').ToArray()))
            .Where(t => t.Length > 0)
            .Select(t => t + "*")
            .ToArray();
        return string.Join(" AND ", tokens);
    }

    private static async Task Exec(SqliteConnection conn, string sql, CancellationToken ct)
    {
        await using var cmd = conn.CreateCommand();
        cmd.CommandText = sql;
        await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }
}
