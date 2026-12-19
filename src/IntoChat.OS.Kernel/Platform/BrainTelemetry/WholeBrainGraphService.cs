using DigitalBrain;
using DigitalBrain.Kernel;
using IntoChat.OS.Kernel.Platform.Proto;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService(
    IBrainObserver observer,
    IServiceProvider services,
    ILogger<WholeBrainGraphService> logger,
    BrainActivityHub? activityHub = null,
    TimeProvider? time = null)
{
    public const int MaxTier2MemoryItemsPerKind = 20;
    public const int MaxTier2MemoryEntities = 30;
    public const int MaxTier2RelateNodes = 40;
    public const int MaxTier2RelateEdges = 80;

    private static readonly TimeSpan ActiveNodeWindow = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan TopologyCheckTick = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan TopologyRefreshInterval = TimeSpan.FromMilliseconds(1500);
    private const int MaxFlightBatchSize = 512;

    private readonly IBrainObserver _observer = observer ?? throw new ArgumentNullException(nameof(observer));
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly BrainActivityHub? _hub = activityHub
        ?? services.GetService<BrainActivityHub>()
        ?? services.GetService<IBrainActivityTap>() as BrainActivityHub;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ILogger _logger = logger;

    public async Task<BrainGraphSnapshotProto> BuildSnapshotAsync(
        string brainId,
        bool includeTier2Constellations,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(brainId);
        var brain = new BrainId(brainId);
        using var callerScope = EnterKernelReadScope(brain);
        var nowMs = _time.GetUtcNow().ToUnixTimeMilliseconds();
        var graph = new BrainTopologyGraph(_hub?.GetRecentlyActiveNodeIds(brainId, ActiveNodeWindow));
        AddCoreLobes(graph);
        var contractByAlias = await BuildContractAliasMapAsync(ct).ConfigureAwait(false);
        var experienceIds = await AddExperienceLobesAsync(brain, graph, contractByAlias, ct).ConfigureAwait(false);
        await PopulateTier1TopologyAsync(brainId, brain, graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        var scorecard = includeTier2Constellations
            ? await PopulateTier2ConstellationsAsync(brain, graph, contractByAlias, ct).ConfigureAwait(false)
            : null;
        graph.PropagateLobeActivity();
        var snapshot = graph.BuildSnapshot(nowMs, maxTier: includeTier2Constellations ? 2 : 1);
        snapshot.Observatory = await BuildObservatorySummaryAsync(brain, scorecard, ct).ConfigureAwait(false);
        return snapshot;
    }

    public static BrainTopologyDeltaProto? ComputeDelta(
        BrainGraphSnapshotProto previous,
        BrainGraphSnapshotProto next,
        long serverTimeMs)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);
        var delta = new BrainTopologyDeltaProto { ServerTimeMs = serverTimeMs };
        CollectNodeDelta(previous, next, delta);
        CollectEdgeDelta(previous, next, delta);
        if (!ObservatoryEqual(previous.Observatory, next.Observatory) && next.Observatory is not null)
        {
            delta.Observatory = next.Observatory;
        }

        return delta.UpsertedNodes.Count == 0
            && delta.RemovedNodeIds.Count == 0
            && delta.UpsertedEdges.Count == 0
            && delta.RemovedEdgeIds.Count == 0
            && delta.Observatory is null
            ? null
            : delta;
    }

    private static void CollectNodeDelta(BrainGraphSnapshotProto previous, BrainGraphSnapshotProto next, BrainTopologyDeltaProto delta)
    {
        var prevNodes = previous.Nodes.ToDictionary(static n => n.Id, StringComparer.Ordinal);
        var nextIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in next.Nodes)
        {
            _ = nextIds.Add(node.Id);
            if (!prevNodes.TryGetValue(node.Id, out var prior) || !NodesEqual(prior, node))
            {
                delta.UpsertedNodes.Add(node);
            }
        }

        foreach (var priorId in prevNodes.Keys)
        {
            if (!nextIds.Contains(priorId)) { delta.RemovedNodeIds.Add(priorId); }
        }
    }

    private static void CollectEdgeDelta(BrainGraphSnapshotProto previous, BrainGraphSnapshotProto next, BrainTopologyDeltaProto delta)
    {
        var prevEdges = previous.Edges.ToDictionary(static e => e.Id, StringComparer.Ordinal);
        var nextIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in next.Edges)
        {
            _ = nextIds.Add(edge.Id);
            if (!prevEdges.TryGetValue(edge.Id, out var prior) || !EdgesEqual(prior, edge))
            {
                delta.UpsertedEdges.Add(edge);
            }
        }

        foreach (var priorId in prevEdges.Keys)
        {
            if (!nextIds.Contains(priorId)) { delta.RemovedEdgeIds.Add(priorId); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "WholeBrainGraphService stream pump ended with an error.")]
    private static partial void Warn_WholeBrainGraphService_stream_pump_e(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "WholeBrainGraphService failed to enumerate live neuron instances.")]
    private static partial void Warn_WholeBrainGraphService_failed_to_enu(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "{message}")]
    private static partial void Warn_message(ILogger logger, Exception exception, string message);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not create INeuronProxies proxy for {id}.")]
    private static partial void Warn_Could_not_create_INeuronProxies_prox(ILogger logger, Exception exception, string id);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Could not create SiloNeurons proxy for {id}.")]
    private static partial void Warn_Could_not_create_SiloNeurons_proxy_f(ILogger logger, Exception exception, string id);
}
