using IntoChat.Access;
using IntoChat.Contracts;
using Microsoft.Extensions.Options;

namespace IntoChat.Modules.Postgres.Tables;

internal enum TablePlacementKind { Shared, BrainDatabase, Connection }

[GenerateSerializer, Alias("postgres.table-placement")]
internal sealed record TablePlacement([property: Id(0)] TablePlacementKind Kind, [property: Id(1)] string? Name = null)
{
    public static readonly TablePlacement Shared = new(TablePlacementKind.Shared);
    public static TablePlacement BrainDatabase(string name) => new(TablePlacementKind.BrainDatabase, name);
    public static TablePlacement Connection(string key) => new(TablePlacementKind.Connection, key);
}

internal readonly record struct TableOwner(string BrainId, string AppId)
{
    private const string Segment = "tables";

    public string Key => new NeuronId(
        BrainId is ['@', .. var sys] ? DigitalBrain.BrainId.System(sys) : new DigitalBrain.BrainId(BrainId),
        Segment,
        Uri.EscapeDataString(AppId)).ToString();

    public static TableOwner Parse(string key)
    {
        if (key.Split('/') is not [var brain, Segment, var app] || !DigitalBrain.BrainId.IsValid(brain))
        {
            throw new UnauthorizedAccessException("This storage key does not name a brain and an app.");
        }
        var owner = new TableOwner(brain, Uri.UnescapeDataString(app));
        if (string.IsNullOrWhiteSpace(owner.AppId) || owner.Key != key)
        {
            throw new UnauthorizedAccessException("This storage key does not name a brain and an app.");
        }
        return owner;
    }

    public static TableOwner Current(Caller? caller)
    {
        if (caller is null) { throw new UnauthorizedAccessException("A brain and app caller is required."); }
        if (caller.Software is { } software && !string.IsNullOrWhiteSpace(software.Name))
        {
            return new(caller.Brain.Value, "app." + software.Name);
        }
        if (!CallerRules.IsApp(caller, out var app) || string.IsNullOrWhiteSpace(app))
        {
            throw new UnauthorizedAccessException("A brain and app caller is required.");
        }
        return new(caller.Brain.Value, app);
    }
}

internal interface ITableStore
{
    Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct);
    Task DropAsync(TablePlacement placement, string table, CancellationToken ct);
    Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct);
    Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct);
    Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct);
    Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct);
}

internal interface ITablePlacements
{
    Task<TablePlacement> Resolve(TableOwner owner, CancellationToken ct);
}

internal sealed class TablePlacements(IOptions<PostgresModuleOptions> options, BrainDatabases databases, AppTablesSlot slot) : ITablePlacements
{
    public async Task<TablePlacement> Resolve(TableOwner owner, CancellationToken ct)
    {
        if (await slot.BoundConnection(owner).ConfigureAwait(false) is { } key) { return TablePlacement.Connection(key); }
        return options.Value.Isolation == PostgresIsolation.DatabasePerBrain
            ? TablePlacement.BrainDatabase(await databases.Ensure(owner.BrainId, ct).ConfigureAwait(false))
            : TablePlacement.Shared;
    }
}

[NeuronAlias("postgres.table-index"), DefaultNeuronType(TableIndexNeuron.GrainType)]
internal interface ITableIndex
{
    [global::Orleans.Concurrency.ReadOnly] Task<string[]> ReadTables();
    [global::Orleans.Concurrency.AlwaysInterleave] Task Register(string tableId);
    [global::Orleans.Concurrency.AlwaysInterleave] Task RequireOpen();
    Task Retire();
    Task Reopen();
}

[NeuronAlias("postgres.table-lifetime"), DefaultNeuronType(TableNeuron.GrainType)]
internal interface ITableLifetime
{
    [global::Orleans.Concurrency.OneWay] Task Retire(string owner);
}

[NeuronAlias("postgres.table-descriptor"), DefaultNeuronType(TableNeuron.GrainType)]
internal interface ITableDescriptor
{
    Task<TableDescription> Describe(string owner);
}

[GenerateSerializer, Alias("postgres.table-description")]
internal sealed record TableDescription(
    [property: Id(0)] string AppId,
    [property: Id(1)] string TableId,
    [property: Id(2)] TablePlacement Placement,
    [property: Id(3)] AcceptedTable Table);

[NeuronAlias("postgres.table-host"), DefaultNeuronType(PostgresServerNeuron.GrainType)]
internal interface IPostgresTableHost
{
    Task Define(string table, TableDefinition definition);
    Task Drop(string table);
    Task<bool> Upsert(string table, TableDefinition definition, TableValue[] key, TableValue[] values);
    Task<bool> Delete(string table, TableDefinition definition, TableValue[] key);
    Task<TableValue[]?> Read(string table, TableDefinition definition, TableValue[] key);
    Task<TableValue[][]> Page(string table, TableDefinition definition, int offset, int limit);
}

internal sealed class ConnectionTableStores
{
    public ITableStore ForConnectionString(string connectionString) => new TableStore(connectionString);
}
