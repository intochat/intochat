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
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

/// <summary>
/// Builds and streams the complete 3-tier brain topology (Tier 0 cortical lobes, Tier 1 live twins,
/// mounted C# scripts, built-in @Ino behaviors, signal wires, and dynamic Brain.Get&lt;T&gt; call edges,
/// and Tier 2 Memory/RelateDB constellations) and handles element inspection with vault secret redaction.
/// </summary>
public sealed partial class WholeBrainGraphService(
    IBrainObserver observer,
    IServiceProvider services,
    BrainActivityHub? activityHub = null,
    TimeProvider? time = null,
    ILogger<WholeBrainGraphService>? logger = null)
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
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<WholeBrainGraphService>.Instance;

    private static readonly (string Id, string Label, string Contract)[] CoreLobes =
    [
        ("lobe:chat", "Chat & Conversations", "lobe.chat"),
        ("lobe:memory", "Memory", "lobe.memory"),
        ("lobe:identity", "Identity & Vault", "lobe.identity"),
        ("lobe:devbox", "DevBox & Engineering", "lobe.devbox"),
        ("lobe:relatedb", "RelateDB", "lobe.relatedb"),
        ("lobe:integrations", "Integrations & Twins", "lobe.integrations"),
        ("lobe:ui", "UI & Shell", "lobe.ui"),
    ];

    private static readonly string[] RelateLabelKeys = ["name", "title", "identifier", "id", "slug"];

    private static readonly (string LobeId, string[] Keywords)[] LobeKeywordRules =
    [
        ("lobe:memory", ["memory", "knowledge", "journal"]),
        ("lobe:chat", ["conversation", "ai.", "chat", "llm"]),
        ("lobe:identity", ["identity", "secret", "vault", "grant", "friend"]),
        ("lobe:devbox", ["devbox", "roslyn", "sandbox", "creator", "behavior", "script"]),
        ("lobe:relatedb", ["relate"]),
        ("lobe:integrations", ["github", "linear", "gmail", "drive", "salesforce", "azure", "postgres", "clickhouse", "windows", "mcp", "connection", "integration"]),
    ];

    private static readonly (string LobeId, string[] Prefixes)[] SignalPrefixRules =
    [
        ("lobe:chat", ["conversation.", "ino."]),
        ("lobe:memory", ["ai.memory"]),
        ("lobe:identity", ["identity.", "secrets.", "friends."]),
        ("lobe:relatedb", ["relate."]),
        ("lobe:devbox", ["devbox.", "behavior.", "synapse."]),
        ("lobe:integrations", ["github.", "linear.", "connection.", "mcp."]),
    ];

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

    private async Task<BrainVizObservatorySummaryProto> BuildObservatorySummaryAsync(
        BrainId brain,
        IntoChat.OS.Modules.AI.Resonance.JarvisReadinessScorecard? scorecard,
        CancellationToken ct)
    {
        if (scorecard is null && _services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>() is { } coordinator)
        {
            try
            {
                using var resCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                resCts.CancelAfter(TimeSpan.FromMilliseconds(200));
                scorecard = await coordinator.HostFor(brain).GetReadinessScorecard(brain).AsTask().WaitAsync(resCts.Token).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "Resonance scorecard unavailable during observatory summary read.");
            }
        }

        var pinVaultStatus = "Unavailable";
        if (_services.GetService<PinVaultStatusReader>() is { } pinVaultReader)
        {
            try
            {
                using var pvCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                pvCts.CancelAfter(TimeSpan.FromMilliseconds(200));
                var pvSnapshot = await pinVaultReader.ReadAsync(pvCts.Token).ConfigureAwait(false);
                if (pvSnapshot.Entries.Length > 0)
                {
                    pinVaultStatus = pvSnapshot.Entries.Any(static e => e.UnlockedInRam)
                        ? "Unlocked"
                        : "Locked";
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "PinVaultStatusReader unavailable during observatory summary read.");
            }
        }

        var activeCompartments = 0;
        var parkedCompartments = 0;
        var poolRamUsedMb = 0.0;
        var poolRamLimitMb = 0.0;
        if (_services.GetService<ICompartmentSlotPool>() is { } slotPool)
        {
            try
            {
                using var slotCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
                slotCts.CancelAfter(TimeSpan.FromMilliseconds(250));
                var poolSnap = await slotPool.GetPoolSnapshotAsync(ct: slotCts.Token).ConfigureAwait(false);
                if (poolSnap.Connected)
                {
                    activeCompartments = poolSnap.ActiveSlots;
                    parkedCompartments = poolSnap.ParkedSlots;
                    poolRamUsedMb = poolSnap.LiveRamUsedBytes / 1048576.0;
                    poolRamLimitMb = poolSnap.PoolRamLimitBytes / 1048576.0;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _logger.LogDebug(ex, "ICompartmentSlotPool unavailable during observatory summary read.");
            }
        }

        var (replicaStatus, activeReplica) = ResolveReplicaTelemetry();
        return new BrainVizObservatorySummaryProto
        {
            System1OffloadPercent = scorecard?.System1OffloadPercent ?? 0.0,
            FractalDimension = scorecard?.FractalDimension ?? 0.0,
            PromotedRuleCount = scorecard?.PromotedRuleCount ?? 0,
            KnotCount = scorecard?.KnotCount ?? 0,
            MeanGateLatencyMs = scorecard?.LastFastPathLatencyMs ?? 0.0,
            PinVaultStatus = pinVaultStatus,
            ActiveCompartments = activeCompartments,
            ParkedCompartments = parkedCompartments,
            PoolRamUsedMb = poolRamUsedMb,
            PoolRamLimitMb = poolRamLimitMb,
            ReplicaStatus = replicaStatus,
            ActiveReplica = activeReplica,
        };
    }

    private (string ReplicaStatus, string ActiveReplica) ResolveReplicaTelemetry()
    {
        var config = _services.GetService<IConfiguration>();
        var isSovereign = IntoChatOSNames.IsSovereignTopology(config?[IntoChatOSNames.TopologyKey]);
        var rawActive = config?["IntoChatOS:Kernel:ReplicaId"]
            ?? config?["IntoChatOS:Kernel:Instance"]
            ?? Environment.GetEnvironmentVariable("IntoChatOS__Kernel__Instance");
        var activeReplica = NormalizeReplicaLabel(rawActive, fallback: "os-a");

        var explicitStatus = config?["IntoChatOS:Kernel:ReplicaStatus"];
        if (!string.IsNullOrWhiteSpace(explicitStatus))
        {
            return (explicitStatus.Trim(), activeReplica);
        }

        var replicas = new List<string>();
        var replicasSection = config?.GetSection("IntoChatOS:Kernel:Replicas");
        if (replicasSection is not null)
        {
            foreach (var child in replicasSection.GetChildren())
            {
                if (!string.IsNullOrWhiteSpace(child.Value))
                {
                    replicas.Add(NormalizeReplicaLabel(child.Value, fallback: activeReplica));
                }
            }
        }

        if (replicas.Count == 0 && config?["IntoChatOS:Kernel:Replicas"] is { Length: > 0 } csvReplicas)
        {
            foreach (var item in csvReplicas.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                replicas.Add(NormalizeReplicaLabel(item, fallback: activeReplica));
            }
        }

        if (replicas.Count == 0 && isSovereign)
        {
            replicas.Add("os-a");
            replicas.Add("os-b");
        }

        if (replicas.Count == 0)
        {
            replicas.Add(activeReplica);
        }

        var replicaStatus = string.Join(',', replicas.Distinct(StringComparer.Ordinal).Select(static r => $"{r}:ready"));
        return (replicaStatus, activeReplica);
    }

    private static string NormalizeReplicaLabel(string? raw, string fallback)
    {
        if (string.IsNullOrWhiteSpace(raw))
        {
            return fallback;
        }

        var trimmed = raw.Trim();
        return trimmed.Length == 1 && char.IsAsciiLetterLower(trimmed[0])
            ? $"os-{trimmed}"
            : trimmed;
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
            tasks.Add(RunFlightPumpAsync(subscription, _hub, responseStream, writeGate, stopToken));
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

    /// <summary>Inspects any node, edge, behavior script, memory item, or trace causal chain with vault secret redaction.</summary>
    public async Task<InspectBrainElementReply> InspectElementAsync(
        InspectBrainElementRequest request,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(request);
        var brain = new BrainId(request.BrainId);
        using var callerScope = EnterKernelReadScope(brain);
        var elementId = request.ElementId;
        var kind = request.ElementKind ?? string.Empty;

        string title = elementId;
        string resolvedKind = kind;
        string stateJson = string.Empty;
        string payloadJson = string.Empty;
        string csharpSource = string.Empty;
        string featureSource = string.Empty;

        if (NeuronId.TryParse(elementId, out var neuronId))
        {
            title = FormatNeuronLabel(neuronId);
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? ClassifyNeuronKind(neuronId.Type) : kind;
            var state = await _observer.State(neuronId, ct).ConfigureAwait(false);
            stateJson = state is { } json ? json.GetRawText() : "{}";

            if (ResolveBuiltinScriptId(neuronId.Type) is { } builtinId
                && CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => b.ScriptId == builtinId) is { } builtin)
            {
                csharpSource = builtin.CSharpSource;
                featureSource = builtin.FeatureText;
            }
        }
        else if (elementId.StartsWith("behavior:", StringComparison.Ordinal))
        {
            var scriptId = elementId["behavior:".Length..];
            title = ShortScriptLabel(scriptId);
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "behavior_script" : kind;
            (stateJson, csharpSource, featureSource) = await InspectBehaviorScriptAsync(brain, scriptId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("mem:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "memory_node" : kind;
            (title, stateJson, payloadJson) = await InspectMemoryElementAsync(brain, elementId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("relate:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "relate_node" : kind;
            (title, stateJson) = await InspectRelateElementAsync(brain, elementId, ct).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("res:", StringComparison.Ordinal))
        {
            (title, resolvedKind, stateJson, csharpSource) = await InspectResonanceElementAsync(brain, elementId, kind).ConfigureAwait(false);
        }
        else if (elementId.StartsWith("lobe:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "lobe" : kind;
            var snapshot = await BuildSnapshotAsync(request.BrainId, includeTier2Constellations: false, ct).ConfigureAwait(false);
            var lobe = snapshot.Nodes.FirstOrDefault(n => n.Id == elementId);
            title = lobe?.Label ?? elementId;
            var childCount = snapshot.Nodes.Count(n => n.LobeId == elementId && n.Tier > 0);
            stateJson = JsonSerializer.Serialize(
                new LobeInspectionDto(elementId, title, childCount),
                BrainTelemetryJsonContext.Default.LobeInspectionDto);
        }

        var hops = _hub?.GetTraceChain(request.BrainId, request.TraceId, elementId) ?? [];
        var causalChain = new List<CausalHopProto>(hops.Count);
        foreach (var hop in hops)
        {
            causalChain.Add(new CausalHopProto
            {
                SourceId = hop.SourceNeuron?.ToString() ?? string.Empty,
                TargetId = hop.TargetNeuron.ToString(),
                Kind = BrainActivityHub.FormatKind(hop.Kind),
                Label = BrainActivityHub.FormatLabel(hop.ContractOrSignal, hop.Method),
                DurationUs = hop.DurationUs,
                IsError = hop.IsError,
                TimestampMs = hop.Timestamp.ToUnixTimeMilliseconds(),
            });
        }

        if (string.IsNullOrEmpty(payloadJson) && !string.IsNullOrWhiteSpace(request.TraceId))
        {
            payloadJson = await TryReadTracePayloadAsync(brain, request.TraceId, ct).ConfigureAwait(false);
        }

        if (_services.GetService<ISecretRedactor>() is not { } redactor)
        {
            redactor = new SecretRedactor(_services);
        }
        var reply = new InspectBrainElementReply
        {
            ElementId = elementId,
            Title = title,
            Kind = resolvedKind,
            StateJson = await RedactAsync(redactor, stateJson, ct).ConfigureAwait(false),
            PayloadJson = await RedactAsync(redactor, payloadJson, ct).ConfigureAwait(false),
            CsharpSource = await RedactAsync(redactor, csharpSource, ct).ConfigureAwait(false),
            FeatureSource = await RedactAsync(redactor, featureSource, ct).ConfigureAwait(false),
        };
        reply.CausalChain.AddRange(causalChain);
        return reply;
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
                await Task.Delay(BrainActivityHub.MicroBatchWindow, ct).ConfigureAwait(false);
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

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TopologyCheckTick, ct).ConfigureAwait(false);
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

    private async Task AddLiveInstancesAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds,
        CancellationToken ct)
    {
        try
        {
            await foreach (var instance in _observer.Instances(null, ct).ConfigureAwait(false))
            {
                var neuronId = NormalizeInstanceNeuronId(brain, instance.Type, instance.Key);
                var nodeId = neuronId.ToString();
                var contract = contractByAlias.TryGetValue(instance.Type, out var c) ? c : instance.Type;
                graph.UpsertNode(
                    nodeId,
                    FormatNeuronLabel(neuronId),
                    ClassifyNeuronKind(neuronId.Type),
                    tier: 1,
                    ResolveLobeId(instance.Type, contract, experienceIds),
                    contract,
                    weight: 1.0,
                    graph.IsRecentlyActive(nodeId));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_WholeBrainGraphService_failed_to_enu(_logger, ex);
        }
    }

    private async Task<HashSet<string>> AddBehaviorNodesAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds,
        CancellationToken ct)
    {
        var mountedScripts = await ReadMountedBehaviorsAsync(brain, contractByAlias, ct).ConfigureAwait(false);
        var mountedById = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in mountedScripts)
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId))
            {
                continue;
            }

            _ = mountedById.Add(script.ScriptId);
            var nodeId = $"behavior:{script.ScriptId}";
            graph.UpsertNode(
                nodeId,
                ShortScriptLabel(script.ScriptId),
                "behavior_script",
                tier: 1,
                ResolveLobeId(script.ExperienceId ?? script.ScriptId, script.ExperienceId, experienceIds),
                nameof(IBrain),
                weight: 1.0 + Math.Min(1.0, Math.Log10(1 + script.ProcessedCount) * 0.25),
                script.Status == BehaviorMountStatus.Running || graph.IsRecentlyActive(nodeId));

            AddBehaviorEdges(graph, nodeId, script.SubscribedSignals, script.ScopedContracts, contractByAlias, experienceIds);
        }

        foreach (var builtin in CreatorBehaviorCatalog.BuiltInBehaviors())
        {
            if (mountedById.Contains(builtin.ScriptId))
            {
                continue;
            }

            var nodeId = $"behavior:{builtin.ScriptId}";
            var runtimeNeuronType = ResolveBuiltinNeuronType(builtin.ScriptId);
            var isLive = runtimeNeuronType is not null
                && (contractByAlias.ContainsKey(runtimeNeuronType)
                    || graph.HasNode(new NeuronId(brain, runtimeNeuronType, "default").ToString()));

            graph.UpsertNode(
                nodeId,
                builtin.DisplayName,
                "builtin_behavior",
                tier: 1,
                ResolveLobeId(builtin.ExperienceId, builtin.ExperienceId, experienceIds),
                runtimeNeuronType ?? "InoBehavior",
                weight: 1.15,
                isLive || graph.IsRecentlyActive(nodeId));

            AddBehaviorEdges(graph, nodeId, builtin.SubscribedSignals, builtin.ScopedContracts, contractByAlias, experienceIds);
        }

        return mountedById;
    }

    private async Task AddHeldSynapsesAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        HashSet<string> mountedById,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds,
        CancellationToken ct)
    {
        if (_services.GetService<IHeldSynapses>() is not { } heldSynapses)
        {
            return;
        }

        var list = await TryReadAsync(
            () => heldSynapses.List(brain, ct),
            [],
            "WholeBrainGraphService failed to list held synapses.").ConfigureAwait(false);

        foreach (var held in list)
        {
            var scriptName = IScriptCursor.ScriptOf(held.Subscriber);
            var targetId = mountedById.Contains(scriptName) ? $"behavior:{scriptName}" : held.Subscriber.ToString();
            if (!graph.HasNode(targetId))
            {
                graph.UpsertNode(
                    targetId,
                    ShortScriptLabel(scriptName),
                    "behavior_script",
                    tier: 1,
                    ResolveLobeId(scriptName, null, experienceIds),
                    nameof(IScriptCursor),
                    weight: 1.0,
                    string.Equals(held.Status, "active", StringComparison.OrdinalIgnoreCase) || graph.IsRecentlyActive(targetId));
            }

            foreach (var alias in held.Aliases)
            {
                var sourceId = held.Source is { } pub
                    ? EnsureNeuronNode(graph, pub, contractByAlias, experienceIds)
                    : ResolveSignalLobe(alias);
                graph.UpsertEdge($"held:{sourceId}->{targetId}:{alias}", sourceId, targetId, "held_synapse", alias);
            }
        }
    }

    private async Task AddSubscribedWiresAsync(
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds,
        CancellationToken ct)
    {
        var wires = await TryReadAsync(
            () => _observer.Wires(ct),
            [],
            "WholeBrainGraphService failed to enumerate brain wires.").ConfigureAwait(false);

        foreach (var wire in wires)
        {
            if (string.IsNullOrWhiteSpace(wire.To) || string.IsNullOrWhiteSpace(wire.Signal))
            {
                continue;
            }

            var targetId = EnsureNodeIdFromString(graph, wire.To, contractByAlias, experienceIds);
            var sourceId = string.IsNullOrWhiteSpace(wire.From) || wire.From == "*"
                ? ResolveSignalLobe(wire.Signal)
                : EnsureNodeIdFromString(graph, wire.From, contractByAlias, experienceIds);

            graph.UpsertEdge($"wire:{sourceId}->{targetId}:{wire.Signal}", sourceId, targetId, "synapse", wire.Signal);
        }
    }

    private Task<AppTile[]> ReadInstalledAppsAsync(
        BrainId brain,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if ((contractByAlias.Count > 0 && !contractByAlias.ContainsKey("apps.installed"))
            || TryGetNeuronProxy<IInstalledApps>(new NeuronId(brain, "apps.installed", IInstalledApps.DefaultKey)) is not { } apps)
        {
            return Task.FromResult<AppTile[]>([]);
        }

        return TryReadAsync(() => apps.List().WaitAsync(ct), [], "WholeBrainGraphService failed to read IInstalledApps.");
    }

    private Task<BehaviorScriptManifest[]> ReadMountedBehaviorsAsync(
        BrainId brain,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if ((contractByAlias.Count > 0 && !contractByAlias.ContainsKey("behavior.host"))
            || TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is not { } host)
        {
            return Task.FromResult<BehaviorScriptManifest[]>([]);
        }

        return TryReadAsync(() => host.ListMounted(ct), [], "WholeBrainGraphService failed to read IBehaviorHost.ListMounted.");
    }

    private async Task AddUnitCatalogNodesAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlySet<string> experienceIds,
        CancellationToken ct)
    {
        var catalogs = new List<SynapseCatalog>();
        if (_services.GetService<ISynapseCatalogSource>() is { } source)
        {
            catalogs.Add(source.Static);
        }

        if (_services.GetService<UnitResolver>() is { } resolver)
        {
            var dynamicCatalogs = await TryReadAsync(
                () => resolver.Catalogs(brain, ct).WaitAsync(ct),
                [],
                "WholeBrainGraphService failed to resolve dynamic unit catalogs.").ConfigureAwait(false);
            catalogs.AddRange(dynamicCatalogs);
        }

        foreach (var catalog in catalogs)
        {
            foreach (var alias in catalog.States.Keys)
            {
                _ = EnsureUnitNode(brain, graph, alias, experienceIds);
            }

            foreach (var synapse in catalog.Synapses.Where(static s => s.Kind != SynapseKind.View))
            {
                var signal = synapse.SignalAlias ?? synapse.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? synapse.Signal?.Name ?? string.Empty;
                if (signal.Length == 0)
                {
                    continue;
                }

                var targetId = EnsureUnitNode(brain, graph, synapse.StateAlias, experienceIds);
                var sourceId = ResolveSignalLobe(signal);
                graph.UpsertEdge($"unit:{sourceId}->{targetId}:{signal}", sourceId, targetId, "reaction", signal);
            }
        }
    }

    private static string EnsureUnitNode(
        BrainId brain,
        BrainTopologyGraph graph,
        string alias,
        IReadOnlySet<string> experienceIds)
    {
        var nodeId = new NeuronId(brain, alias, BrainTopologyNode.UnitStateKey).ToString();
        if (!graph.HasNode(nodeId))
        {
            graph.UpsertNode(
                nodeId,
                alias,
                "unit",
                tier: 1,
                ResolveLobeId(alias, alias, experienceIds),
                alias,
                weight: 1.0,
                graph.IsRecentlyActive(nodeId));
        }

        return nodeId;
    }

    private async Task AddTier2MemoryAsync(
        BrainId brain,
        BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if ((contractByAlias.Count > 0 && !contractByAlias.ContainsKey("ai.memory"))
            || TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory)
        {
            return;
        }

        var snapshot = await TryReadAsync<MemorySnapshot?>(
            async () => await memory.Read().WaitAsync(ct).ConfigureAwait(false),
            null,
            "WholeBrainGraphService failed to read IMemory snapshot for Tier 2 constellations.").ConfigureAwait(false);

        if (snapshot is null)
        {
            return;
        }

        foreach (var note in snapshot.Notes
            .OrderByDescending(static n => n.Trust)
            .ThenByDescending(static n => n.Importance)
            .ThenByDescending(static n => n.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:note:{note.Id}";
            var isOwnerRule = note.Trust == MemoryTrust.Owner;
            graph.UpsertNode(
                id,
                Truncate(string.IsNullOrWhiteSpace(note.Subject) ? note.Body : note.Subject, 48),
                isOwnerRule ? "memory_rule" : "memory_note",
                tier: 2,
                "lobe:memory",
                note.Scope,
                Math.Clamp(note.Importance / 10.0, 0.25, 1.5),
                active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", isOwnerRule ? "rule" : note.Kind);
        }

        foreach (var fact in snapshot.Facts
            .OrderByDescending(static f => f.Importance)
            .ThenByDescending(static f => f.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:fact:{fact.Id}";
            graph.UpsertNode(
                id,
                Truncate(string.IsNullOrWhiteSpace(fact.Subject) ? fact.Text : fact.Subject, 48),
                "memory_fact",
                tier: 2,
                "lobe:memory",
                "fact",
                Math.Clamp(fact.Importance / 10.0, 0.25, 1.5),
                active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", "fact");
        }

        foreach (var episode in snapshot.Episodes
            .OrderByDescending(static e => e.Importance)
            .ThenByDescending(static e => e.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:ep:{episode.Id}";
            graph.UpsertNode(
                id,
                Truncate(episode.Summary, 48),
                "memory_episode",
                tier: 2,
                "lobe:memory",
                episode.Agent,
                Math.Clamp(episode.Importance / 10.0, 0.25, 1.5),
                active: false);
            graph.UpsertEdge($"mem:{id}->lobe:memory", "lobe:memory", id, "constellation", episode.Agent);
        }

        var entityBudget = MaxTier2MemoryEntities;
        foreach (var edge in snapshot.Edges.OrderByDescending(static e => e.Weight))
        {
            var srcId = $"mem:entity:{edge.SourceEntity}";
            var dstId = $"mem:entity:{edge.TargetEntity}";
            EnsureEntityNode(graph, srcId, edge.SourceEntity, ref entityBudget);
            EnsureEntityNode(graph, dstId, edge.TargetEntity, ref entityBudget);

            if (graph.HasNode(srcId) && graph.HasNode(dstId))
            {
                graph.UpsertEdge($"mem:rel:{srcId}->{dstId}:{edge.Relation}", srcId, dstId, "memory_link", edge.Relation);
            }
        }
    }

    private static void EnsureEntityNode(BrainTopologyGraph graph, string id, string rawEntity, ref int budget)
    {
        if (!graph.HasNode(id) && budget > 0)
        {
            budget--;
            graph.UpsertNode(id, Truncate(rawEntity, 40), "memory_entity", tier: 2, "lobe:memory", "entity", weight: 0.65, active: false);
        }
    }

    private async Task AddTier2RelateDbAsync(BrainId brain, BrainTopologyGraph graph, CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store)
        {
            return;
        }

        var snap = await TryReadAsync<RelateGraphSnapshot?>(
            async () => await store.SnapshotAsync(MaxTier2RelateNodes, MaxTier2RelateEdges, ct).ConfigureAwait(false),
            null,
            "WholeBrainGraphService failed to read RelateDB snapshot for Tier 2 constellations.").ConfigureAwait(false);

        if (snap is not { IsAvailable: true })
        {
            return;
        }

        var snappedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in snap.Nodes)
        {
            var id = $"relate:{node.ElementId}";
            _ = snappedIds.Add(node.ElementId);
            var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
            graph.UpsertNode(
                id,
                Truncate(ExtractRelateNodeLabel(node, primaryLabel), 48),
                "relate_node",
                tier: 2,
                "lobe:relatedb",
                primaryLabel,
                weight: 0.75,
                active: false);
            graph.UpsertEdge($"relate:orbit:{id}", "lobe:relatedb", id, "constellation", primaryLabel);
        }

        foreach (var rel in snap.Relationships)
        {
            if (snappedIds.Contains(rel.StartNodeElementId) && snappedIds.Contains(rel.EndNodeElementId))
            {
                graph.UpsertEdge(
                    $"relate:edge:{rel.ElementId}",
                    $"relate:{rel.StartNodeElementId}",
                    $"relate:{rel.EndNodeElementId}",
                    "relate_link",
                    rel.Type);
            }
        }
    }

    private async Task<(string StateJson, string CSharpSource, string FeatureSource)> InspectBehaviorScriptAsync(
        BrainId brain,
        string scriptId,
        CancellationToken ct)
    {
        var builtin = CreatorBehaviorCatalog.BuiltInBehaviors()
            .FirstOrDefault(b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));
        var csharp = builtin?.CSharpSource ?? string.Empty;
        var feature = builtin?.FeatureText ?? string.Empty;

        BehaviorScriptManifest? mounted = null;
        if (TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is { } host)
        {
            var list = await TryReadAsync(
                () => host.ListMounted(ct),
                [],
                "InspectBehaviorScript failed querying IBehaviorHost.").ConfigureAwait(false);
            mounted = list.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.Ordinal));
        }

        if (string.IsNullOrEmpty(csharp) && !string.IsNullOrEmpty(mounted?.CSharpSource))
        {
            csharp = mounted.CSharpSource;
        }

        var dto = mounted is not null
            ? new BehaviorInspectionDto(
                scriptId,
                mounted.Status.ToString(),
                mounted.Sha256,
                mounted.ProcessedCount,
                string.IsNullOrWhiteSpace(mounted.LastError) ? null : mounted.LastError,
                mounted.ScopedContracts,
                mounted.SubscribedSignals)
            : builtin is not null
                ? new BehaviorInspectionDto(scriptId, "builtin", builtin.Sha256, null, null, builtin.ScopedContracts, builtin.SubscribedSignals)
                : new BehaviorInspectionDto(scriptId, null, null, null, null, null, null);

        var stateJson = JsonSerializer.Serialize(dto, BrainTelemetryJsonContext.Default.BehaviorInspectionDto);
        return (stateJson, csharp, feature);
    }

    private IDisposable? EnterKernelReadScope(BrainId brain)
    {
        if (_services.GetService<DigitalBrain.Access.ICallerAmbient>() is { Current: { } current } && current.Brain == brain)
        {
            return null;
        }

        var edge = _services.GetService<DigitalBrain.Access.EdgeAuthority>();
        return edge?.Enter(edge.Module("kernel.brain-telemetry", brain));
    }

    private async Task<(string Title, string StateJson, string PayloadJson)> InspectMemoryElementAsync(
        BrainId brain,
        string elementId,
        CancellationToken ct)
    {
        if (TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory)
        {
            return (elementId, "{}", string.Empty);
        }

        var snap = await TryReadAsync<MemorySnapshot?>(
            async () => await memory.Read().WaitAsync(ct).ConfigureAwait(false),
            null,
            "InspectMemoryElement failed reading IMemory.").ConfigureAwait(false);

        if (snap is null)
        {
            return (elementId, "{}", string.Empty);
        }

        if (elementId.StartsWith("mem:note:", StringComparison.Ordinal))
        {
            var id = elementId["mem:note:".Length..];
            if (snap.Notes.FirstOrDefault(n => n.Id == id) is { } note)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryNoteInspectionDto(
                        note.Id,
                        note.Kind,
                        note.Scope,
                        note.Trust.ToString(),
                        note.Subject,
                        note.Body,
                        note.Importance,
                        note.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryNoteInspectionDto);
                return (note.Subject, json, note.Body);
            }
        }
        else if (elementId.StartsWith("mem:fact:", StringComparison.Ordinal))
        {
            var id = elementId["mem:fact:".Length..];
            if (snap.Facts.FirstOrDefault(f => f.Id == id) is { } fact)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryFactInspectionDto(
                        fact.Id,
                        fact.Subject,
                        fact.Text,
                        fact.Importance,
                        fact.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryFactInspectionDto);
                return (fact.Subject, json, fact.Text);
            }
        }
        else if (elementId.StartsWith("mem:ep:", StringComparison.Ordinal))
        {
            var id = elementId["mem:ep:".Length..];
            if (snap.Episodes.FirstOrDefault(e => e.Id == id) is { } ep)
            {
                var json = JsonSerializer.Serialize(
                    new MemoryEpisodeInspectionDto(
                        ep.Id,
                        ep.Agent,
                        ep.Summary,
                        ep.Importance,
                        ep.RecordedAt.ToString("O", CultureInfo.InvariantCulture)),
                    BrainTelemetryJsonContext.Default.MemoryEpisodeInspectionDto);
                return ($"{ep.Agent} episode", json, ep.Summary);
            }
        }

        return (elementId, "{}", string.Empty);
    }

    private async Task<(string Title, string StateJson)> InspectRelateElementAsync(
        BrainId brain,
        string elementId,
        CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store)
        {
            return (elementId, "{}");
        }

        var targetElementId = elementId["relate:".Length..];
        var snap = await TryReadAsync<RelateGraphSnapshot?>(
            async () => await store.SnapshotAsync(200, 400, ct).ConfigureAwait(false),
            null,
            "InspectRelateElement failed reading RelateDB snapshot.").ConfigureAwait(false);

        var node = snap?.Nodes.FirstOrDefault(n => string.Equals(n.ElementId, targetElementId, StringComparison.Ordinal));
        if (node is null)
        {
            return (elementId, "{}");
        }

        var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
        var title = ExtractRelateNodeLabel(node, primaryLabel);
        var json = JsonSerializer.Serialize(
            new RelateNodeInspectionDto(node.ElementId, node.Labels, BrainTelemetryJsonContext.ToJsonObject(node.Properties)),
            BrainTelemetryJsonContext.Default.RelateNodeInspectionDto);
        return (title, json);
    }

    private async Task<(string Title, string ResolvedKind, string StateJson, string CSharpSource)> InspectResonanceElementAsync(
        BrainId brain,
        string elementId,
        string requestedKind)
    {
        if (_services.GetService<IntoChat.OS.Modules.AI.Resonance.BrainResonanceCoordinator>() is not { } coordinator)
        {
            return (elementId, string.IsNullOrWhiteSpace(requestedKind) ? "resonance_concept" : requestedKind, "{}", string.Empty);
        }

        var mind = coordinator.HostFor(brain);
        var scorecard = await mind.GetReadinessScorecard(brain).ConfigureAwait(false);
        var rawNodeId = elementId["res:".Length..];
        if (string.Equals(rawNodeId, "gi:scorecard", StringComparison.Ordinal))
        {
            var scoreJson = JsonSerializer.Serialize(
                new ResonanceNodeInspectionDto(
                    "gi:scorecard",
                    "gi_scorecard",
                    HierarchyLevel: 1,
                    Activation: 1.0f,
                    System1OffloadPercent: scorecard.System1OffloadPercent,
                    FractalDimension: scorecard.FractalDimension,
                    PromotedRuleCount: scorecard.PromotedRuleCount,
                    RuleId: scorecard.HeadMerkleCommitCid,
                    VerificationScore: null,
                    CompiledSha256: scorecard.HeadMerkleCommitCid),
                BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return ($"GI Readiness ({scorecard.System1OffloadPercent:F1}% S1 Offload)", "resonance_abstraction", scoreJson, string.Empty);
        }

        var arena = await mind.ArenaFor(brain).ConfigureAwait(false);
        lock (arena)
        {
            _ = arena.TryGetNodeSlot(rawNodeId, out var slot);
            if (arena.Rules.TryGetValue(rawNodeId, out var rule))
            {
                var ruleJson = JsonSerializer.Serialize(
                    new ResonanceNodeInspectionDto(
                        rawNodeId,
                        "resonance_rule",
                        rule.HierarchyLevel,
                        slot.Activation,
                        scorecard.System1OffloadPercent,
                        scorecard.FractalDimension,
                        scorecard.PromotedRuleCount,
                        rule.RuleId,
                        rule.VerificationScore,
                        rule.CompiledSha256),
                    BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
                return (rule.RuleId, "resonance_rule", ruleJson, rule.CSharpExpressionSource);
            }

            var kind = string.IsNullOrWhiteSpace(requestedKind)
                ? (slot.HierarchyLevel > 0 ? "resonance_abstraction" : "resonance_concept")
                : requestedKind;
            var nodeJson = JsonSerializer.Serialize(
                new ResonanceNodeInspectionDto(
                    rawNodeId,
                    kind,
                    slot.HierarchyLevel,
                    slot.Activation,
                    scorecard.System1OffloadPercent,
                    scorecard.FractalDimension,
                    scorecard.PromotedRuleCount,
                    RuleId: null,
                    VerificationScore: null,
                    CompiledSha256: null),
                BrainTelemetryJsonContext.Default.ResonanceNodeInspectionDto);
            return (rawNodeId, kind, nodeJson, string.Empty);
        }
    }

    private async Task<string> TryReadTracePayloadAsync(BrainId brain, string traceId, CancellationToken ct)
    {
        if (_services.GetService<Func<BrainId, ISignalHistory>>() is not { } historyFactory)
        {
            return string.Empty;
        }

        var page = await TryReadAsync<SignalPage?>(
            async () => await historyFactory(brain).ReadTrace(traceId, 0, 20, ct).ConfigureAwait(false),
            null,
            "TryReadTracePayload failed reading ISignalHistory.").ConfigureAwait(false);

        if (page is null || page.Signals.Count == 0)
        {
            return string.Empty;
        }

        var items = new TraceSignalInspectionDto[page.Signals.Count];
        for (var i = 0; i < page.Signals.Count; i++)
        {
            var item = page.Signals[i];
            var alias = item.Signal?.GetType().GetCustomAttribute<SignalAttribute>()?.Alias
                ?? item.Signal?.GetType().Name
                ?? string.Empty;
            items[i] = new TraceSignalInspectionDto(
                item.Sequence,
                item.Publisher.ToString(),
                alias,
                item.At.ToString("O", CultureInfo.InvariantCulture));
        }

        return JsonSerializer.Serialize(items, BrainTelemetryJsonContext.Default.TraceSignalInspectionDtoArray);
    }

    private async Task<T> TryReadAsync<T>(Func<Task<T>> read, T fallback, string message)
    {
        try
        {
            return await read().ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_message(_logger, ex, message);
            return fallback;
        }
    }

    private T? TryGetNeuronProxy<T>(NeuronId id) where T : class
    {
        if (_services.GetService<INeuronProxies>() is { } proxies)
        {
            try
            {
                return proxies.Get<T>(id);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                Warn_Could_not_create_INeuronProxies_prox(_logger, ex, FormatNeuronLabel(id));
                return null;
            }
        }

        try
        {
            return SiloNeurons.Get<T>(_services, id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_Could_not_create_SiloNeurons_proxy_f(_logger, ex, FormatNeuronLabel(id));
            return null;
        }
    }

    private static void AddBehaviorEdges(
        BrainTopologyGraph graph,
        string behaviorNodeId,
        IReadOnlyList<string> subscribedSignals,
        IReadOnlyList<string> scopedContracts,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        foreach (var signal in subscribedSignals)
        {
            if (!string.IsNullOrWhiteSpace(signal))
            {
                var sourceLobe = ResolveSignalLobe(signal);
                graph.UpsertEdge($"sub:{sourceLobe}->{behaviorNodeId}:{signal}", sourceLobe, behaviorNodeId, "subscription", signal);
            }
        }

        foreach (var contract in scopedContracts)
        {
            if (!string.IsNullOrWhiteSpace(contract))
            {
                var targetId = ResolveContractTargetNode(graph, contract, contractByAlias, experienceIds);
                var label = BrainActivityHub.ShortContractName(contract);
                graph.UpsertEdge($"scope:{behaviorNodeId}->{targetId}:{label}", behaviorNodeId, targetId, "scoped_call", label);
            }
        }
    }

    private static string ResolveContractTargetNode(
        BrainTopologyGraph graph,
        string contract,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var shortName = BrainActivityHub.ShortContractName(contract);
        if (graph.FindNodeByContract(contract, shortName) is { } match)
        {
            return match;
        }

        if (contractByAlias.TryGetValue(contract, out var mapped)
            && graph.FindNodeByContract(mapped, shortName) is { } mappedMatch)
        {
            return mappedMatch;
        }

        return ResolveLobeId(contract, contract, experienceIds);
    }

    private static string EnsureNodeIdFromString(
        BrainTopologyGraph graph,
        string rawId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        if (NeuronId.TryParse(rawId, out var parsed))
        {
            return EnsureNeuronNode(graph, parsed, contractByAlias, experienceIds);
        }

        if (!graph.HasNode(rawId))
        {
            var label = rawId.Split('/') is { Length: > 2 } parts ? string.Join('/', parts[2..]) : rawId;
            graph.UpsertNode(
                rawId,
                label,
                ClassifyNeuronKind(rawId),
                tier: 1,
                ResolveLobeId(rawId, null, experienceIds),
                rawId,
                weight: 0.9,
                graph.IsRecentlyActive(rawId));
        }

        return rawId;
    }

    private static string EnsureNeuronNode(
        BrainTopologyGraph graph,
        NeuronId neuronId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var nodeId = neuronId.ToString();
        if (!graph.HasNode(nodeId))
        {
            var contract = contractByAlias.TryGetValue(neuronId.Type, out var c) ? c : neuronId.Type;
            graph.UpsertNode(
                nodeId,
                FormatNeuronLabel(neuronId),
                ClassifyNeuronKind(neuronId.Type),
                tier: 1,
                ResolveLobeId(neuronId.Type, contract, experienceIds),
                contract,
                weight: 0.9,
                graph.IsRecentlyActive(nodeId));
        }

        return nodeId;
    }

    private static NeuronId NormalizeInstanceNeuronId(BrainId brain, string type, string key)
    {
        if (NeuronId.TryParse(key, out var parsed))
        {
            return parsed;
        }

        var prefix = brain.Value + "/";
        var normalizedKey = key.StartsWith(prefix, StringComparison.Ordinal) ? key[prefix.Length..] : key;
        return new NeuronId(brain, type, normalizedKey);
    }

    private static string FormatNeuronLabel(NeuronId id)
        => id.Key is "default" or "main" ? id.Type : $"{id.Type}/{id.Key}";

    private static string ShortScriptLabel(string scriptId)
    {
        var slash = scriptId.LastIndexOf('/');
        return slash >= 0 && slash < scriptId.Length - 1 ? scriptId[(slash + 1)..] : scriptId;
    }

    private static string ClassifyNeuronKind(string type)
    {
        if (type.StartsWith("ino.", StringComparison.Ordinal))
        {
            return "builtin_behavior";
        }

        if (type.StartsWith("control.", StringComparison.Ordinal))
        {
            return "control";
        }

        if (type.StartsWith("app.", StringComparison.Ordinal))
        {
            return "app";
        }

        return string.Equals(type, "script", StringComparison.Ordinal) ? "behavior_script" : "twin";
    }

    private static string? ResolveBuiltinNeuronType(string scriptId) => scriptId switch
    {
        CreatorBehaviorCatalog.DefaultRouterId => "ino.router",
        CreatorBehaviorCatalog.DefaultReplyId => "ino.reply",
        CreatorBehaviorCatalog.DefaultMemoryConsolidatorId => "ino.memory-consolidator",
        _ => null,
    };

    private static string? ResolveBuiltinScriptId(string neuronType) => neuronType switch
    {
        "ino.router" => CreatorBehaviorCatalog.DefaultRouterId,
        "ino.reply" => CreatorBehaviorCatalog.DefaultReplyId,
        "ino.memory-consolidator" => CreatorBehaviorCatalog.DefaultMemoryConsolidatorId,
        _ => null,
    };

    internal static string ResolveLobeId(string typeOrAlias, string? experienceOrContract, IReadOnlySet<string> experienceIds)
    {
        if (!string.IsNullOrWhiteSpace(experienceOrContract) && experienceIds.Contains(experienceOrContract))
        {
            return $"lobe:exp:{experienceOrContract}";
        }

        if (typeOrAlias.StartsWith("app.screen.", StringComparison.OrdinalIgnoreCase))
        {
            var appId = ExtractFirstDotSegment(typeOrAlias.AsSpan("app.screen.".Length));
            if (experienceIds.Contains(appId))
            {
                return $"lobe:exp:{appId}";
            }
        }
        else if (typeOrAlias.StartsWith("app.", StringComparison.OrdinalIgnoreCase))
        {
            var appId = ExtractFirstDotSegment(typeOrAlias.AsSpan("app.".Length));
            if (experienceIds.Contains(appId))
            {
                return $"lobe:exp:{appId}";
            }
        }
        else if (experienceIds.Contains(typeOrAlias))
        {
            return $"lobe:exp:{typeOrAlias}";
        }

        if (typeOrAlias.StartsWith("ino.", StringComparison.OrdinalIgnoreCase))
        {
            return "lobe:chat";
        }

        foreach (var (lobeId, keywords) in LobeKeywordRules)
        {
            foreach (var keyword in keywords)
            {
                if (typeOrAlias.Contains(keyword, StringComparison.OrdinalIgnoreCase))
                {
                    return lobeId;
                }
            }
        }

        return "lobe:ui";
    }

    private static string ExtractFirstDotSegment(ReadOnlySpan<char> span)
    {
        var dot = span.IndexOf('.');
        return (dot >= 0 ? span[..dot] : span).ToString();
    }

    private static string ResolveSignalLobe(string signalAlias)
    {
        foreach (var (lobeId, prefixes) in SignalPrefixRules)
        {
            foreach (var prefix in prefixes)
            {
                if (signalAlias.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                {
                    return lobeId;
                }
            }
        }

        return "lobe:ui";
    }

    private static string ExtractRelateNodeLabel(RelateGraphNode node, string fallback)
    {
        foreach (var key in RelateLabelKeys)
        {
            if (node.Properties.TryGetValue(key, out var val) && val?.ToString() is { } str && !string.IsNullOrWhiteSpace(str))
            {
                return str;
            }
        }

        return $"{fallback}:{node.ElementId}";
    }

    private static string Truncate(string text, int maxLength)
        => string.IsNullOrEmpty(text) || text.Length <= maxLength ? text : text[..(maxLength - 1)] + "…";

    private static async ValueTask<string> RedactAsync(ISecretRedactor redactor, string value, CancellationToken ct)
        => string.IsNullOrEmpty(value) ? string.Empty : await redactor.Redact(value, ct).ConfigureAwait(false) ?? string.Empty;

    private static bool NodesEqual(BrainNodeProto a, BrainNodeProto b)
        => string.Equals(a.Label, b.Label, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && a.Tier == b.Tier
            && string.Equals(a.LobeId, b.LobeId, StringComparison.Ordinal)
            && string.Equals(a.ContractOrType, b.ContractOrType, StringComparison.Ordinal)
            && Math.Abs(a.Weight - b.Weight) < 0.0001
            && a.Active == b.Active
            && string.Equals(a.KnotModality, b.KnotModality, StringComparison.Ordinal)
            && a.IsStablePattern == b.IsStablePattern;

    private static bool EdgesEqual(BrainEdgeProto a, BrainEdgeProto b)
        => string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal)
            && string.Equals(a.TargetId, b.TargetId, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && string.Equals(a.Label, b.Label, StringComparison.Ordinal)
            && Math.Abs(a.Weight - b.Weight) < 0.0001;

    private static bool ObservatoryEqual(BrainVizObservatorySummaryProto? a, BrainVizObservatorySummaryProto? b)
    {
        if (ReferenceEquals(a, b))
        {
            return true;
        }

        if (a is null || b is null)
        {
            return false;
        }

        return Math.Abs(a.System1OffloadPercent - b.System1OffloadPercent) < 0.0001
            && Math.Abs(a.FractalDimension - b.FractalDimension) < 0.0001
            && a.PromotedRuleCount == b.PromotedRuleCount
            && a.KnotCount == b.KnotCount
            && Math.Abs(a.MeanGateLatencyMs - b.MeanGateLatencyMs) < 0.0001
            && string.Equals(a.PinVaultStatus, b.PinVaultStatus, StringComparison.Ordinal)
            && a.ActiveCompartments == b.ActiveCompartments
            && a.ParkedCompartments == b.ParkedCompartments
            && Math.Abs(a.PoolRamUsedMb - b.PoolRamUsedMb) < 0.0001
            && Math.Abs(a.PoolRamLimitMb - b.PoolRamLimitMb) < 0.0001
            && string.Equals(a.ReplicaStatus, b.ReplicaStatus, StringComparison.Ordinal)
            && string.Equals(a.ActiveReplica, b.ActiveReplica, StringComparison.Ordinal);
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
