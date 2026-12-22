using System.Numerics.Tensors;
using IntoChat.OS.Host.Strategies;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Storage;

internal sealed partial class BrainSlabArena
{
    private WarmQuantSlot AppendQuantizedVector(float[] vec)
    {
        var maxAbs = Math.Max(1e-8f, TensorPrimitives.MaxMagnitude(vec));
        var scale = maxAbs / 127.0f;
        var invScale = 127.0f / maxAbs;
        if (_warmQuantUsed + vec.Length > _warmQuantSlab.Length)
        {
            Array.Resize(ref _warmQuantSlab, Math.Max(Math.Max(1024, _warmQuantSlab.Length * 2), _warmQuantUsed + vec.Length));
        }

        var offset = _warmQuantUsed;
        for (var i = 0; i < vec.Length; i++)
        {
            _warmQuantSlab[offset + i] = (sbyte)Math.Clamp((int)MathF.Round(vec[i] * invScale), -127, 127);
        }

        _warmQuantUsed += vec.Length;
        return new WarmQuantSlot(true, offset, vec.Length, scale);
    }

    private static double QuantizedCosineSimilarity(ReadOnlySpan<float> query, ReadOnlySpan<sbyte> quantized, float scale)
    {
        if (query.IsEmpty || query.Length != quantized.Length || scale <= 0f) { return 0.0; }
        double dot = 0, qNorm = 0, cNorm = 0;
        for (var i = 0; i < query.Length; i++)
        {
            var q = query[i];
            var c = quantized[i] * scale;
            dot += q * c;
            qNorm += q * q;
            cNorm += c * c;
        }

        var denom = Math.Sqrt(qNorm) * Math.Sqrt(cNorm);
        if (denom <= 1e-12) { return 0.0; }
        var sim = dot / denom;
        return !double.IsNaN(sim) && sim > 0.0 ? sim : 0.0;
    }

    private void EnsureFtsTable(SovereignHome home)
    {
        if (home.IsInMemory || _ftsAvailable) { return; }
        try
        {
            var cs = home.BrainSqliteConnectionString(brainId);
            if (Path.GetDirectoryName(new SqliteConnectionStringBuilder(cs).DataSource) is { Length: > 0 } dir) { _ = System.IO.Directory.CreateDirectory(dir); }
            using var conn = new SqliteConnection(cs);
            conn.Open();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "CREATE VIRTUAL TABLE IF NOT EXISTS brain_fts USING fts5(entry_key UNINDEXED, entry_id UNINDEXED, collection UNINDEXED, kind UNINDEXED, title, text, tokenize='unicode61');";
            _ = cmd.ExecuteNonQuery();
            _ftsAvailable = true;
        }
        catch (SqliteException)
        {
            _ftsAvailable = false;
        }
    }

    private void SyncFtsUpsert(SovereignHome home, IReadOnlyList<PersistedVectorWalDelta> deltas)
    {
        if (home.IsInMemory) { return; }
        EnsureFtsTable(home);
        if (!_ftsAvailable) { return; }
        using var conn = new SqliteConnection(home.BrainSqliteConnectionString(brainId));
        conn.Open();
        using var tx = conn.BeginTransaction();
        foreach (var d in deltas) { ApplyFtsDelta(conn, tx, d); }
        tx.Commit();
    }

    private static void ApplyFtsDelta(SqliteConnection conn, SqliteTransaction tx, PersistedVectorWalDelta d)
    {
        if (d.IsInhibition)
        {
            using var del = SqliteConnectionHelper.CreateCommand(conn, "DELETE FROM brain_fts WHERE entry_id = $id;", tx, [("$id", d.EntryId)]);
            _ = del.ExecuteNonQuery();
            return;
        }

        var key = ComposeKey(d.Collection, d.EntryId);
        using (var del = SqliteConnectionHelper.CreateCommand(conn, "DELETE FROM brain_fts WHERE entry_key = $key;", tx, [("$key", key)])) { _ = del.ExecuteNonQuery(); }
        using var ins = SqliteConnectionHelper.CreateCommand(
            conn,
            "INSERT INTO brain_fts (entry_key, entry_id, collection, kind, title, text) VALUES ($key, $id, $col, $kind, $title, $text);",
            tx,
            [("$key", key), ("$id", d.EntryId), ("$col", d.Collection), ("$kind", d.Kind), ("$title", d.Title), ("$text", d.Text)]);
        _ = ins.ExecuteNonQuery();
    }

    private Dictionary<string, double>? QueryFtsScores(SovereignHome home, string? collection, HashSet<string> queryTokens)
    {
        if (home.IsInMemory || !_ftsAvailable || queryTokens.Count == 0) { return null; }
        var matchExpr = string.Join(" OR ", queryTokens.Select(static t => $"\"{t.Replace("\"", string.Empty, StringComparison.Ordinal)}\""));
        if (string.IsNullOrWhiteSpace(matchExpr)) { return null; }
        var results = new Dictionary<string, double>(StringComparer.Ordinal);
        using var conn = new SqliteConnection(home.BrainSqliteConnectionString(brainId));
        conn.Open();
        var sql = string.IsNullOrWhiteSpace(collection)
            ? "SELECT entry_key, bm25(brain_fts) FROM brain_fts WHERE brain_fts MATCH $q ORDER BY bm25(brain_fts) LIMIT 256;"
            : "SELECT entry_key, bm25(brain_fts) FROM brain_fts WHERE brain_fts MATCH $q AND collection = $col ORDER BY bm25(brain_fts) LIMIT 256;";
        using var cmd = SqliteConnectionHelper.CreateCommand(conn, sql, null, string.IsNullOrWhiteSpace(collection) ? [("$q", matchExpr)] : [("$q", matchExpr), ("$col", collection)]);
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var mag = Math.Max(0.0, -reader.GetDouble(1));
            results[reader.GetString(0)] = 0.05 + (0.95 * (mag / (1.0 + mag)));
        }
        return results;
    }
}
