using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Capabilities.Identity;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.RelateDb;

internal static class RelateGraphBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IRelateGraph>(
            IRelateGraph.TypeName,
            static (sp, id) => new RelateGraphNeuron(
                id,
                sp.GetRequiredService<IRelateGraphs>(),
                sp.GetService<IIdentityClient>(),
                sp.GetService<ICallerAmbient>(),
                sp.GetService<IGrainSignalSink>()));
    }
}

[Neuron(IRelateGraph.TypeName), StatelessNeuron]
internal sealed class RelateGraphNeuron(
    NeuronId id,
    IRelateGraphs graphs,
    IIdentityClient? identity = null,
    ICallerAmbient? callerAmbient = null,
    IGrainSignalSink? signalSink = null) : INeuron, IRelateGraph
{
    internal static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(10);
    private const int MaxBoundedRows = 10_000;
    private const int MaxSnapshotNodes = 2_000;
    private const int MaxSnapshotRelationships = 5_000;

    public NeuronId Id => id;

    private IRelateGraphStore Graph => graphs.For(Id.Brain);

    public ValueTask OnDeactivatedAsync(CancellationToken ct = default)
        => graphs is RelateGraphs rg ? new ValueTask(rg.FlushCheckpointAsync(Id.Brain, ct)) : ValueTask.CompletedTask;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    private Caller RequireSameBrain()
    {
        if (callerAmbient?.Current is not { } caller)
        {
            throw new UnauthorizedAccessException($"{Id}: the call carries no caller.");
        }

        return caller.Brain == Id.Brain
            ? caller
            : throw new UnauthorizedAccessException($"{Id}: a caller of brain {caller.Brain} may not call this.");
    }

    private Task Publish(Signal signal)
        => signalSink?.PublishAsync(Id, signal, ephemeral: false) ?? Task.CompletedTask;

    public Task<RelateQueryResult> QueryRead(
        string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 1000, CancellationToken ct = default)
    {
        RequireSameBrain();
        CypherReadOnlyValidator.EnsureReadOnly(cypher);
        var boundedRows = Math.Clamp(maxRows, 1, MaxBoundedRows);
        return RunTimedAsync(token => Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(boundedRows, AllowWrites: false), token), ct);
    }

    public async Task<RelateQueryResult> Mutate(string cypher, IReadOnlyDictionary<string, object?>? parameters = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(Mutate)}").ConfigureAwait(true);
        var result = await RunTimedAsync(token => Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: true), token), ct).ConfigureAwait(true);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public async Task<RelateQueryResult> QueryBoundedAsync(
        string cypher, IReadOnlyDictionary<string, object?>? parameters, RelateQueryBounds bounds, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        ArgumentNullException.ThrowIfNull(bounds);
        if (bounds.AllowWrites) { await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(QueryBoundedAsync)}").ConfigureAwait(true); }
        var clamped = bounds with { MaxRows = Math.Clamp(bounds.MaxRows, 1, MaxBoundedRows) };
        var result = await RunTimedAsync(token => Graph.QueryBoundedAsync(cypher, parameters, clamped, token), ct).ConfigureAwait(true);
        if (bounds.AllowWrites) { await PublishIfMutatedAsync(result).ConfigureAwait(true); }
        return result;
    }

    public async Task<RelateQueryResult> UpsertNodeAsync(
        string label, string keyProperty, object keyValue, IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(UpsertNodeAsync)}").ConfigureAwait(true);
        var result = await RunTimedAsync(token => Graph.UpsertNodeAsync(label, keyProperty, keyValue, properties, token), ct).ConfigureAwait(true);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public async Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel, string fromKeyProperty, object fromKeyValue, string relationshipType, string toLabel, string toKeyProperty, object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null, CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(UpsertRelationshipAsync)}").ConfigureAwait(true);
        var result = await RunTimedAsync(
            token => Graph.UpsertRelationshipAsync(fromLabel, fromKeyProperty, fromKeyValue, relationshipType, toLabel, toKeyProperty, toKeyValue, properties, token), ct).ConfigureAwait(true);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public Task<RelateGraphSnapshot> SnapshotAsync(int maxNodes = 250, int maxRelationships = 500, CancellationToken ct = default)
    {
        RequireSameBrain();
        var boundedNodes = Math.Clamp(maxNodes, 1, MaxSnapshotNodes);
        var boundedRels = Math.Clamp(maxRelationships, 1, MaxSnapshotRelationships);
        return RunTimedAsync(token => Graph.SnapshotAsync(boundedNodes, boundedRels, token), ct);
    }

    public async Task FlushCheckpointAsync(CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(FlushCheckpointAsync)}").ConfigureAwait(true);
        if (graphs is RelateGraphs rg) { await rg.FlushCheckpointAsync(Id.Brain, ct).ConfigureAwait(true); }
    }

    private static async Task<T> RunTimedAsync<T>(Func<CancellationToken, Task<T>> action, CancellationToken ct)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await action(timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
    }

    private async Task RequireWriteAuthorizedAsync(Caller caller, string operation)
    {
        if (caller.Actor is Actor.Kernel or Actor.Module) { return; }
        if (caller.Actor is Actor.Person && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent) { return; }
        if (caller.Actor is Actor.App && identity is not null)
        {
            var request = new CallRequest { TargetNeuron = $"{Id.Type}/{Id.Brain.Value}/{Id.Key}", Operation = operation, TargetScope = Id.Brain.Value, EnforceTarget = true };
            if (await identity.Authorize(caller, request).ConfigureAwait(true) is { Allowed: true }) { return; }
        }
        throw new UnauthorizedAccessException($"{Id}: write access to relate.graph requires a same-brain owner, module, kernel, or authorized grant.");
    }

    private Task PublishIfMutatedAsync(RelateQueryResult result)
    {
        if (!result.Succeeded) { return Task.CompletedTask; }
        var total = result.NodesCreated + result.NodesDeleted + result.RelationshipsCreated + result.RelationshipsDeleted + result.PropertiesSet;
        return total <= 0 ? Task.CompletedTask : Publish(new RelateGraphMutated(
            result.NodesCreated, result.NodesDeleted, result.RelationshipsCreated, result.RelationshipsDeleted, result.PropertiesSet));
    }
}
