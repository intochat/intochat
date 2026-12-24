using System.Collections.Concurrent;
using IntoChat.Modules.AI.Resonance;
using Npgsql;

namespace IntoChat.Data;

public sealed class GraphBCsrPostgresStore(NpgsqlDataSource dataSource) : IGraphBCsrStore
{
    public async ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("""
            INSERT INTO brain_graph_csr (brain_id, payload, updated_at)
            VALUES ($1, $2, now())
            ON CONFLICT (brain_id) DO UPDATE SET
                payload = EXCLUDED.payload,
                updated_at = now()
            """);
        cmd.Parameters.AddWithValue(NormalizeBrainId(brain));
        cmd.Parameters.AddWithValue(payload.ToArray());
        _ = await cmd.ExecuteNonQueryAsync(ct).ConfigureAwait(false);
    }

    public async ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        await using var cmd = dataSource.CreateCommand("SELECT payload FROM brain_graph_csr WHERE brain_id = $1");
        cmd.Parameters.AddWithValue(NormalizeBrainId(brain));
        var payload = await cmd.ExecuteScalarAsync(ct).ConfigureAwait(false) as byte[];
        return payload is { Length: >= 32 } ? payload : null;
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}

public sealed class InMemoryGraphBCsrStore : IGraphBCsrStore
{
    private readonly ConcurrentDictionary<string, byte[]> _snapshots = new(StringComparer.Ordinal);

    public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        _snapshots[NormalizeBrainId(brain)] = payload.ToArray();
        return ValueTask.CompletedTask;
    }

    public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        return ValueTask.FromResult(
            _snapshots.TryGetValue(NormalizeBrainId(brain), out var payload) && payload.Length >= 32
                ? payload
                : null);
    }

    private static string NormalizeBrainId(BrainId brain)
        => string.IsNullOrWhiteSpace(brain.Value) ? "owner" : brain.Value;
}
