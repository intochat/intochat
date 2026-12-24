using System.Runtime.CompilerServices;
using IntoChat.Access;
using IntoChat.Invocation;
using IntoChat.Neurons;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Modules.RelateDb;

internal static class RelateGraphReadBridgeRegistration
{
#pragma warning disable CA2255
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void Register()
    {
        ContractGrainBridge.RegisterStateless<IRelateGraphRead>(
            IRelateGraphRead.TypeName,
            static (sp, id) => new RelateGraphReadNeuron(
                id,
                sp,
                sp.GetService<ICallerAmbient>()));
    }
}

[Neuron(IRelateGraphRead.TypeName), StatelessNeuron]
internal sealed class RelateGraphReadNeuron(
    NeuronId id,
    IServiceProvider services,
    ICallerAmbient? callerAmbient = null) : INeuron, IRelateGraphRead
{
    internal static readonly TimeSpan DefaultQueryTimeout = TimeSpan.FromSeconds(10);
    private const int MaxBoundedRows = 500;
    private const int MaxSnapshotNodes = 500;
    private const int MaxSnapshotRelationships = 1_000;

    public NeuronId Id => id;

    public IAsyncEnumerable<Signal> ProcessAsync(ReadOnlyMemory<Signal> signals, CancellationToken ct = default)
        => EmptySignals();

    private static async IAsyncEnumerable<Signal> EmptySignals()
    {
        await Task.CompletedTask;
        yield break;
    }

    private IRelateGraph Primary
        => ContractGrainBridge.Resolve<IRelateGraph>(services, new NeuronId(Id.Brain, IRelateGraph.TypeName, IRelateGraph.DefaultKey));

    private void RequireSameBrain()
    {
        if (callerAmbient?.Current is not { } caller)
        {
            throw new UnauthorizedAccessException($"{Id}: the call carries no caller.");
        }

        if (caller.Brain != Id.Brain)
        {
            throw new UnauthorizedAccessException($"{Id}: a caller of brain {caller.Brain} may not call this.");
        }
    }

    public async Task<RelateQueryResult> QueryRead(
        string cypher, IReadOnlyDictionary<string, object?>? parameters = null, int maxRows = 100, CancellationToken ct = default)
    {
        RequireSameBrain();
        CypherReadOnlyValidator.EnsureReadOnly(cypher);
        var boundedRows = Math.Clamp(maxRows, 1, MaxBoundedRows);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Primary.QueryRead(cypher, parameters, boundedRows, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
    }

    public async Task<RelateGraphSnapshot> Snapshot(int maxNodes = 100, int maxRelationships = 200, CancellationToken ct = default)
    {
        RequireSameBrain();
        var boundedNodes = Math.Clamp(maxNodes, 1, MaxSnapshotNodes);
        var boundedRels = Math.Clamp(maxRelationships, 1, MaxSnapshotRelationships);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(DefaultQueryTimeout);
        return await Primary.SnapshotAsync(boundedNodes, boundedRels, timeout.Token).WaitAsync(timeout.Token).ConfigureAwait(true);
    }
}
