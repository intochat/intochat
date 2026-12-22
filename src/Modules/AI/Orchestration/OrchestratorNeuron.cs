using IntoChat.OS.Invocation;
using IntoChat.OS.Neurons;

namespace IntoChat.OS.Modules.AI;

[GenerateSerializer, Alias("ai.orchestrator.state")]
internal sealed record OrchestratorState
{
    [Id(0)] public Orchestration? Current { get; init; }
    [Id(1)] public Orchestration[] Index { get; init; } = [];

    public OrchestratorState UpsertIndex(Orchestration item)
    {
        var next = Index
            .Where(x => !string.Equals(x.Id, item.Id, StringComparison.Ordinal))
            .TakeLast(OrchestratorDomain.MaxIndexEntries - 1)
            .Append(item)
            .ToArray();
        return this with { Index = next };
    }

    public Orchestration? FindInIndex(string orchestrationId)
        => Array.Find(Index, x => string.Equals(x.Id, orchestrationId, StringComparison.Ordinal));
}

[Neuron("ai.orchestrator"), DurableNeuron]
internal sealed partial class OrchestratorNeuron : Neuron<OrchestratorState>, IOrchestrator
{
    static OrchestratorNeuron() => RuntimeProtocol.Register(OrchestrationJsonContext.Default);

    private bool IsIndex => string.Equals(Id.Key, IOrchestrator.IndexKey, StringComparison.Ordinal);

    [On]
    public async Task OnChanged(OrchestrationChanged signal)
    {
        if (!IsIndex) { return; }
        await Store(State.UpsertIndex(signal.Orchestration));
    }

    public async Task RecordIndex(Orchestration orchestration, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(orchestration);
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (!IsIndex)
        {
            await Brain.Get<IOrchestrator>(IOrchestrator.IndexKey).RecordIndex(orchestration, ct);
            return;
        }

        await Save(State.UpsertIndex(orchestration), [new OrchestrationChanged(orchestration)]);
    }

    public async Task<Orchestration> Start(
        string owner,
        string key,
        string title,
        string conversationKey,
        OrchestrationTaskSpec[]? tasks = null,
        string? parentId = null,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (IsIndex)
        {
            var id = OrchestrationId.From(owner, key).Value;
            var created = await Brain.Get<IOrchestrator>(id).Start(owner, key, title, conversationKey, tasks, parentId, ct);
            await Store(State.UpsertIndex(created));
            return created;
        }

        var next = OrchestratorDomain.Create(Id.Key, owner, key, title, conversationKey, tasks, parentId, Context.Time.GetUtcNow());
        await Save(State with { Current = next }, [new OrchestrationChanged(next)]);
        await SyncToIndexAsync(next, ct);
        return next;
    }

    public async Task<Orchestration> UpdateTask(OrchestrationTaskPatch patch, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (IsIndex) { throw new InvalidOperationException("Call UpdateTask on a keyed IOrchestrator instance."); }
        var current = RequireCurrent();
        var next = OrchestratorDomain.ApplyPatch(current, patch, Context.Time.GetUtcNow());
        await Save(State with { Current = next }, [new OrchestrationChanged(next)]);
        await SyncToIndexAsync(next, ct);
        return next;
    }

    public async Task<Orchestration> Steer(OrchestrationSteer steer, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (IsIndex) { throw new InvalidOperationException("Call Steer on a keyed IOrchestrator instance."); }
        var current = RequireCurrent();
        var next = OrchestratorDomain.ApplySteer(current, steer, Context.Time.GetUtcNow());
        await Save(State with { Current = next }, [new OrchestrationChanged(next), new OrchestrationSteered(next.Id, steer)]);
        await SyncToIndexAsync(next, ct);
        return next;
    }

    public async Task<Orchestration?> Inspect(string? orchestrationId = null, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (!IsIndex) { return State.Current; }
        if (string.IsNullOrWhiteSpace(orchestrationId)) { return null; }
        return State.FindInIndex(orchestrationId)
            ?? await Brain.Get<IOrchestrator>(orchestrationId).Inspect(null, ct);
    }

    public Task<Orchestration[]> Active(bool includeRecentTerminal = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        RequireSameBrain();
        if (!IsIndex)
        {
            var item = State.Current;
            return Task.FromResult<Orchestration[]>(item is not null && (includeRecentTerminal || item.IsActive) ? [item] : []);
        }

        var items = includeRecentTerminal
            ? State.Index
            : State.Index.Where(static x => x.IsActive).ToArray();
        return Task.FromResult(items);
    }

    private Orchestration RequireCurrent()
        => State.Current ?? throw new InvalidOperationException($"Orchestration '{Id.Key}' has not been started.");

    private Task SyncToIndexAsync(Orchestration next, CancellationToken ct)
        => IsIndex ? Task.CompletedTask : Brain.Get<IOrchestrator>(IOrchestrator.IndexKey).RecordIndex(next, ct);
}
