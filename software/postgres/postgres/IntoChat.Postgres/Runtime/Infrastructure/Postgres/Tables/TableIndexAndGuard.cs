using System.Text.Json;
using IntoChat.Access;
using IntoChat.Contracts;
using IntoChat.Invocation;
using IntoChat.State;
using IntoChat.UI;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Modules.Postgres.Tables;

[GenerateSerializer, Alias("postgres.table-index-state"), ExportableState]
internal sealed record TableIndexState
{
    [Id(0)] public string[] Tables { get; init; } = [];
    [Id(1)] public bool Retired { get; init; }
}

internal interface ITableIndexGrain : ITableIndex, IGrainWithStringKey;

[GrainType(GrainType)]
internal sealed class TableIndexNeuron(
    [PersistentState("postgres-table-index", "brain-state")] IPersistentState<TableIndexState> state)
    : AggregateGrainBase<TableIndexState>(state), ITableIndexGrain
{
    public const string GrainType = "postgres.tables";
    private readonly SemaphoreSlim _writes = new(1, 1);
    private string OwnerKey => $"{Id.Brain.Value}/{Id.Key}";

    public Task<string[]> ReadTables() => Task.FromResult(State.Tables.ToArray());

    public Task RequireOpen()
    {
        if (State.Retired) { throw new InvalidOperationException("This app's storage has been retired."); }
        return Task.CompletedTask;
    }

    public async Task Register(string tableId)
    {
        await _writes.WaitAsync().ConfigureAwait(true);
        try
        {
            await RequireOpen().ConfigureAwait(true);
            if (State.Tables.Contains(tableId, StringComparer.Ordinal)) { return; }
            await Store(State with { Tables = [.. State.Tables, tableId] }).ConfigureAwait(true);
        }
        finally { _writes.Release(); }
    }

    public async Task Retire()
    {
        await _writes.WaitAsync().ConfigureAwait(true);
        try { if (!State.Retired) { await Store(State with { Retired = true }).ConfigureAwait(true); } }
        finally { _writes.Release(); }
        foreach (var table in State.Tables)
        {
            await Brain.Get<ITableLifetime>(PlainNeuronContracts.IdOf(typeof(ITableLifetime), table)).Retire(OwnerKey).ConfigureAwait(true);
        }
    }

    public async Task Reopen()
    {
        await _writes.WaitAsync().ConfigureAwait(true);
        try { if (State.Retired) { await Store(new()).ConfigureAwait(true); } }
        finally { _writes.Release(); }
    }

    public override Task OnDeactivateAsync(DeactivationReason reason, CancellationToken cancellationToken)
    {
        _writes.Dispose();
        return base.OnDeactivateAsync(reason, cancellationToken);
    }
}

internal sealed class TableLifecycleGuard(ICallerAmbient callers) : IIncomingGrainCallFilter
{
    private static readonly string Lifetime = NeuronProxy.ContractName(typeof(ITableLifetime));
    private static readonly string Index = NeuronProxy.ContractName(typeof(ITableIndex));

    public async Task Invoke(IIncomingGrainCallContext context)
    {
        if (context.Request.GetArgumentCount() > 0 && context.Request.GetArgument(0) is RuntimeInvocation call)
        {
            if (string.Equals(call.Contract, Index, StringComparison.Ordinal)) { CheckIndex(context, call, callers.Current); }
            else if (string.Equals(call.Contract, Lifetime, StringComparison.Ordinal)) { CheckLifetime(context, call); }
        }
        await context.Invoke().ConfigureAwait(false);
    }

    private static void CheckIndex(IIncomingGrainCallContext context, RuntimeInvocation call, Caller? caller)
    {
        var owner = OwnerOf(context.TargetId.Key.ToString()!);
        if (owner.BrainId != IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId()) { throw new UnauthorizedAccessException("This storage belongs to another brain."); }
        if (call.Method == nameof(ITableIndex.ReadTables))
        {
            if (caller is null || CallerRules.IsApp(caller, out _)) { throw new UnauthorizedAccessException("Only trusted host code may read app storage."); }
            return;
        }
        var expected = call.Method is nameof(ITableIndex.Retire) or nameof(ITableIndex.Reopen) ? "apps.app2" : TableNeuron.GrainType;
        var source = SourceOf(context.SourceId);
        if (source is null || source.Value.Type != expected) { throw new UnauthorizedAccessException("Only the owning module may change table lifetime."); }
        if (call.Method == nameof(ITableIndex.Register)
            && (call.Arguments is not [var argument] || argument.ValueKind != JsonValueKind.String || source.Value.Key != argument.GetString()))
        {
            throw new UnauthorizedAccessException("A table can only register itself.");
        }
    }

    private static void CheckLifetime(IIncomingGrainCallContext context, RuntimeInvocation call)
    {
        var source = SourceOf(context.SourceId);
        if (source is null || source.Value.Type != TableIndexNeuron.GrainType) { throw new UnauthorizedAccessException("Only the owning module may change table lifetime."); }
        var ownerKey = call.Arguments is [var argument] && argument.ValueKind == JsonValueKind.String ? argument.GetString()! : string.Empty;
        var owner = TableOwner.Parse(ownerKey);
        if (owner.BrainId != IntoChat.Host.Runtime.OrleansCallerAmbient.CurrentBrainId()) { throw new UnauthorizedAccessException("This storage belongs to another brain."); }
        if (source.Value.Key != ownerKey) { throw new UnauthorizedAccessException("This table belongs to another owner."); }
    }

    private static TableOwner OwnerOf(string hostKey)
        => NeuronId.TryParse(hostKey, out var id) && id.Type == TableIndexNeuron.GrainType
            ? TableOwner.Parse(id.FullKey())
            : throw new UnauthorizedAccessException("This storage key does not name a brain and an app.");

    private static (string Type, string Key)? SourceOf(GrainId? source)
    {
        if (source is not { } id) { return null; }
        var type = id.Type.ToString()!;
        var key = id.Key.ToString()!;
        if (type.StartsWith("neuron.host", StringComparison.Ordinal))
        {
            return NeuronId.TryParse(key, out var neuron) ? (neuron.Type, neuron.FullKey()) : null;
        }
        return (type, key);
    }
}
