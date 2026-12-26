using IntoChat.Sdk.Data;
using Orleans.Runtime;

namespace Postgres.Software.Postgres.Internal;

[GenerateSerializer]
internal sealed class PostgresTableState
{
    [Id(0)] public long Revision { get; set; }
    [Id(1)] public SqlTableDefinition? Definition { get; set; }
    [Id(2)] public Dictionary<string, SqlCell[]> Rows { get; set; } = new(StringComparer.Ordinal);
}

[GrainType(ISqlTable.TypeName)]
internal sealed class PostgresTable(
    [PersistentState("state", BrainStorage.Store)] IPersistentState<PostgresTableState> state,
    [PersistentState("synapses", BrainStorage.Store)] IPersistentState<SynapseTable> synapses)
    : Neuron<PostgresTableState>(state, synapses), ISqlTable
{
    public async Task<long> DefineAsync(SqlTableDefinition definition, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(definition);
        State.Definition = definition;
        State.Revision++;
        await Store(State);
        await Emit(new SqlTableDefined(this.GetPrimaryKeyString(), State.Revision), ct);
        return State.Revision;
    }

    public async Task<bool> UpsertAsync(SqlCell[] key, SqlCell[] values, CancellationToken ct = default)
    {
        var keyStr = FormatKey(key);
        State.Rows[keyStr] = values;
        await Store(State);
        await Emit(new SqlRowUpserted(this.GetPrimaryKeyString(), key), ct);
        return true;
    }

    public Task<SqlCell[]?> ReadAsync(SqlCell[] key, CancellationToken ct = default)
        => Task.FromResult(State.Rows.TryGetValue(FormatKey(key), out var row) ? row : null);

    public Task<SqlCell[][]> PageAsync(int offset = 0, int limit = 200, CancellationToken ct = default)
        => Task.FromResult(State.Rows.Values.Skip(Math.Max(0, offset)).Take(Math.Clamp(limit, 1, 1000)).ToArray());

    public async Task<bool> DeleteAsync(SqlCell[] key, CancellationToken ct = default)
    {
        var removed = State.Rows.Remove(FormatKey(key));
        if (removed)
        {
            await Store(State);
            await Emit(new SqlRowDeleted(this.GetPrimaryKeyString(), key), ct);
        }

        return removed;
    }

    private static string FormatKey(SqlCell[] key)
        => string.Join('|', key.Select(static c => $"{c.Column}={c.JsonValue}"));
}
