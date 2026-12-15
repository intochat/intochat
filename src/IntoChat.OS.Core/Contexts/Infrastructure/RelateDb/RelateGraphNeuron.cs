using DigitalBrain.Access;
using DigitalBrain.Capabilities.Identity;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;

namespace IntoChat.OS.Modules.RelateDb;

/// <summary>
/// Neuron facade over its own brain's embedded RelateDB store so scripts and neurons can run parameterized Cypher 25
/// queries over the standard neuron boundary.
/// </summary>
[Neuron(IRelateGraph.TypeName)]
internal sealed class RelateGraphNeuron(IRelateGraphs graphs, IIdentityClient? identity = null) : Neuron, IRelateGraph
{
    internal static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(10);
    private static readonly TimeSpan CheckpointInterval = TimeSpan.FromSeconds(30);
    private const string CheckpointTimer = "relate.checkpoint";
    private const int MaxBoundedRows = 10_000;
    private const int MaxSnapshotNodes = 2_000;
    private const int MaxSnapshotRelationships = 5_000;

    private IRelateGraphStore Graph => graphs.For(Id.Brain);

    protected override Task OnActivate(CancellationToken cancellationToken)
    {
        if (graphs is RelateGraphs)
        {
            Context.Timers.Start(CheckpointTimer, CheckpointInterval, CheckpointInterval);
        }
        return Task.CompletedTask;
    }

    protected override async Task OnReminder(string name, CancellationToken cancellationToken)
    {
        if (name == CheckpointTimer && graphs is RelateGraphs rg)
        {
            await rg.FlushCheckpointAsync(Id.Brain, cancellationToken).ConfigureAwait(true);
        }
    }

    protected override async Task OnDeactivate(DeactivationCause cause, CancellationToken cancellationToken)
    {
        if (graphs is RelateGraphs rg)
        {
            await rg.FlushCheckpointAsync(Id.Brain, cancellationToken).ConfigureAwait(true);
        }
    }

    public async Task<RelateQueryResult> QueryRead(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        int maxRows = 1000,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        CypherReadOnlyValidator.EnsureReadOnly(cypher);
        var boundedRows = Math.Clamp(maxRows, 1, MaxBoundedRows);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(boundedRows, AllowWrites: false), timeout.Token)
            .WaitAsync(timeout.Token);
    }

    public async Task<RelateQueryResult> Mutate(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters = null,
        CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(Mutate)}").ConfigureAwait(true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        var result = await Graph.QueryBoundedAsync(cypher, parameters, new RelateQueryBounds(1000, AllowWrites: true), timeout.Token)
            .WaitAsync(timeout.Token);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public async Task<RelateQueryResult> QueryBoundedAsync(
        string cypher,
        IReadOnlyDictionary<string, object?>? parameters,
        RelateQueryBounds bounds,
        CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(cypher);
        ArgumentNullException.ThrowIfNull(bounds);
        if (bounds.AllowWrites)
        {
            await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(QueryBoundedAsync)}").ConfigureAwait(true);
        }

        var boundedRows = Math.Clamp(bounds.MaxRows, 1, MaxBoundedRows);
        var clampedBounds = bounds with { MaxRows = boundedRows };
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        var result = await Graph.QueryBoundedAsync(cypher, parameters, clampedBounds, timeout.Token)
            .WaitAsync(timeout.Token);
        if (bounds.AllowWrites)
        {
            await PublishIfMutatedAsync(result).ConfigureAwait(true);
        }

        return result;
    }

    public async Task<RelateQueryResult> UpsertNodeAsync(
        string label,
        string keyProperty,
        object keyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(UpsertNodeAsync)}").ConfigureAwait(true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        var result = await Graph.UpsertNodeAsync(label, keyProperty, keyValue, properties, timeout.Token)
            .WaitAsync(timeout.Token);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public async Task<RelateQueryResult> UpsertRelationshipAsync(
        string fromLabel,
        string fromKeyProperty,
        object fromKeyValue,
        string relationshipType,
        string toLabel,
        string toKeyProperty,
        object toKeyValue,
        IReadOnlyDictionary<string, object?>? properties = null,
        CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(UpsertRelationshipAsync)}").ConfigureAwait(true);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        var result = await Graph.UpsertRelationshipAsync(
            fromLabel,
            fromKeyProperty,
            fromKeyValue,
            relationshipType,
            toLabel,
            toKeyProperty,
            toKeyValue,
            properties,
            timeout.Token).WaitAsync(timeout.Token);
        await PublishIfMutatedAsync(result).ConfigureAwait(true);
        return result;
    }

    public async Task<RelateGraphSnapshot> SnapshotAsync(
        int maxNodes = 250,
        int maxRelationships = 500,
        CancellationToken ct = default)
    {
        RequireSameBrain();
        var boundedNodes = Math.Clamp(maxNodes, 1, MaxSnapshotNodes);
        var boundedRels = Math.Clamp(maxRelationships, 1, MaxSnapshotRelationships);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Graph.SnapshotAsync(boundedNodes, boundedRels, timeout.Token).WaitAsync(timeout.Token);
    }

    public async Task FlushCheckpointAsync(CancellationToken ct = default)
    {
        var caller = RequireSameBrain();
        await RequireWriteAuthorizedAsync(caller, $"{IRelateGraph.TypeName}.{nameof(FlushCheckpointAsync)}").ConfigureAwait(true);
        if (graphs is RelateGraphs rg)
        {
            await rg.FlushCheckpointAsync(Id.Brain, ct).ConfigureAwait(true);
        }
    }

    private async Task RequireWriteAuthorizedAsync(Caller caller, string operation)
    {
        if (caller.Actor is Actor.Kernel or Actor.Module)
        {
            return;
        }

        if (caller.Actor is Actor.Person && caller.IsPersonInPerson(Id.Brain) && caller.IsOwnerPresent)
        {
            return;
        }

        if (caller.Actor is Actor.App && identity is not null)
        {
            var request = new CallRequest
            {
                TargetNeuron = $"{Id.Type}/{Id.Brain.Value}/{Id.Key}",
                Operation = operation,
                TargetScope = Id.Brain.Value,
                EnforceTarget = true,
            };
            var decision = await identity.Authorize(caller, request).ConfigureAwait(true);
            if (decision is { Allowed: true })
            {
                return;
            }
        }

        throw new UnauthorizedAccessException(
            $"{Id}: write access to relate.graph requires a same-brain owner, module, kernel, or authorized grant.");
    }

    private Task PublishIfMutatedAsync(RelateQueryResult result)
    {
        if (!result.Succeeded)
        {
            return Task.CompletedTask;
        }

        var totalChanges = result.NodesCreated
            + result.NodesDeleted
            + result.RelationshipsCreated
            + result.RelationshipsDeleted
            + result.PropertiesSet;
        if (totalChanges <= 0)
        {
            return Task.CompletedTask;
        }

        return Publish(new RelateGraphMutated(
            result.NodesCreated,
            result.NodesDeleted,
            result.RelationshipsCreated,
            result.RelationshipsDeleted,
            result.PropertiesSet));
    }
}
