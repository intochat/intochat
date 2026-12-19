using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Errors;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Postgres.Tables.Signals;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Postgres.Tables;

[GenerateSerializer, Alias("postgres.table-state"), ExportableState]
internal sealed partial record TableState
{
    [Id(0)] public string? Owner { get; init; }
    [Id(1)] public AcceptedTable? Accepted { get; init; }
    [Id(2)] public TablePlacement? Placement { get; init; }
    [Id(3)] public TableDefinition? Pending { get; init; }
    [Id(4)] public string? PhysicalTable { get; init; }
}

[Signal("postgres.table.pending")]
internal sealed partial record TablePending(string Table) : Signal;

[Signal("postgres.table.retired")]
internal sealed partial record TableRetired(string Table) : Signal;

[Signal("postgres.table.placed")]
internal sealed partial record TablePlaced(string Table) : Signal;

[Neuron(GrainType)]
internal sealed partial class TableNeuron(
    ITableStore provider,
    ITablePlacements placements,
    ILogger<TableNeuron>? logger = null,
    EdgeAuthority? edge = null,
    GuestTables? guests = null)
    : Neuron<TableState>, ITable, ITableLifetime, ITableDescriptor
{
    public const string GrainType = "postgres.table";
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<TableNeuron>.Instance;
    private string FullKey => $"{Id.Brain.Value}/{Id.Key}";
    private TablePlacement Pinned => State.Placement ?? TablePlacement.Shared;

    protected override Task AdmitSynapse(DigitalBrain.Kernel.SynapseRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        if (request.Subscriber.Brain != Id.Brain) { throw new UnauthorizedAccessException("This table belongs to another brain or app."); }
        var subscriber = TableOwner.Current(Context.Caller);
        if (!BrainScope.IsValidId(subscriber.BrainId)) { throw new UnauthorizedAccessException("A brain and app caller is required."); }
        if (State.Owner is { } owner && owner != subscriber.Key) { throw new UnauthorizedAccessException("This table belongs to another brain or app."); }
        return Task.CompletedTask;
    }

    private string Scope()
    {
        var caller = RequireCaller();
        if (caller.Brain != Id.Brain) { return State.Owner ?? throw new UnauthorizedAccessException("offer.none: this table has not been defined yet."); }
        var scope = TableOwner.Current(caller).Key;
        if (State.Owner is { } owner && owner != scope) { throw new UnauthorizedAccessException("This table belongs to another brain or app."); }
        return scope;
    }

    private async Task<AcceptedTable> CurrentAsync()
    {
        var scope = Scope();
        using var _ = IsSameBrainCaller() ? null : edge?.Enter(edge.Module("postgres", Id.Brain));
        await TablesForOwner(scope).RequireOpen().ConfigureAwait(true);
        var accepted = State.Accepted ?? throw new PostgresQueryException("Define the table first.");
        if (State.Placement is null && State.Owner is { } owner && guests is not null && !guests.IsEphemeral(Id.Brain.Value))
        {
            var placement = await placements.Resolve(TableOwner.Parse(owner), CancellationToken.None).ConfigureAwait(true);
            await Save(State with { Placement = placement }, new TablePlaced(accepted.Table)).ConfigureAwait(true);
        }
        return accepted;
    }

    private ITableStore Tables(TablePlacement placement)
    {
        var durable = placement.Kind == TablePlacementKind.Connection
            ? new HostedTables(Brain.Get<IPostgresTableHost>(ConnectionKeys.IdFor(placement.Name!)))
            : provider;
        return guests?.Route(Id.Brain.Value, durable) ?? durable;
    }

    private ITableIndex TablesForOwner(string owner)
    {
        var brain = BrainKey.ScopeOf(owner) ?? throw new UnauthorizedAccessException("This storage key does not name a brain.");
        return Brain.Get<ITableIndex>(new NeuronId(new BrainId(brain), TableIndexNeuron.GrainType, owner[(brain.Length + 1)..]));
    }

    public async Task Retire(string owner)
    {
        RequireSameBrain(() => new UnauthorizedAccessException("Only the owning brain may retire a table."));
        if (State.Owner != owner) { return; }
        var table = State.Accepted?.Table ?? State.PhysicalTable ?? TablePolicy.PhysicalName(owner, FullKey);
        try { await Tables(Pinned).DropAsync(Pinned, table, CancellationToken.None).ConfigureAwait(true); }
        catch (Exception error) when (Pinned.Kind == TablePlacementKind.Connection && error is ServiceUnavailableException or UnauthorizedAccessException)
        {
            WarnDropUnreachableConnection(_logger, error);
        }
        await Save(new(), new TableRetired(table)).ConfigureAwait(true);
    }

    public async Task<AcceptedTable> Define(TableDefinition definition)
    {
        RequireSameBrain(() => new UnauthorizedAccessException("Only the owning brain may define a table."));
        var scope = Scope();
        var normalized = TablePolicy.Validate(definition);
        await TablesForOwner(scope).RequireOpen().ConfigureAwait(true);
        if (State.Accepted is { } accepted)
        {
            if (!TablePolicy.Compatible(accepted.Definition, normalized)) { throw new PostgresQueryException("Incompatible table redefinition; migrations are not supported."); }
            await TablesForOwner(scope).Register(FullKey).ConfigureAwait(true);
            return accepted;
        }
        return await DefineNewTableAsync(scope, normalized).ConfigureAwait(true);
    }

    private async Task<AcceptedTable> DefineNewTableAsync(string scope, TableDefinition normalized)
    {
        var table = State.PhysicalTable ?? TablePolicy.PhysicalName(scope, FullKey);
        if (State.Pending is { } pending && !TablePolicy.Compatible(pending, normalized))
        {
            throw new PostgresQueryException("Incompatible table redefinition; migrations are not supported.");
        }
        var guest = guests?.IsEphemeral(Id.Brain.Value) == true;
        var placement = State.Placement ?? (guest ? null : await placements.Resolve(TableOwner.Current(Context.Caller), CancellationToken.None).ConfigureAwait(true));
        await TablesForOwner(scope).Register(FullKey).ConfigureAwait(true);
        await Save(State with { Owner = scope, Placement = placement, Pending = normalized }, new TablePending(table)).ConfigureAwait(true);
        await Tables(placement ?? TablePlacement.Shared).DefineAsync(placement ?? TablePlacement.Shared, table, normalized, CancellationToken.None).ConfigureAwait(true);
        var result = new AcceptedTable(table, normalized, 1);
        await Save(new() { Owner = scope, Accepted = result, Placement = placement }, new TableDefined(table, result.Revision)).ConfigureAwait(true);
        return result;
    }

    public async Task<bool> Upsert(TableValue[] key, TableValue[] values)
    {
        var current = await CurrentAsync().ConfigureAwait(true);
        key = TablePolicy.Values(current.Definition, key, true);
        values = TablePolicy.Values(current.Definition, values, false);
        var changed = await Tables(Pinned).UpsertAsync(Pinned, current.Table, current.Definition, key, values, CancellationToken.None).ConfigureAwait(true);
        if (changed) { await Publish(new RowUpserted(current.Table, key)).ConfigureAwait(true); }
        return changed;
    }

    public async Task<bool> Delete(TableValue[] key)
    {
        var current = await CurrentAsync().ConfigureAwait(true);
        key = TablePolicy.Values(current.Definition, key, true);
        var changed = await Tables(Pinned).DeleteAsync(Pinned, current.Table, current.Definition, key, CancellationToken.None).ConfigureAwait(true);
        if (changed) { await Publish(new RowDeleted(current.Table, key)).ConfigureAwait(true); }
        return changed;
    }

    public async Task<TableValue[]?> Read(TableValue[] key)
    {
        var current = await CurrentAsync().ConfigureAwait(true);
        key = TablePolicy.Values(current.Definition, key, true);
        return await Tables(Pinned).ReadAsync(Pinned, current.Table, current.Definition, key, CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<TableValue[][]> Page(int offset = 0, int limit = 200)
    {
        var current = await CurrentAsync().ConfigureAwait(true);
        if (offset < 0 || limit is < 1 or > PostgresQuery.MaxRowsLimit)
        {
            throw new PostgresQueryException($"Offset must be nonnegative and limit must be 1–{PostgresQuery.MaxRowsLimit}.");
        }
        return await Tables(Pinned).PageAsync(Pinned, current.Table, current.Definition, offset, limit, CancellationToken.None).ConfigureAwait(true);
    }

    public async Task<TableDescription> Describe(string owner)
    {
        if (Context.Caller is not { } caller || CallerRules.IsApp(caller, out _)) { throw new UnauthorizedAccessException("This table belongs to another brain or app."); }
        var scope = TableOwner.Parse(owner);
        if (scope.BrainId != BrainScope.CurrentId() || State.Owner != owner) { throw new UnauthorizedAccessException("This table belongs to another brain or app."); }
        await TablesForOwner(owner).RequireOpen().ConfigureAwait(true);
        var table = State.Accepted ?? throw new PostgresQueryException("This table has not finished being defined.");
        return new(scope.AppId, FullKey, State.Placement ?? TablePlacement.Shared, table);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "Dropping table on unreachable connection while uninstalling.")]
    private static partial void WarnDropUnreachableConnection(ILogger logger, Exception exception);
}

internal sealed class HostedTables(IPostgresTableHost host) : ITableStore
{
    public Task DefineAsync(TablePlacement placement, string table, TableDefinition definition, CancellationToken ct) => host.Define(table, definition);
    public Task DropAsync(TablePlacement placement, string table, CancellationToken ct) => host.Drop(table);
    public Task<bool> UpsertAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, TableValue[] values, CancellationToken ct) => host.Upsert(table, definition, key, values);
    public Task<bool> DeleteAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct) => host.Delete(table, definition, key);
    public Task<TableValue[]?> ReadAsync(TablePlacement placement, string table, TableDefinition definition, TableValue[] key, CancellationToken ct) => host.Read(table, definition, key);
    public Task<TableValue[][]> PageAsync(TablePlacement placement, string table, TableDefinition definition, int offset, int limit, CancellationToken ct) => host.Page(table, definition, offset, limit);
}
