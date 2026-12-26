using Microsoft.Extensions.DependencyInjection;
using IntoChat.Invocation;
using IntoChat.Contracts;
using IntoChat.UI;
using Orleans;
using Orleans.Concurrency;
using Orleans.Runtime;

namespace IntoChat.Postgres.Tables;

[GenerateSerializer, Alias("postgres.table-index-state")]
internal sealed record TableIndexState
{
    [Id(0)] public string[] Tables { get; init; } = [];
    [Id(1)] public bool Retired { get; init; }
}

internal interface ITableIndexGrain : ITableIndex, IGrainWithStringKey
{
    [ReadOnly]
    new Task<string[]> ReadTables();

    [ReadOnly]
    new Task RequireOpen();
}

[GrainType(GrainType)]
internal sealed class TableIndexNeuron(
    [PersistentState("postgres-table-index", "brain-state")] IPersistentState<TableIndexState> state)
    : Neuron<TableIndexState>(state), ITableIndexGrain
{
    public const string GrainType = "postgres.tables";
    private string OwnerKey => $"{Id.Brain.Value}/{Id.Key}";

    public Task<string[]> ReadTables()
    {
        this.RequireSameBrain(() => new UnauthorizedAccessException("This storage belongs to another brain."));
        return Task.FromResult(State.Tables.ToArray());
    }

    public Task RequireOpen()
    {
        if (State.Retired) { throw new InvalidOperationException("This app's storage has been retired."); }
        return Task.CompletedTask;
    }

    public async Task Register(string tableId)
    {
        await RequireOpen().ConfigureAwait(true);
        if (State.Tables.Contains(tableId, StringComparer.Ordinal)) { return; }
        await Store(State with { Tables = [.. State.Tables, tableId] }).ConfigureAwait(true);
    }

    public async Task Retire()
    {
        if (!State.Retired) { await Store(State with { Retired = true }).ConfigureAwait(true); }
        foreach (var table in State.Tables)
        {
            await Services.GetRequiredService<IGrainBrainResolver>().ResolveBrain(Id.Brain).Get<ITableLifetime>(PlainNeuronContracts.IdOf(typeof(ITableLifetime), table)).Retire(OwnerKey).ConfigureAwait(true);
        }
    }

    public async Task Reopen()
    {
        if (State.Retired) { await Store(new()).ConfigureAwait(true); }
    }
}
