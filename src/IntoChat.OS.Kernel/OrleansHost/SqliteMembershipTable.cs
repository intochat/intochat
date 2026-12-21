using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.Sqlite;
using Microsoft.Extensions.Options;
using Orleans;
using Orleans.Configuration;
using Orleans.Runtime;

namespace IntoChat.OS.Host.Storage;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(List<SuspectVoteRecord>))]
internal sealed partial class SqliteMembershipJsonContext : JsonSerializerContext;

internal sealed record SuspectVoteRecord(string SiloAddress, long TimestampTicks);

public sealed class SqliteMembershipTable(
    SqliteBrainStateStore store,
    IOptions<ClusterOptions>? clusterOptions = null) : IMembershipTable
{
    private const string SelectColumns = "silo_address, status, proxy_port, host_name, silo_name, role_name, update_zone, fault_zone, start_time_ticks, i_am_alive_time_ticks, suspect_times_json, etag";
    private readonly SqliteBrainStateStore _store = store ?? throw new ArgumentNullException(nameof(store));
    private readonly string _clusterId = string.IsNullOrWhiteSpace(clusterOptions?.Value.ClusterId) ? "intochat-local" : clusterOptions.Value.ClusterId;
    private int _schemaInitialized;

    public async Task InitializeMembershipTable(bool tryInitTableVersion)
    {
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        if (!tryInitTableVersion) { return; }
        await SqliteConnectionHelper.WithGateAsync(_store.SystemWriteGate, async () =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr, "INSERT OR IGNORE INTO orleans_membership_version (cluster_id, version, etag) VALUES ($cid, 0, '0');",
                CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task DeleteMembershipTableEntries(string clusterId)
    {
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        await SqliteConnectionHelper.WithTransactionAsync(connStr, _store.SystemWriteGate, async (conn, tx) =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM orleans_membership WHERE cluster_id = $cid;", CancellationToken.None, ("$cid", clusterId)).ConfigureAwait(false);
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(conn, tx, "DELETE FROM orleans_membership_version WHERE cluster_id = $cid;", CancellationToken.None, ("$cid", clusterId)).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task CleanupDefunctSiloEntries(DateTimeOffset beforeDate)
    {
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        await SqliteConnectionHelper.WithGateAsync(_store.SystemWriteGate, async () =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr, "DELETE FROM orleans_membership WHERE cluster_id = $cid AND status = $dead AND i_am_alive_time_ticks < $before;",
                CancellationToken.None, ("$cid", _clusterId), ("$dead", (int)SiloStatus.Dead), ("$before", beforeDate.ToUniversalTime().Ticks)).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<MembershipTableData> ReadRow(SiloAddress key)
    {
        ArgumentNullException.ThrowIfNull(key);
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        var version = await ReadOrInitTableVersionAsync(connStr).ConfigureAwait(false);
        var row = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr, $"SELECT {SelectColumns} FROM orleans_membership WHERE cluster_id = $cid AND silo_address = $addr;",
            ReadMembershipTuple, CancellationToken.None, ("$cid", _clusterId), ("$addr", key.ToParsableString())).ConfigureAwait(false);
        return row is null ? new MembershipTableData(version) : new MembershipTableData(row, version);
    }

    public async Task<MembershipTableData> ReadAll()
    {
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        var version = await ReadOrInitTableVersionAsync(connStr).ConfigureAwait(false);
        var rows = await SqliteConnectionHelper.QueryListAsync(
            connStr, $"SELECT {SelectColumns} FROM orleans_membership WHERE cluster_id = $cid;",
            ReadMembershipTuple, CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false);
        return new MembershipTableData(rows, version);
    }

    public async Task<bool> InsertRow(MembershipEntry entry, TableVersion tableVersion)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(tableVersion);
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        return await SqliteConnectionHelper.WithTransactionAsync(connStr, _store.SystemWriteGate, async (conn, tx) =>
        {
            var exists = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
                conn, tx, "SELECT 1 FROM orleans_membership WHERE cluster_id = $cid AND silo_address = $addr;",
                static r => r.GetInt32(0), CancellationToken.None, ("$cid", _clusterId), ("$addr", entry.SiloAddress.ToParsableString())).ConfigureAwait(false);
            if (exists != 0) { return false; }
            if (!await TryBumpTableVersionAsync(conn, tx, tableVersion).ConfigureAwait(false)) { return false; }
            await InsertEntryAsync(conn, tx, entry, Guid.NewGuid().ToString("N")).ConfigureAwait(false);
            return true;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task<bool> UpdateRow(MembershipEntry entry, string etag, TableVersion tableVersion)
    {
        ArgumentNullException.ThrowIfNull(entry);
        ArgumentNullException.ThrowIfNull(tableVersion);
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        var addr = entry.SiloAddress.ToParsableString();
        var expectedRowEtag = etag ?? string.Empty;
        return await SqliteConnectionHelper.WithTransactionAsync(connStr, _store.SystemWriteGate, async (conn, tx) =>
        {
            var rowMatches = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
                conn, tx, "SELECT 1 FROM orleans_membership WHERE cluster_id = $cid AND silo_address = $addr AND etag = $expectedEtag;",
                static r => r.GetInt32(0), CancellationToken.None, ("$cid", _clusterId), ("$addr", addr), ("$expectedEtag", expectedRowEtag)).ConfigureAwait(false);
            if (rowMatches == 0) { return false; }
            if (!await TryBumpTableVersionAsync(conn, tx, tableVersion).ConfigureAwait(false)) { return false; }
            var nextEtag = Guid.NewGuid().ToString("N");
            var updated = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                conn, tx,
                "UPDATE orleans_membership SET status = $status, proxy_port = $proxy, host_name = $host, silo_name = $silo, role_name = $role, update_zone = $uz, fault_zone = $fz, start_time_ticks = $start, i_am_alive_time_ticks = $alive, suspect_times_json = $suspect, etag = $nextEtag WHERE cluster_id = $cid AND silo_address = $addr AND etag = $expectedEtag;",
                CancellationToken.None,
                ("$status", (int)entry.Status), ("$proxy", entry.ProxyPort), ("$host", entry.HostName ?? string.Empty),
                ("$silo", entry.SiloName ?? string.Empty), ("$role", entry.RoleName ?? string.Empty), ("$uz", entry.UpdateZone),
                ("$fz", entry.FaultZone), ("$start", entry.StartTime.ToUniversalTime().Ticks), ("$alive", entry.IAmAliveTime.ToUniversalTime().Ticks),
                ("$suspect", SerializeSuspects(entry.SuspectTimes)), ("$nextEtag", nextEtag), ("$cid", _clusterId),
                ("$addr", addr), ("$expectedEtag", expectedRowEtag)).ConfigureAwait(false);
            return updated > 0;
        }, CancellationToken.None).ConfigureAwait(false);
    }

    public async Task UpdateIAmAlive(MembershipEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        var connStr = await EnsureSchemaAsync().ConfigureAwait(false);
        await SqliteConnectionHelper.WithGateAsync(_store.SystemWriteGate, async () =>
        {
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
                connStr, "UPDATE orleans_membership SET i_am_alive_time_ticks = $alive WHERE cluster_id = $cid AND silo_address = $addr;",
                CancellationToken.None, ("$alive", entry.IAmAliveTime.ToUniversalTime().Ticks), ("$cid", _clusterId), ("$addr", entry.SiloAddress.ToParsableString())).ConfigureAwait(false);
        }, CancellationToken.None).ConfigureAwait(false);
    }

    private async Task<string> EnsureSchemaAsync()
    {
        var connStr = _store.SystemConnectionString;
        if (Volatile.Read(ref _schemaInitialized) == 1) { return connStr; }
        await SqliteConnectionHelper.WithGateAsync(_store.SystemWriteGate, async () =>
        {
            const string ddl = "CREATE TABLE IF NOT EXISTS orleans_membership (cluster_id TEXT NOT NULL, silo_address TEXT NOT NULL, status INTEGER NOT NULL, proxy_port INTEGER NOT NULL, host_name TEXT NOT NULL, silo_name TEXT NOT NULL, role_name TEXT NOT NULL, update_zone INTEGER NOT NULL, fault_zone INTEGER NOT NULL, start_time_ticks INTEGER NOT NULL, i_am_alive_time_ticks INTEGER NOT NULL, suspect_times_json TEXT NOT NULL, etag TEXT NOT NULL, PRIMARY KEY (cluster_id, silo_address)); CREATE TABLE IF NOT EXISTS orleans_membership_version (cluster_id TEXT NOT NULL PRIMARY KEY, version INTEGER NOT NULL, etag TEXT NOT NULL);";
            _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(connStr, ddl, CancellationToken.None).ConfigureAwait(false);
            Volatile.Write(ref _schemaInitialized, 1);
        }, CancellationToken.None).ConfigureAwait(false);
        return connStr;
    }

    private async Task<TableVersion> ReadOrInitTableVersionAsync(string connStr)
    {
        var existing = await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr, "SELECT version, etag FROM orleans_membership_version WHERE cluster_id = $cid;",
            static r => new TableVersion(r.GetInt32(0), r.GetString(1)), CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false);
        if (existing is not null) { return existing; }
        _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            connStr, "INSERT OR IGNORE INTO orleans_membership_version (cluster_id, version, etag) VALUES ($cid, 0, '0');",
            CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false);
        return await SqliteConnectionHelper.QuerySingleOrDefaultAsync(
            connStr, "SELECT version, etag FROM orleans_membership_version WHERE cluster_id = $cid;",
            static r => new TableVersion(r.GetInt32(0), r.GetString(1)), CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false)
            ?? new TableVersion(0, "0");
    }

    private async ValueTask<bool> TryBumpTableVersionAsync(SqliteConnection conn, SqliteTransaction tx, TableVersion tableVersion)
    {
        _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            conn, tx, "INSERT OR IGNORE INTO orleans_membership_version (cluster_id, version, etag) VALUES ($cid, 0, '0');",
            CancellationToken.None, ("$cid", _clusterId)).ConfigureAwait(false);
        var nextEtag = tableVersion.Version.ToString(CultureInfo.InvariantCulture) + "-" + Guid.NewGuid().ToString("N")[..8];
        var updated = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            conn, tx, "UPDATE orleans_membership_version SET version = $ver, etag = $nextEtag WHERE cluster_id = $cid AND etag = $expected;",
            CancellationToken.None, ("$ver", tableVersion.Version), ("$nextEtag", nextEtag), ("$cid", _clusterId), ("$expected", tableVersion.VersionEtag)).ConfigureAwait(false);
        return updated > 0;
    }

    private async ValueTask InsertEntryAsync(SqliteConnection conn, SqliteTransaction tx, MembershipEntry entry, string etag)
        => _ = await SqliteConnectionHelper.ExecuteNonQueryAsync(
            conn, tx,
            "INSERT INTO orleans_membership (cluster_id, silo_address, status, proxy_port, host_name, silo_name, role_name, update_zone, fault_zone, start_time_ticks, i_am_alive_time_ticks, suspect_times_json, etag) VALUES ($cid, $addr, $status, $proxy, $host, $silo, $role, $uz, $fz, $start, $alive, $suspect, $etag);",
            CancellationToken.None,
            ("$cid", _clusterId), ("$addr", entry.SiloAddress.ToParsableString()), ("$status", (int)entry.Status),
            ("$proxy", entry.ProxyPort), ("$host", entry.HostName ?? string.Empty), ("$silo", entry.SiloName ?? string.Empty),
            ("$role", entry.RoleName ?? string.Empty), ("$uz", entry.UpdateZone), ("$fz", entry.FaultZone),
            ("$start", entry.StartTime.ToUniversalTime().Ticks), ("$alive", entry.IAmAliveTime.ToUniversalTime().Ticks),
            ("$suspect", SerializeSuspects(entry.SuspectTimes)), ("$etag", etag)).ConfigureAwait(false);

    private static Tuple<MembershipEntry, string> ReadMembershipTuple(SqliteDataReader reader) => Tuple.Create(new MembershipEntry
    {
        SiloAddress = SiloAddress.FromParsableString(reader.GetString(0)),
        Status = (SiloStatus)reader.GetInt32(1),
        ProxyPort = reader.GetInt32(2),
        HostName = reader.GetString(3),
        SiloName = reader.GetString(4),
        RoleName = reader.GetString(5),
        UpdateZone = reader.GetInt32(6),
        FaultZone = reader.GetInt32(7),
        StartTime = new DateTime(reader.GetInt64(8), DateTimeKind.Utc),
        IAmAliveTime = new DateTime(reader.GetInt64(9), DateTimeKind.Utc),
        SuspectTimes = DeserializeSuspects(reader.GetString(10)),
    }, reader.GetString(11));

    private static string SerializeSuspects(List<Tuple<SiloAddress, DateTime>>? suspects)
        => suspects is null || suspects.Count == 0
            ? "[]"
            : JsonSerializer.Serialize(suspects.Select(static s => new SuspectVoteRecord(s.Item1.ToParsableString(), s.Item2.ToUniversalTime().Ticks)).ToList(), SqliteMembershipJsonContext.Default.ListSuspectVoteRecord);

    private static List<Tuple<SiloAddress, DateTime>> DeserializeSuspects(string json)
        => string.IsNullOrWhiteSpace(json) || json == "[]"
            ? []
            : [.. (JsonSerializer.Deserialize(json, SqliteMembershipJsonContext.Default.ListSuspectVoteRecord) ?? []).Select(static r => Tuple.Create(SiloAddress.FromParsableString(r.SiloAddress), new DateTime(r.TimestampTicks, DateTimeKind.Utc)))];
}
