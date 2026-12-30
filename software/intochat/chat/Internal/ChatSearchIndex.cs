using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.AI.Agents;
using IntoChat.Software.Chat.Contracts;
using IntoChat.Software.Chat.Options;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;

namespace IntoChat.Software.Chat.Internal;

internal sealed record ChatSearchThreadSeed(
    string ThreadId,
    string Title,
    bool Archived,
    DateTimeOffset UpdatedAt,
    IReadOnlyList<ChatMessageDto> Messages);

internal interface IChatSearchIndex
{
    Task UpsertThreadAsync(
        string brainId,
        string threadId,
        string title,
        bool archived,
        DateTimeOffset updatedAt,
        CancellationToken ct = default);

    Task RenameThreadAsync(
        string brainId,
        string threadId,
        string newTitle,
        CancellationToken ct = default);

    Task SetArchivedAsync(
        string brainId,
        string threadId,
        bool archived,
        CancellationToken ct = default);

    Task DeleteThreadAsync(
        string brainId,
        string threadId,
        CancellationToken ct = default);

    Task UpsertMessageAsync(
        string brainId,
        string threadId,
        string threadTitle,
        string entryId,
        string role,
        string body,
        DateTimeOffset at,
        CancellationToken ct = default);

    Task DeleteMessageAsync(
        string brainId,
        string threadId,
        string entryId,
        CancellationToken ct = default);

    Task DeleteMessagesAsync(
        string brainId,
        string threadId,
        IReadOnlyList<string> entryIds,
        CancellationToken ct = default);

    Task<bool> HasCompletedBackfillAsync(string brainId, CancellationToken ct = default);

    Task<HashSet<string>> GetIndexedThreadIdsAsync(string brainId, CancellationToken ct = default);

    Task BackfillThreadsAsync(
        string brainId,
        IReadOnlyList<ChatSearchThreadSeed> threads,
        CancellationToken ct = default);

    Task<ChatSearchResultDto> SearchAsync(
        string brainId,
        string query,
        ChatSearchScope scope = ChatSearchScope.Active,
        int limit = 20,
        CancellationToken ct = default);
}

internal sealed class ChatSearchIndex(IOptions<ChatOptions> options) : IChatSearchIndex, IAsyncDisposable, IDisposable
{
    private const string SchemaSql = """
        CREATE TABLE IF NOT EXISTS chat_threads (
            thread_id TEXT PRIMARY KEY,
            title TEXT NOT NULL,
            archived INTEGER NOT NULL DEFAULT 0,
            updated_at_ms INTEGER NOT NULL
        );

        CREATE TABLE IF NOT EXISTS chat_messages (
            rowid INTEGER PRIMARY KEY AUTOINCREMENT,
            thread_id TEXT NOT NULL,
            entry_id TEXT NOT NULL,
            role TEXT NOT NULL,
            body TEXT NOT NULL,
            at_ms INTEGER NOT NULL,
            UNIQUE(thread_id, entry_id)
        );

        CREATE INDEX IF NOT EXISTS idx_chat_messages_thread ON chat_messages(thread_id);

        CREATE VIRTUAL TABLE IF NOT EXISTS chat_fts USING fts5(
            thread_id UNINDEXED,
            entry_id UNINDEXED,
            role UNINDEXED,
            title,
            body,
            tokenize = 'unicode61 remove_diacritics 2'
        );

        CREATE TABLE IF NOT EXISTS chat_index_meta (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL
        );
        """;

    private readonly ConcurrentDictionary<string, BrainIndexHandle> _handles = new(StringComparer.Ordinal);
    private bool _disposed;

    public async Task UpsertThreadAsync(
        string brainId,
        string threadId,
        string title,
        bool archived,
        DateTimeOffset updatedAt,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(threadId))
        {
            return;
        }

        var cleanTitle = NormalizeTitle(title);
        var updatedAtMs = updatedAt.ToUnixTimeMilliseconds();
        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();
            await UpsertThreadCoreAsync(conn, tx, threadId, cleanTitle, archived, updatedAtMs, ct);
            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task RenameThreadAsync(
        string brainId,
        string threadId,
        string newTitle,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(threadId))
        {
            return;
        }

