using System.Security.Cryptography;
using Microsoft.Data.Sqlite;

namespace IntoChat.OS.Host.Storage;

public sealed partial class SqliteBrainStateStore
{
    public IReadOnlyList<(string Name, byte[] Payload)> ReadKeyRingSync(string scope)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        using var conn = new SqliteConnection(SystemConnectionString);
        conn.Open();
        using var cmd = SqliteConnectionHelper.CreateCommand(
            conn, "SELECT friendly_name, payload, is_sealed FROM key_ring WHERE scope = $scope ORDER BY id ASC;", tx: null, [("$scope", scope)]);
        var list = new List<(string Name, byte[] Payload)>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read()) { TryAddUnsealedKeyRingEntry(list, scope, reader.GetString(0), (byte[])reader.GetValue(1), reader.GetInt64(2) != 0); }
        return list;
    }

    public async ValueTask<IReadOnlyList<(string Name, byte[] Payload)>> ReadKeyRingAsync(string scope, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ct.ThrowIfCancellationRequested();
        await using var conn = new SqliteConnection(SystemConnectionString);
        await conn.OpenAsync(ct).ConfigureAwait(false);
        await using var cmd = SqliteConnectionHelper.CreateCommand(
            conn, "SELECT friendly_name, payload, is_sealed FROM key_ring WHERE scope = $scope ORDER BY id ASC;", tx: null, [("$scope", scope)]);
        var list = new List<(string Name, byte[] Payload)>();
        await using var reader = await cmd.ExecuteReaderAsync(ct).ConfigureAwait(false);
        while (await reader.ReadAsync(ct).ConfigureAwait(false))
        {
            TryAddUnsealedKeyRingEntry(list, scope, reader.GetString(0), (byte[])reader.GetValue(1), reader.GetInt64(2) != 0);
        }
        return list;
    }

    public void WriteKeyRingEntrySync(string scope, string friendlyName, ReadOnlyMemory<byte> payload)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        var connStr = SystemConnectionString;
        var gate = GetGate(connStr);
        gate.Wait();
        try
        {
            var (raw, isSealed) = SealKeyRingPayload(scope, payload.Span);
            using var conn = new SqliteConnection(connStr);
            conn.Open();
            using var cmd = SqliteConnectionHelper.CreateCommand(
                conn,
                "INSERT INTO key_ring (scope, friendly_name, payload, is_sealed, created_unix_ms) VALUES ($scope, $name, $payload, $sealed, $now);",
                tx: null,
                [("$scope", scope), ("$name", friendlyName ?? string.Empty), ("$payload", raw), ("$sealed", isSealed ? 1 : 0), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())]);
            _ = cmd.ExecuteNonQuery();
        }
        finally { _ = gate.Release(); }
    }

    public ValueTask WriteKeyRingEntryAsync(string scope, string friendlyName, ReadOnlyMemory<byte> payload, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(scope);
        ct.ThrowIfCancellationRequested();
        var connStr = SystemConnectionString;
        return SqliteConnectionHelper.WithGateAsync(GetGate(connStr), async () =>
        {
            var (raw, isSealed) = SealKeyRingPayload(scope, payload.Span);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr,
                "INSERT INTO key_ring (scope, friendly_name, payload, is_sealed, created_unix_ms) VALUES ($scope, $name, $payload, $sealed, $now);",
                ct, ("$scope", scope), ("$name", friendlyName ?? string.Empty), ("$payload", raw), ("$sealed", isSealed ? 1 : 0), ("$now", DateTimeOffset.UtcNow.ToUnixTimeMilliseconds())).ConfigureAwait(false);
        }, ct);
    }

    private void TryAddUnsealedKeyRingEntry(List<(string Name, byte[] Payload)> list, string scope, string friendlyName, byte[] bytes, bool isSealed)
    {
        if (isSealed)
        {
            if (_custody is null) { return; }
            try { bytes = _custody.Unwrap(SealAccount, KeyRingSealContextPrefix + scope, bytes); }
            catch (CryptographicException) { return; }
        }
        list.Add((friendlyName, bytes));
    }

    private (byte[] Bytes, bool IsSealed) SealKeyRingPayload(string scope, ReadOnlySpan<byte> payload)
    {
        var raw = payload.ToArray();
        return _custody is null ? (raw, false) : (_custody.Wrap(SealAccount, KeyRingSealContextPrefix + scope, raw), true);
    }
}
