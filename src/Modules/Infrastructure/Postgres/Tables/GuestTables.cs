using System.Text.Json;
using DigitalBrain.Brains;

namespace IntoChat.OS.Modules.Postgres.Tables;

internal sealed class GuestTables(Func<IBrainResidencyRegistry?> registry, TimeProvider? clock = null)
{
    internal const int MaxTablesPerBrain = 64;
    internal const int MaxRowsPerTable = 5_000;
    internal static readonly TimeSpan Unclaimed = BrainResidency.Ephemeral.DefaultIdleTtl;
    private static readonly TimeSpan SweepEvery = TimeSpan.FromMinutes(1);

    private readonly TimeProvider _time = clock ?? TimeProvider.System;
    private readonly Lock _gate = new();
    private readonly Dictionary<string, BrainTables> _brains = new(StringComparer.Ordinal);
    private DateTimeOffset _nextSweep = DateTimeOffset.MinValue;

    public ITableStore? Route(string brain, ITableStore durable)
    {
        ArgumentNullException.ThrowIfNull(durable);
        var ephemeral = IsEphemeral(brain);
        lock (_gate)
        {
            Sweep();
            if (ephemeral) { return new Ram(this, brain); }
            return _brains.ContainsKey(brain) ? new Promoting(this, brain, durable) : null;
        }
    }

    internal int TableCount(string brain) { lock (_gate) { return _brains.TryGetValue(brain, out var tables) ? tables.Tables.Count : 0; } }

    public bool IsEphemeral(string brain) => registry() is { } live && live.TryGetEphemeral(brain, out _);

    private void Sweep()
    {
        var now = _time.GetUtcNow();
        if (now < _nextSweep) { return; }
        _nextSweep = now + SweepEvery;
        foreach (var (brain, tables) in _brains.ToArray())
        {
            if (now - tables.LastAccess >= Unclaimed && !IsEphemeral(brain)) { _brains.Remove(brain); }
        }
    }

    private T With<T>(string brain, bool create, Func<BrainTables, T> action)
    {
        lock (_gate)
        {
            if (!_brains.TryGetValue(brain, out var tables))
            {
                if (!create) { throw new PostgresQueryException("Define the table first."); }
                _brains[brain] = tables = new();
            }
            tables.LastAccess = _time.GetUtcNow();
            return action(tables);
        }
    }

    private TableEntry? Take(string brain, string table, TablePlacement? placement = null)
    {
        lock (_gate)
        {
            if (!_brains.TryGetValue(brain, out var tables)) { return null; }
            (TablePlacement Placement, string Table) key = placement is { } exact ? (exact, table) : tables.Tables.Keys.FirstOrDefault(k => k.Table == table);
            if (key.Placement is null || !tables.Tables.Remove(key, out var entry)) { return null; }
            if (tables.Tables.Count == 0) { _brains.Remove(brain); }
            return entry;
        }
    }

    private void Restore(string brain, string table, TableEntry entry)
    {
        lock (_gate)
        {
            if (!_brains.TryGetValue(brain, out var tables)) { _brains[brain] = tables = new() { LastAccess = _time.GetUtcNow() }; }
            tables.Tables.TryAdd((entry.Placement, table), entry);
        }
    }

    private sealed class BrainTables
    {
        public Dictionary<(TablePlacement Placement, string Table), TableEntry> Tables { get; } = [];
        public DateTimeOffset LastAccess { get; set; }
    }

    private sealed class TableEntry(TablePlacement placement, TableDefinition definition)
    {
        public TablePlacement Placement { get; } = placement;
        public TableDefinition Definition { get; } = definition;
        public Dictionary<string, TableValue[]> Rows { get; } = new(StringComparer.Ordinal);
        public IEnumerable<TableValue[]> Ordered() => Rows.OrderBy(static p => p.Key, StringComparer.Ordinal).Select(static p => p.Value);
    }

    private sealed class Ram(GuestTables owner, string brain) : ITableStore
    {
        public Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct)
        {
            var normalized = TablePolicy.Validate(definition);
            owner.With(brain, create: true, tables =>
            {
                if (tables.Tables.TryGetValue((placement, table), out var existing))
                {
                    if (!TablePolicy.Compatible(existing.Definition, normalized)) { throw new PostgresQueryException("Incompatible existing table schema; migrations are not supported."); }
                    return true;
                }
                if (tables.Tables.Count >= MaxTablesPerBrain) { throw new PostgresQueryException($"A guest brain keeps at most {MaxTablesPerBrain} tables; save your brain to store more."); }
                tables.Tables[(placement, table)] = new(placement, normalized);
                return true;
            });
            return Task.CompletedTask;
        }