        var cleanTitle = NormalizeTitle(newTitle);
        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();

            await using (var updateThread = conn.CreateCommand())
            {
                updateThread.Transaction = tx;
                updateThread.CommandText = """
                    UPDATE chat_threads
                    SET title = $title
                    WHERE thread_id = $threadId;
                    """;
                updateThread.Parameters.AddWithValue("$title", cleanTitle);
                updateThread.Parameters.AddWithValue("$threadId", threadId);
                var affected = await updateThread.ExecuteNonQueryAsync(ct);
                if (affected == 0)
                {
                    await UpsertThreadCoreAsync(conn, tx, threadId, cleanTitle, archived: false, updatedAtMs: 0, ct);
                    tx.Commit();
                    return;
                }
            }

            await RebuildThreadFtsAsync(conn, tx, threadId, cleanTitle, ct);
            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task SetArchivedAsync(
        string brainId,
        string threadId,
        bool archived,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(threadId))
        {
            return;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                UPDATE chat_threads
                SET archived = $archived
                WHERE thread_id = $threadId;
                """;
            cmd.Parameters.AddWithValue("$archived", archived ? 1 : 0);
            cmd.Parameters.AddWithValue("$threadId", threadId);
            await cmd.ExecuteNonQueryAsync(ct);
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task DeleteThreadAsync(
        string brainId,
        string threadId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId) || string.IsNullOrWhiteSpace(threadId))
        {
            return;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();

            await using (var delFts = conn.CreateCommand())
            {
                delFts.Transaction = tx;
                delFts.CommandText = "DELETE FROM chat_fts WHERE thread_id = $threadId;";
                delFts.Parameters.AddWithValue("$threadId", threadId);
                await delFts.ExecuteNonQueryAsync(ct);
            }

            await using (var delMsgs = conn.CreateCommand())
            {
                delMsgs.Transaction = tx;
                delMsgs.CommandText = "DELETE FROM chat_messages WHERE thread_id = $threadId;";
                delMsgs.Parameters.AddWithValue("$threadId", threadId);
                await delMsgs.ExecuteNonQueryAsync(ct);
            }

            await using (var delThread = conn.CreateCommand())
            {
                delThread.Transaction = tx;
                delThread.CommandText = "DELETE FROM chat_threads WHERE thread_id = $threadId;";
                delThread.Parameters.AddWithValue("$threadId", threadId);
                await delThread.ExecuteNonQueryAsync(ct);
            }

            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task UpsertMessageAsync(
        string brainId,
        string threadId,
        string threadTitle,
        string entryId,
        string role,
        string body,
        DateTimeOffset at,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId)
            || string.IsNullOrWhiteSpace(threadId)
            || string.IsNullOrWhiteSpace(entryId))
        {
            return;
        }

        if (string.IsNullOrWhiteSpace(body))
        {
            await DeleteMessageAsync(brainId, threadId, entryId, ct);
            return;
        }

        var cleanTitle = NormalizeTitle(threadTitle);
        var cleanRole = string.IsNullOrWhiteSpace(role) ? "user" : role.Trim();
        var atMs = at.ToUnixTimeMilliseconds();
        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();

            var effectiveTitle = await EnsureThreadRowAsync(conn, tx, threadId, cleanTitle, atMs, ct);
            await UpsertMessageCoreAsync(conn, tx, threadId, effectiveTitle, entryId, cleanRole, body, atMs, ct);

            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task DeleteMessageAsync(
        string brainId,
        string threadId,
        string entryId,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId)
            || string.IsNullOrWhiteSpace(threadId)
            || string.IsNullOrWhiteSpace(entryId))
        {
            return;
        }

        await DeleteMessagesAsync(brainId, threadId, [entryId], ct);
    }

    public async Task DeleteMessagesAsync(
        string brainId,
        string threadId,
        IReadOnlyList<string> entryIds,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId)
            || string.IsNullOrWhiteSpace(threadId)
            || entryIds.Count == 0)
        {
            return;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();

            await using var delMsg = conn.CreateCommand();
            delMsg.Transaction = tx;
            delMsg.CommandText = "DELETE FROM chat_messages WHERE thread_id = $threadId AND entry_id = $entryId;";
            var msgThreadParam = delMsg.Parameters.Add("$threadId", SqliteType.Text);
            var msgEntryParam = delMsg.Parameters.Add("$entryId", SqliteType.Text);

            await using var delFts = conn.CreateCommand();
            delFts.Transaction = tx;
            delFts.CommandText = "DELETE FROM chat_fts WHERE thread_id = $threadId AND entry_id = $entryId;";
            var ftsThreadParam = delFts.Parameters.Add("$threadId", SqliteType.Text);
            var ftsEntryParam = delFts.Parameters.Add("$entryId", SqliteType.Text);

            foreach (var entryId in entryIds)
            {
                if (string.IsNullOrWhiteSpace(entryId))
                {
                    continue;
                }

                msgThreadParam.Value = threadId;
                msgEntryParam.Value = entryId;
                await delMsg.ExecuteNonQueryAsync(ct);

                ftsThreadParam.Value = threadId;
                ftsEntryParam.Value = entryId;
                await delFts.ExecuteNonQueryAsync(ct);
            }

            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task<bool> HasCompletedBackfillAsync(string brainId, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return true;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT value FROM chat_index_meta WHERE key = 'backfilled' LIMIT 1;";
            var value = await cmd.ExecuteScalarAsync(ct) as string;
            return string.Equals(value, "1", StringComparison.Ordinal);
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task<HashSet<string>> GetIndexedThreadIdsAsync(string brainId, CancellationToken ct = default)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return result;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT thread_id FROM chat_threads;";
            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                result.Add(reader.GetString(0));
            }

            return result;
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task BackfillThreadsAsync(
        string brainId,
        IReadOnlyList<ChatSearchThreadSeed> threads,
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(brainId))
        {
            return;
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            using var tx = conn.BeginTransaction();

            foreach (var thread in threads)
            {
                if (string.IsNullOrWhiteSpace(thread.ThreadId))
                {
                    continue;
                }

                var cleanTitle = NormalizeTitle(thread.Title);
                var updatedAtMs = thread.UpdatedAt.ToUnixTimeMilliseconds();
                await UpsertThreadCoreAsync(conn, tx, thread.ThreadId, cleanTitle, thread.Archived, updatedAtMs, ct);

                foreach (var msg in thread.Messages)
                {
                    if (msg.Deleted || string.IsNullOrWhiteSpace(msg.EntryId) || string.IsNullOrWhiteSpace(msg.Text))
                    {
                        continue;
                    }

                    await UpsertMessageCoreAsync(
                        conn,
                        tx,
                        thread.ThreadId,
                        cleanTitle,
                        msg.EntryId,
                        string.IsNullOrWhiteSpace(msg.Role) ? "user" : msg.Role.Trim(),
                        msg.Text,
                        msg.At.ToUnixTimeMilliseconds(),
                        ct);
                }
            }

            await using (var mark = conn.CreateCommand())
            {
                mark.Transaction = tx;
                mark.CommandText = """
                    INSERT INTO chat_index_meta (key, value)
                    VALUES ('backfilled', '1')
                    ON CONFLICT(key) DO UPDATE SET value = '1';
                    """;
                await mark.ExecuteNonQueryAsync(ct);
            }

            tx.Commit();
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    public async Task<ChatSearchResultDto> SearchAsync(
        string brainId,
        string query,
        ChatSearchScope scope = ChatSearchScope.Active,
        int limit = 20,
        CancellationToken ct = default)
    {
        var trimmed = (query ?? string.Empty).Trim();
        var clampedLimit = Math.Clamp(limit, 1, 100);
        if (string.IsNullOrWhiteSpace(brainId) || trimmed.Length == 0)
        {
            return new ChatSearchResultDto(trimmed, scope, [], 0);
        }

        var ftsQuery = BuildFtsQuery(trimmed);
        if (ftsQuery.Length == 0)
        {
            return new ChatSearchResultDto(trimmed, scope, [], 0);
        }

        var handle = GetOrCreateHandle(brainId);
        await handle.Gate.WaitAsync(ct);
        try
        {
            var conn = await handle.EnsureOpenAsync(ct);
            await using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                SELECT
                    f.thread_id,
                    t.title,
                    f.entry_id,
                    f.role,
                    CASE
                        WHEN f.entry_id = '' THEN snippet(chat_fts, 3, '', '', '…', 18)
                        ELSE snippet(chat_fts, 4, '', '', '…', 20)
                    END AS snippet_text,
                    COALESCE(m.at_ms, t.updated_at_ms) AS matched_at_ms,
                    t.archived,
                    bm25(chat_fts, 0.0, 0.0, 0.0, 2.0, 1.0) AS rank_score
                FROM chat_fts f
                INNER JOIN chat_threads t ON t.thread_id = f.thread_id
                LEFT JOIN chat_messages m ON m.thread_id = f.thread_id AND m.entry_id = f.entry_id
                WHERE chat_fts MATCH $matchQuery
                  AND ($scope = 2 OR ($scope = 0 AND t.archived = 0) OR ($scope = 1 AND t.archived = 1))
                ORDER BY rank_score ASC, matched_at_ms DESC
                LIMIT $rawLimit;
                """;
            cmd.Parameters.AddWithValue("$matchQuery", ftsQuery);
            cmd.Parameters.AddWithValue("$scope", (int)scope);
            cmd.Parameters.AddWithValue("$rawLimit", clampedLimit * 4);

            var bestByThread = new Dictionary<string, ChatSearchHitDto>(StringComparer.OrdinalIgnoreCase);
            var order = new List<string>(clampedLimit);

            await using var reader = await cmd.ExecuteReaderAsync(ct);
            while (await reader.ReadAsync(ct))
            {
                var threadId = reader.GetString(0);
                var title = reader.GetString(1);
                var entryId = reader.GetString(2);
                var role = reader.GetString(3);
                var rawSnippet = reader.IsDBNull(4) ? string.Empty : reader.GetString(4);
                var matchedAtMs = reader.GetInt64(5);
                var archived = reader.GetInt64(6) != 0;
                var rankScore = reader.GetDouble(7);

                var normalizedEntryId = string.IsNullOrEmpty(entryId) ? null : entryId;
                var normalizedRole = string.IsNullOrEmpty(entryId) ? null : role;
                var cleanSnippet = NormalizeSnippet(rawSnippet, title);

                var hit = new ChatSearchHitDto(
                    ThreadId: threadId,
                    ThreadTitle: title,
                    EntryId: normalizedEntryId,
                    Role: normalizedRole,
                    Snippet: cleanSnippet,
                    MatchedAt: DateTimeOffset.FromUnixTimeMilliseconds(matchedAtMs),
                    Archived: archived,
                    Score: -rankScore);

                if (bestByThread.TryGetValue(threadId, out var existing))
                {
                    if (existing.EntryId is null && hit.EntryId is not null)
                    {
                        bestByThread[threadId] = hit;
                    }

                    continue;
                }

                bestByThread[threadId] = hit;
                order.Add(threadId);
            }

            var hits = order
                .Take(clampedLimit)
                .Select(id => bestByThread[id])
                .ToArray();

            return new ChatSearchResultDto(trimmed, scope, hits, order.Count);
        }
        finally
        {
            handle.Gate.Release();
        }
    }

    internal static string BuildFtsQuery(string rawQuery)
    {
        if (string.IsNullOrWhiteSpace(rawQuery))
        {
            return string.Empty;
        }

        var tokens = new List<string>();
        var current = new StringBuilder();
        foreach (var ch in rawQuery)
        {
            if (char.IsLetterOrDigit(ch) || ch == '_')
            {
                current.Append(ch);
            }
            else if (current.Length > 0)
            {
                tokens.Add(current.ToString());
                current.Clear();
            }
        }

        if (current.Length > 0)
        {
            tokens.Add(current.ToString());
        }

        if (tokens.Count == 0)
        {
            return string.Empty;
        }

        var sb = new StringBuilder();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var token in tokens)
        {
            if (!seen.Add(token))
            {
                continue;
            }

            if (sb.Length > 0)
            {
                sb.Append(' ');
            }

            sb.Append('"').Append(token).Append("\"*");
            if (seen.Count >= 12)
            {
                break;
            }
        }

        return sb.ToString();
    }

    private static async Task UpsertThreadCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string threadId,
        string title,
        bool archived,
        long updatedAtMs,
        CancellationToken ct)
    {
        await using (var upsert = conn.CreateCommand())
        {
            upsert.Transaction = tx;
            upsert.CommandText = """
                INSERT INTO chat_threads (thread_id, title, archived, updated_at_ms)
                VALUES ($threadId, $title, $archived, $updatedAtMs)
                ON CONFLICT(thread_id) DO UPDATE SET
                    title = excluded.title,
                    archived = excluded.archived,
                    updated_at_ms = CASE
                        WHEN excluded.updated_at_ms > chat_threads.updated_at_ms THEN excluded.updated_at_ms
                        ELSE chat_threads.updated_at_ms
                    END;
                """;
            upsert.Parameters.AddWithValue("$threadId", threadId);
            upsert.Parameters.AddWithValue("$title", title);
            upsert.Parameters.AddWithValue("$archived", archived ? 1 : 0);
            upsert.Parameters.AddWithValue("$updatedAtMs", updatedAtMs);
            await upsert.ExecuteNonQueryAsync(ct);
        }

        await using (var delTitle = conn.CreateCommand())
        {
            delTitle.Transaction = tx;
            delTitle.CommandText = "DELETE FROM chat_fts WHERE thread_id = $threadId AND entry_id = '';";
            delTitle.Parameters.AddWithValue("$threadId", threadId);
            await delTitle.ExecuteNonQueryAsync(ct);
        }

        await using var insTitle = conn.CreateCommand();
        insTitle.Transaction = tx;
        insTitle.CommandText = """
            INSERT INTO chat_fts (thread_id, entry_id, role, title, body)
            VALUES ($threadId, '', 'title', $title, '');
            """;
        insTitle.Parameters.AddWithValue("$threadId", threadId);
        insTitle.Parameters.AddWithValue("$title", title);
        await insTitle.ExecuteNonQueryAsync(ct);
    }

    private static async Task<string> EnsureThreadRowAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string threadId,
        string fallbackTitle,
        long atMs,
        CancellationToken ct)
    {
        string? existingTitle = null;
        await using (var select = conn.CreateCommand())
        {
            select.Transaction = tx;
            select.CommandText = "SELECT title FROM chat_threads WHERE thread_id = $threadId LIMIT 1;";
            select.Parameters.AddWithValue("$threadId", threadId);
            existingTitle = await select.ExecuteScalarAsync(ct) as string;
        }

        if (existingTitle is null)
        {
            await UpsertThreadCoreAsync(conn, tx, threadId, fallbackTitle, archived: false, atMs, ct);
            return fallbackTitle;
        }

        var nextTitle = string.Equals(existingTitle, "New chat", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(fallbackTitle, "New chat", StringComparison.OrdinalIgnoreCase)
            ? fallbackTitle
            : existingTitle;

        await using (var touch = conn.CreateCommand())
        {
            touch.Transaction = tx;
            touch.CommandText = """
                UPDATE chat_threads
                SET title = $title,
                    updated_at_ms = CASE WHEN $atMs > updated_at_ms THEN $atMs ELSE updated_at_ms END
                WHERE thread_id = $threadId;
                """;
            touch.Parameters.AddWithValue("$title", nextTitle);
            touch.Parameters.AddWithValue("$atMs", atMs);
            touch.Parameters.AddWithValue("$threadId", threadId);
            await touch.ExecuteNonQueryAsync(ct);
        }

        if (!string.Equals(nextTitle, existingTitle, StringComparison.Ordinal))
        {
            await RebuildThreadFtsAsync(conn, tx, threadId, nextTitle, ct);
        }

        return nextTitle;
    }

    private static async Task UpsertMessageCoreAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string threadId,
        string threadTitle,
        string entryId,
        string role,
        string body,
        long atMs,
        CancellationToken ct)
    {
        await using (var upsertMsg = conn.CreateCommand())
        {
            upsertMsg.Transaction = tx;
            upsertMsg.CommandText = """
                INSERT INTO chat_messages (thread_id, entry_id, role, body, at_ms)
                VALUES ($threadId, $entryId, $role, $body, $atMs)
                ON CONFLICT(thread_id, entry_id) DO UPDATE SET
                    role = excluded.role,
                    body = excluded.body,
                    at_ms = excluded.at_ms;
                """;
            upsertMsg.Parameters.AddWithValue("$threadId", threadId);
            upsertMsg.Parameters.AddWithValue("$entryId", entryId);
            upsertMsg.Parameters.AddWithValue("$role", role);
            upsertMsg.Parameters.AddWithValue("$body", body);
            upsertMsg.Parameters.AddWithValue("$atMs", atMs);
            await upsertMsg.ExecuteNonQueryAsync(ct);
        }

        await using (var delFts = conn.CreateCommand())
        {
            delFts.Transaction = tx;
            delFts.CommandText = "DELETE FROM chat_fts WHERE thread_id = $threadId AND entry_id = $entryId;";
            delFts.Parameters.AddWithValue("$threadId", threadId);
            delFts.Parameters.AddWithValue("$entryId", entryId);
            await delFts.ExecuteNonQueryAsync(ct);
        }

        await using var insFts = conn.CreateCommand();
        insFts.Transaction = tx;
        insFts.CommandText = """
            INSERT INTO chat_fts (thread_id, entry_id, role, title, body)
            VALUES ($threadId, $entryId, $role, $title, $body);
            """;
        insFts.Parameters.AddWithValue("$threadId", threadId);
        insFts.Parameters.AddWithValue("$entryId", entryId);
        insFts.Parameters.AddWithValue("$role", role);
        insFts.Parameters.AddWithValue("$title", threadTitle);
        insFts.Parameters.AddWithValue("$body", body);
        await insFts.ExecuteNonQueryAsync(ct);
    }

    private static async Task RebuildThreadFtsAsync(
        SqliteConnection conn,
        SqliteTransaction tx,
        string threadId,
        string title,
        CancellationToken ct)
    {
        await using (var del = conn.CreateCommand())
        {
            del.Transaction = tx;
            del.CommandText = "DELETE FROM chat_fts WHERE thread_id = $threadId;";
            del.Parameters.AddWithValue("$threadId", threadId);
            await del.ExecuteNonQueryAsync(ct);
        }

        await using (var insTitle = conn.CreateCommand())
        {
            insTitle.Transaction = tx;
            insTitle.CommandText = """
                INSERT INTO chat_fts (thread_id, entry_id, role, title, body)
                VALUES ($threadId, '', 'title', $title, '');
                """;
            insTitle.Parameters.AddWithValue("$threadId", threadId);
            insTitle.Parameters.AddWithValue("$title", title);
            await insTitle.ExecuteNonQueryAsync(ct);
        }

        await using var insMsgs = conn.CreateCommand();
        insMsgs.Transaction = tx;
        insMsgs.CommandText = """
            INSERT INTO chat_fts (thread_id, entry_id, role, title, body)
            SELECT thread_id, entry_id, role, $title, body
            FROM chat_messages
            WHERE thread_id = $threadId;
            """;
        insMsgs.Parameters.AddWithValue("$threadId", threadId);
        insMsgs.Parameters.AddWithValue("$title", title);
        await insMsgs.ExecuteNonQueryAsync(ct);
    }

    private static string NormalizeTitle(string? title)
        => string.IsNullOrWhiteSpace(title) ? "New chat" : title.Trim();

    private static string NormalizeSnippet(string rawSnippet, string fallbackTitle)
    {
        var source = string.IsNullOrWhiteSpace(rawSnippet) ? fallbackTitle : rawSnippet;
        var sb = new StringBuilder(Math.Min(source.Length, 160));
        var prevSpace = false;
        foreach (var ch in source.Trim())
        {
            if (char.IsWhiteSpace(ch))
            {
                if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            else
            {
                sb.Append(ch);
                prevSpace = false;
            }

            if (sb.Length >= 140)
            {
                sb.Append('…');
                break;
            }
        }

        return sb.ToString().Trim();
    }

    private BrainIndexHandle GetOrCreateHandle(string brainId)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        var normalized = brainId.Trim();
        return _handles.GetOrAdd(normalized, key =>
        {
            var configuredDir = options.Value.SearchIndexDirectory;
            if (string.Equals(configuredDir, ":memory:", StringComparison.OrdinalIgnoreCase))
            {
                return new BrainIndexHandle("Data Source=:memory:", isMemory: true);
            }

            var rootDir = string.IsNullOrWhiteSpace(configuredDir)
                ? ResolveDefaultIndexDirectory()
                : configuredDir;
            Directory.CreateDirectory(rootDir);
            var dbPath = Path.Combine(rootDir, $"{BuildSafeBrainFileName(key)}.db");
            var csb = new SqliteConnectionStringBuilder
            {
                DataSource = dbPath,
                Mode = SqliteOpenMode.ReadWriteCreate,
                Pooling = false,
            };
            return new BrainIndexHandle(csb.ToString(), isMemory: false);
        });
    }

    private static string ResolveDefaultIndexDirectory()
    {
        var home = Environment.GetEnvironmentVariable("INTOCHAT_HOME")
            ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".intochat");
        return Path.Combine(home, "state", "chat-search");
    }

    private static string BuildSafeBrainFileName(string brainId)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(brainId)));
        var sb = new StringBuilder(24);
        foreach (var ch in brainId)
        {
            if (char.IsAsciiLetterOrDigit(ch) || ch is '-' or '_')
            {
                sb.Append(char.ToLowerInvariant(ch));
                if (sb.Length >= 24)
                {
                    break;
                }
            }
        }

        var prefix = sb.Length > 0 ? sb.ToString() : "brain";
        return $"{prefix}-{hash[..12]}";
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var handle in _handles.Values)
        {
            await handle.DisposeAsync();
        }

        _handles.Clear();
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        foreach (var handle in _handles.Values)
        {
            handle.Dispose();
        }

        _handles.Clear();
    }

    private sealed class BrainIndexHandle(string connectionString, bool isMemory) : IAsyncDisposable, IDisposable
    {
        private SqliteConnection? _connection;
        private bool _initialized;

        public SemaphoreSlim Gate { get; } = new(1, 1);

        public async Task<SqliteConnection> EnsureOpenAsync(CancellationToken ct)
        {
            if (_connection is null)
            {
                _connection = new SqliteConnection(connectionString);
                await _connection.OpenAsync(ct);
            }
            else if (_connection.State != System.Data.ConnectionState.Open)
            {
                await _connection.OpenAsync(ct);
            }

            if (!_initialized)
            {
                if (!isMemory)
                {
                    await using var pragma = _connection.CreateCommand();
                    pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA synchronous=NORMAL;";
                    await pragma.ExecuteNonQueryAsync(ct);
                }

                await using var schema = _connection.CreateCommand();
                schema.CommandText = SchemaSql;
                await schema.ExecuteNonQueryAsync(ct);
                _initialized = true;
            }

            return _connection;
        }

        public async ValueTask DisposeAsync()
        {
            if (_connection is not null)
            {
                await _connection.DisposeAsync();
                _connection = null;
            }

            Gate.Dispose();
        }

        public void Dispose()
        {
            _connection?.Dispose();
            _connection = null;
            Gate.Dispose();
        }
    }
}
