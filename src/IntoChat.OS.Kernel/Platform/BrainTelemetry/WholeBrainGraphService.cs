using System.Globalization;
using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Graph;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using Grpc.Core;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Custody.PinVault;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.DevBox;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

/// <summary>
/// Builds and streams the complete 3-tier brain topology (Tier 0 cortical lobes, Tier 1 live twins,
/// mounted C# scripts, built-in @Ino behaviors, signal wires, and dynamic Brain.Get&lt;T&gt; call edges,
/// and Tier 2 Memory/RelateDB constellations) and handles element inspection with vault secret redaction.
/// </summary>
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

    /// <summary>Builds a complete 3-tier topology snapshot for <paramref name="brainId"/>.</summary>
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

        foreach (var (id, label, contract) in CoreLobes)
        {
            graph.UpsertNode(id, label, "lobe", tier: 0, id, contract, weight: 1.5, active: false);
        }

        var brainTypes = await TryReadAsync(
            () => _observer.Types(ct),
            [],
            "WholeBrainGraphService failed to read compiled brain types.").ConfigureAwait(false);

        var contractByAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in brainTypes)
        {
            if (type.Kind == TypeKind.Neuron && !string.IsNullOrWhiteSpace(type.Alias))
            {
                _ = contractByAlias.TryAdd(type.Alias, type.Name);
            }
        }

        var experienceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in await ReadInstalledAppsAsync(brain, contractByAlias, ct).ConfigureAwait(false))
        {
            if (!string.IsNullOrWhiteSpace(tile.Id))
            {
                _ = experienceIds.Add(tile.Id);
                var lobeId = $"lobe:exp:{tile.Id}";
                graph.UpsertNode(
                    lobeId,
                    string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title,
                    "experience_lobe",
                    tier: 0,
                    lobeId,
                    string.IsNullOrWhiteSpace(tile.Kind) ? "experience" : tile.Kind,
                    weight: 1.35,
                    graph.IsRecentlyActive(lobeId));
            }
        }

        if (_services.GetService<ICompiledApps>() is { } compiledApps)
        {
            foreach (var app in compiledApps.List())
            {
                if (!string.IsNullOrWhiteSpace(app.Name)
                    && !ShippedApps.Services.Contains(app.Name)
                    && experienceIds.Add(app.Name))
                {
                    var lobeId = $"lobe:exp:{app.Name}";
                    graph.UpsertNode(
                        lobeId,
                        string.IsNullOrWhiteSpace(app.Title) ? app.Name : app.Title,
                        "experience_lobe",
                        tier: 0,
                        lobeId,
                        "compiled",
                        weight: 1.25,
                        graph.IsRecentlyActive(lobeId));
                }
            }
        }

        await AddLiveInstancesAsync(brain, graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddUnitCatalogNodesAsync(brain, graph, experienceIds, ct).ConfigureAwait(false);

        if (_hub is not null)
        {
            foreach (var active in _hub.GetObservedNeurons(brainId))
            {
                var nodeId = active.Id.ToString();
                if (!graph.HasNode(nodeId))
                {
                    var contract = contractByAlias.TryGetValue(active.Id.Type, out var c) ? c : active.Contract;
                    graph.UpsertNode(
                        nodeId,
                        FormatNeuronLabel(active.Id),
                        ClassifyNeuronKind(active.Id.Type),
                        tier: 1,
                        ResolveLobeId(active.Id.Type, contract, experienceIds),
                        string.IsNullOrWhiteSpace(contract) ? active.Id.Type : contract,
                        weight: 0.9,
                        graph.IsRecentlyActive(nodeId));
                }
            }
        }

        var mountedById = await AddBehaviorNodesAsync(brain, graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddHeldSynapsesAsync(brain, graph, mountedById, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddSubscribedWiresAsync(graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);

        if (_hub is not null)
        {
            foreach (var callEdge in _hub.GetObservedEdges(brainId))
            {
                var sourceId = EnsureNeuronNode(graph, callEdge.Source, contractByAlias, experienceIds);
                var targetId = EnsureNeuronNode(graph, callEdge.Target, contractByAlias, experienceIds);
                var label = BrainActivityHub.ShortContractName(callEdge.Contract);
                graph.UpsertEdge($"call:{sourceId}->{targetId}:{label}", sourceId, targetId, "call", label);
            }
        }

        IntoChat.OS.Modules.AI.Resonance.JarvisReadinessScorecard? resonanceScorecard = null;
        if (includeTier2Constellations)
        {
            await AddTier2MemoryAsync(brain, graph, contractByAlias, ct).ConfigureAwait(false);
            await AddTier2RelateDbAsync(brain, graph, ct).ConfigureAwait(false);
            resonanceScorecard = await AddTier2ResonanceConstellationAsync(brain, graph).ConfigureAwait(false);
        }

        graph.PropagateLobeActivity();
        var snapshot = graph.BuildSnapshot(nowMs, maxTier: includeTier2Constellations ? 2 : 1);
        snapshot.Observatory = await BuildObservatorySummaryAsync(brain, resonanceScorecard, ct).ConfigureAwait(false);
        return snapshot;
    }

    private async Task<IntoChat.OS.Modules.AI.Resonance.JarvisReadinessScorecard?> AddTier2ResonanceConstellationAsync(BrainId brain, BrainTopologyGraph graph)
    {
        if (_services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>() is not { } coordinator)
        {
            return null;
        }

        var mind = coordinator.HostFor(brain);
        var scorecard = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var delta = await mind.GetLatestVizDelta(brain).ConfigureAwait(false);
        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        var zettels = await mind.GetRegisteredZettels(brain).ConfigureAwait(false);
        var zettelById = zettels.ToDictionary(static z => z.KnotId, StringComparer.Ordinal);

        // Expose live GI Readiness Scorecard sentinel node under lobe:memory so WholeBrainScene HUD & click-inspection surface System-1 Offload % and D_B.
        if (scorecard.KnotCount > 0 || scorecard.PromotedRuleCount > 0 || delta is not null)
        {
            var hudSummary = $"S1 {scorecard.System1OffloadPercent:F0}% · D_B {scorecard.FractalDimension:F2} · {scorecard.PromotedRuleCount} rules";
            graph.UpsertNode(
                "res:gi:scorecard",
                $"GI Resonance ({scorecard.System1OffloadPercent:F0}% S1)",
                "resonance_abstraction",
                tier: 2,
                "lobe:memory",
                hudSummary,
                weight: 1.45,
                active: scorecard.System1FastPathHits > 0,
                knotModality: "abstraction",
                isStablePattern: true);
            graph.UpsertEdge("res:orbit:scorecard", "lobe:memory", "res:gi:scorecard", "constellation", "GI");
        }

        var patternKnotIds = new HashSet<string>(StringComparer.Ordinal);
        lock (arena)
        {
            foreach (var pattern in arena.ConsolidatedPatterns)
            {
                foreach (var knotId in pattern.KnotIds)
                {
                    _ = patternKnotIds.Add(knotId);
                }
            }

            foreach (var (ruleId, rule) in arena.Rules.Take(24))
            {
                var vizRuleId = $"res:{ruleId}";
                graph.UpsertNode(
                    vizRuleId,
                    Truncate(ruleId, 42),
                    "resonance_rule",
                    tier: 2,
                    "lobe:memory",
                    $"L{rule.HierarchyLevel} Rule (score={rule.VerificationScore:F2})",
                    weight: Math.Clamp(1.0 + rule.Score * 0.5, 1.0, 2.0),
                    active: true,
                    knotModality: "rule",
                    isStablePattern: true);
                graph.UpsertEdge($"res:rule-orbit:{ruleId}", "res:gi:scorecard", vizRuleId, "hebbian", $"L{rule.HierarchyLevel}");
            }
        }

        if (delta is null)
        {
            return scorecard;
        }

        var activeSet = delta.ActiveKnots.ToDictionary(static n => n.KnotId, static n => n.Activation, StringComparer.Ordinal);
        foreach (var (nodeId, activation, level) in delta.ActiveKnots.Take(48))
        {
            var vizId = $"res:{nodeId}";
            var isRule = nodeId.StartsWith("rule:", StringComparison.Ordinal);
            var isOverride = nodeId.StartsWith("override:", StringComparison.Ordinal);
            var nodeKind = isRule
                ? "resonance_rule"
                : level > 0 || isOverride
                    ? "resonance_abstraction"
                    : "resonance_concept";
            var (modality, isStable) = ResolveResonanceKnotMetadata(nodeId, level, arena, zettelById, patternKnotIds);
            graph.UpsertNode(
                vizId,
                nodeId,
                nodeKind,
                tier: 2,
                "lobe:memory",
                $"L{level} (D_B={delta.FractalDimension:F2})",
                weight: Math.Clamp(0.55 + activation, 0.55, 2.0),
                active: activation >= 0.22f,
                knotModality: modality,
                isStablePattern: isStable);
        }

        var prioritizedSynapses = delta.UpdatedSynapses
            .OrderByDescending(s => (s.Weight < 0f ? 2 : 0) + (activeSet.ContainsKey(s.FromId) ? 1 : 0) + (activeSet.ContainsKey(s.ToId) ? 1 : 0))
            .ThenByDescending(static s => MathF.Abs(s.Weight))
            .Take(96);
        foreach (var (fromId, toId, weight, _) in prioritizedSynapses)
        {
            if (MathF.Abs(weight) < 0.08f)
            {
                continue;
            }

            var u = $"res:{fromId}";
            var v = $"res:{toId}";
            if (!graph.HasNode(u))
            {
                var uKind = fromId.StartsWith("rule:", StringComparison.Ordinal) ? "resonance_rule" : "resonance_concept";
                var (uModality, uStable) = ResolveResonanceKnotMetadata(fromId, level: 0, arena, zettelById, patternKnotIds);
                graph.UpsertNode(u, fromId, uKind, tier: 2, "lobe:memory", "GraphB", 0.65, activeSet.ContainsKey(fromId), uModality, uStable);
            }

            if (!graph.HasNode(v))
            {
                var vKind = toId.StartsWith("rule:", StringComparison.Ordinal) ? "resonance_rule" : "resonance_concept";
                var (vModality, vStable) = ResolveResonanceKnotMetadata(toId, level: 0, arena, zettelById, patternKnotIds);
                graph.UpsertNode(v, toId, vKind, tier: 2, "lobe:memory", "GraphB", 0.65, activeSet.ContainsKey(toId), vModality, vStable);
            }

            var kind = weight < 0f ? "inhibits" : "hebbian";
            graph.UpsertEdge(
                $"res:{fromId}->{toId}",
                u,
                v,
                kind,
                weight.ToString("F2", CultureInfo.InvariantCulture),
                weight: Math.Clamp(Math.Abs((double)weight), 0.1, 4.0));
        }

        return scorecard;
    }

    private static (string Modality, bool IsStablePattern) ResolveResonanceKnotMetadata(
        string nodeId,
        int level,
        ResonanceArena arena,
        IReadOnlyDictionary<string, IntoChat.OS.Modules.AI.Resonance.ZettelKnotRecord> zettelById,
        HashSet<string> patternKnotIds)
    {
        var isRule = nodeId.StartsWith("rule:", StringComparison.Ordinal);
        var isOverride = nodeId.StartsWith("override:", StringComparison.Ordinal);
        KnotSlot slot = default;
        var hasSlot = false;
        lock (arena)
        {
            hasSlot = arena.TryGetNodeSlot(nodeId, out slot);
        }

        string modality;
        var isZettelStable = false;
        if (isRule)
        {
            modality = "rule";
        }
        else if (isOverride)
        {
            modality = "override";
        }
        else if (zettelById.TryGetValue(nodeId, out var zettel))
        {
            isZettelStable = zettel.Modality == KnotModality.StablePattern;
            modality = zettel.Modality switch
            {
                KnotModality.ToolBinding => "rule",
                KnotModality.StablePattern => "abstraction",
                KnotModality.StructuralRef => "code",
                KnotModality.Text => "concept",
                KnotModality.Image => "image",
                KnotModality.Audio => "audio",
                KnotModality.Video => "video",
                KnotModality.Context => "context",
                KnotModality.Timestamp => "timestamp",
                _ => "concept",
            };
        }
        else
        {
            modality = hasSlot && !string.IsNullOrWhiteSpace(slot.Modality)
                ? slot.Modality.ToLowerInvariant() switch
                {
                    "structuralref" => "code",
                    "stablepattern" => "abstraction",
                    "toolbinding" => "rule",
                    "text" => "concept",
                    var raw => raw,
                }
                : (level > 0 ? "abstraction" : "concept");
        }

        var slotStable = hasSlot
            && (slot.Kind is KnotKind.Rule or KnotKind.Abstraction
                || slot.HierarchyLevel > 0
                || string.Equals(slot.Modality, nameof(KnotModality.StablePattern), StringComparison.OrdinalIgnoreCase));
        var isStable = isRule
            || isOverride
            || level > 0
            || isZettelStable
            || slotStable
            || patternKnotIds.Contains(nodeId);
        return (modality, isStable);
    }


    /// <summary>Streams initial snapshot, optional replay batch, live topology deltas, and 60Hz signal flight batches.</summary>
    public async Task StreamAsync(
        StreamBrainActivityRequest request,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentNullException.ThrowIfNull(responseStream);

        using var subscription = _hub?.Subscribe(request.BrainId);
        var currentSnapshot = await BuildSnapshotAsync(request.BrainId, request.IncludeTier2Constellations, ct).ConfigureAwait(false);
        await responseStream.WriteAsync(new BrainActivityFrameProto { Snapshot = currentSnapshot }, ct).ConfigureAwait(false);

        if (_hub is not null && request.ReplaySeconds > 0)
        {
            var replay = _hub.GetReplay(request.BrainId, request.ReplaySeconds);
            if (replay.Count > 0)
            {
                await responseStream.WriteAsync(
                    new BrainActivityFrameProto { Flights = _hub.ToFlightBatchProto(replay) },
                    ct).ConfigureAwait(false);
            }
        }

        using var writeGate = new SemaphoreSlim(1, 1);
        using var stopCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        var stopToken = stopCts.Token;

        var tasks = new List<Task>(2);
        if (subscription is not null && _hub is not null)
        {
            tasks.Add(RunFlightPumpAsync(subscription, _hub, responseStream, writeGate, _time, stopToken));
        }

        tasks.Add(RunTopologyDeltaLoopAsync(
            request.BrainId,
            request.IncludeTier2Constellations,
            currentSnapshot,
            responseStream,
            writeGate,
            stopToken));

        try
        {
            _ = await Task.WhenAny(tasks).ConfigureAwait(false);
        }
        finally
        {
            await stopCts.CancelAsync().ConfigureAwait(false);
            try
            {
                await Task.WhenAll(tasks).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception ex)
            {
                Warn_WholeBrainGraphService_stream_pump_e(_logger, ex);
            }
        }
    }


    /// <summary>Computes a minimal <see cref="BrainTopologyDeltaProto"/> between two snapshots, or null if unchanged.</summary>
    public static BrainTopologyDeltaProto? ComputeDelta(
        BrainGraphSnapshotProto previous,
        BrainGraphSnapshotProto next,
        long serverTimeMs)
    {
        ArgumentNullException.ThrowIfNull(previous);
        ArgumentNullException.ThrowIfNull(next);

        var delta = new BrainTopologyDeltaProto { ServerTimeMs = serverTimeMs };

        var prevNodes = previous.Nodes.ToDictionary(static n => n.Id, StringComparer.Ordinal);
        var nextNodeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in next.Nodes)
        {
            _ = nextNodeIds.Add(node.Id);
            if (!prevNodes.TryGetValue(node.Id, out var prior) || !NodesEqual(prior, node))
            {
                delta.UpsertedNodes.Add(node);
            }
        }

        foreach (var priorId in prevNodes.Keys)
        {
            if (!nextNodeIds.Contains(priorId))
            {
                delta.RemovedNodeIds.Add(priorId);
            }
        }

        var prevEdges = previous.Edges.ToDictionary(static e => e.Id, StringComparer.Ordinal);
        var nextEdgeIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var edge in next.Edges)
        {
            _ = nextEdgeIds.Add(edge.Id);
            if (!prevEdges.TryGetValue(edge.Id, out var prior) || !EdgesEqual(prior, edge))
            {
                delta.UpsertedEdges.Add(edge);
            }
        }

        foreach (var priorId in prevEdges.Keys)
        {
            if (!nextEdgeIds.Contains(priorId))
            {
                delta.RemovedEdgeIds.Add(priorId);
            }
        }

        var observatoryChanged = !ObservatoryEqual(previous.Observatory, next.Observatory);
        if (observatoryChanged && next.Observatory is not null)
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

    private static async Task RunFlightPumpAsync(
        BrainActivityHub.ActivitySubscription subscription,
        BrainActivityHub hub,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        TimeProvider time,
        CancellationToken ct)
    {
        var reader = subscription.Reader;
        var batch = new List<BrainActivityEvent>(MaxFlightBatchSize);
        while (await reader.WaitToReadAsync(ct).ConfigureAwait(false))
        {
            batch.Clear();
            while (batch.Count < MaxFlightBatchSize && reader.TryRead(out var item))
            {
                batch.Add(item);
            }

            if (batch.Count < MaxFlightBatchSize)
            {
                await Task.Delay(BrainActivityHub.MicroBatchWindow, time, ct).ConfigureAwait(false);
                while (batch.Count < MaxFlightBatchSize && reader.TryRead(out var item))
                {
                    batch.Add(item);
                }
            }

            if (batch.Count == 0)
            {
                continue;
            }

            var frame = new BrainActivityFrameProto { Flights = hub.ToFlightBatchProto(batch) };
            await writeGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await responseStream.WriteAsync(frame, ct).ConfigureAwait(false);
            }
            finally
            {
                _ = writeGate.Release();
            }
        }
    }

    private static async Task<long> LatestResonanceTickAsync(IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator? coordinator, BrainId brain)
    {
        if (coordinator is null)
        {
            return -1L;
        }

        var delta = await coordinator.HostFor(brain).GetLatestVizDelta(brain).ConfigureAwait(false);
        return delta?.Tick ?? -1L;
    }

    private async Task RunTopologyDeltaLoopAsync(
        string brainId,
        bool includeTier2Constellations,
        BrainGraphSnapshotProto currentSnapshot,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        CancellationToken ct)
    {
        var coordinator = _services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>();
        var targetBrain = new BrainId(brainId);
        var lastVersion = _hub?.GetTopologyVersion(brainId) ?? 0;
        var lastResonanceTick = await LatestResonanceTickAsync(coordinator, targetBrain).ConfigureAwait(false);
        var lastRefresh = _time.GetUtcNow();

        using var timer = new PeriodicTimer(TopologyCheckTick, _time);
        while (await timer.WaitForNextTickAsync(ct).ConfigureAwait(false))
        {
            var now = _time.GetUtcNow();
            var version = _hub?.GetTopologyVersion(brainId) ?? 0;
            var resTick = await LatestResonanceTickAsync(coordinator, targetBrain).ConfigureAwait(false);
            if (version == lastVersion && resTick == lastResonanceTick && now - lastRefresh < TopologyRefreshInterval)
            {
                continue;
            }

            lastVersion = version;
            lastResonanceTick = resTick;
            lastRefresh = now;

            var nextSnapshot = await BuildSnapshotAsync(brainId, includeTier2Constellations, ct).ConfigureAwait(false);
            var delta = ComputeDelta(currentSnapshot, nextSnapshot, nextSnapshot.ServerTimeMs);
            if (delta is null)
            {
                continue;
            }

            currentSnapshot = nextSnapshot;
            var frame = new BrainActivityFrameProto { Delta = delta };
            await writeGate.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                await responseStream.WriteAsync(frame, ct).ConfigureAwait(false);
            }
            finally
            {
                _ = writeGate.Release();
            }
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