        public Task DropAsync(TablePlacement placement, string table, CancellationToken ct) { owner.Take(brain, table, placement); return Task.CompletedTask; }

        public Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct)
            => Task.FromResult(owner.With(brain, create: false, tables => UpsertEntry(Require(tables, placement, table), definition, key, values)));

        private static bool UpsertEntry(TableEntry entry, TableDefinition definition, TableValue[] key, TableValue[] values)
        {
            var pk = Key(definition, key);
            var next = Row(key, values);
            if (entry.Rows.TryGetValue(pk, out var existing) && (values.Length == 0 || existing.SequenceEqual(next))) { return false; }
            if (!entry.Rows.ContainsKey(pk) && entry.Rows.Count >= MaxRowsPerTable)
            {
                throw new PostgresQueryException($"A guest table keeps at most {MaxRowsPerTable} rows; save your brain to store more.");
            }
            entry.Rows[pk] = next;
            return true;
        }

        public Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
            => Task.FromResult(owner.With(brain, create: false, tables => Require(tables, placement, table).Rows.Remove(Key(definition, key))));

        public Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
            => Task.FromResult(owner.With(brain, create: false, tables => Require(tables, placement, table).Rows.TryGetValue(Key(definition, key), out var row) ? Clone(row) : null));

        public Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct)
            => Task.FromResult(owner.With(brain, create: false, tables => Require(tables, placement, table).Ordered().Skip(offset).Take(limit).Select(Clone).ToArray()));

        private static TableEntry Require(BrainTables tables, TablePlacement placement, string table)
            => tables.Tables.TryGetValue((placement, table), out var entry) ? entry : throw new PostgresQueryException($"Table '{table}' does not exist.");

        private static string Key(TableDefinition definition, TableValue[] key)
        {
            var byColumn = key.ToDictionary(static v => v.Column, static v => Normalize(v.Json), StringComparer.Ordinal);
            return string.Join('\0', definition.PrimaryKey.Select(column => byColumn[column]));
        }

        private static TableValue[] Row(TableValue[] key, TableValue[] values)
            => [.. key.Concat(values).OrderBy(static v => v.Column, StringComparer.Ordinal).Select(static v => new TableValue(v.Column, Normalize(v.Json)))];

        private static TableValue[] Clone(TableValue[] row) => [.. row.Select(static v => new TableValue(v.Column, v.Json))];

        private static string Normalize(string json) { using var doc = JsonDocument.Parse(json); return doc.RootElement.GetRawText(); }
    }

    private sealed class Promoting(GuestTables owner, string brain, ITableStore durable) : ITableStore
    {
        private async Task PromoteAsync(TablePlacement placement, string table, CancellationToken ct)
        {
            if (owner.Take(brain, table) is not { } entry) { return; }
            try
            {
                await durable.DefineAsync(placement, table, entry.Definition, ct).ConfigureAwait(false);
                var keys = entry.Definition.PrimaryKey.ToHashSet(StringComparer.Ordinal);
                foreach (var row in entry.Ordered())
                {
                    await durable.UpsertAsync(placement, table, entry.Definition, [.. row.Where(v => keys.Contains(v.Column))], [.. row.Where(v => !keys.Contains(v.Column))], ct).ConfigureAwait(false);
                }
            }
            catch { owner.Restore(brain, table, entry); throw; }
        }

        public async Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct)
        { await PromoteAsync(placement, table, ct).ConfigureAwait(false); await durable.DefineAsync(placement, table, definition, ct).ConfigureAwait(false); }

        public Task DropAsync(TablePlacement placement, string table, CancellationToken ct) { owner.Take(brain, table); return durable.DropAsync(placement, table, ct); }

        public async Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct)
        { await PromoteAsync(placement, table, ct).ConfigureAwait(false); return await durable.UpsertAsync(placement, table, definition, key, values, ct).ConfigureAwait(false); }

        public async Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
        { await PromoteAsync(placement, table, ct).ConfigureAwait(false); return await durable.DeleteAsync(placement, table, definition, key, ct).ConfigureAwait(false); }

        public async Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct)
        { await PromoteAsync(placement, table, ct).ConfigureAwait(false); return await durable.ReadAsync(placement, table, definition, key, ct).ConfigureAwait(false); }

        public async Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct)
        { await PromoteAsync(placement, table, ct).ConfigureAwait(false); return await durable.PageAsync(placement, table, definition, offset, limit, ct).ConfigureAwait(false); }
    }
}
