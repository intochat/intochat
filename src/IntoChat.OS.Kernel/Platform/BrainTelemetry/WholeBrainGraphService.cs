using System.Buffers;
using System.Globalization;
using System.Reflection;
using System.Text;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Kernel;
using DigitalBrain.Log;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Orleans.Hosting;
using DigitalBrain.Units;
using Grpc.Core;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Host.Logging;
using IntoChat.OS.Kernel.Platform.Proto;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

/// <summary>
/// Builds and streams the complete 3-tier brain topology (Tier 0 cortical lobes, Tier 1 live twins,
/// mounted C# scripts, built-in @Ino behaviors, signal wires, and dynamic Brain.Get&lt;T&gt; call edges,
/// and Tier 2 Memory/RelateDB constellations) and handles element inspection with vault secret redaction.
/// </summary>
public sealed class WholeBrainGraphService(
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
    private static readonly TimeSpan TopologyCheckTick = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan TopologyRefreshInterval = TimeSpan.FromSeconds(2);
    private const int MaxFlightBatchSize = 512;

    private readonly IBrainObserver _observer = observer ?? throw new ArgumentNullException(nameof(observer));
    private readonly IServiceProvider _services = services ?? throw new ArgumentNullException(nameof(services));
    private readonly BrainActivityHub? _hub = activityHub
        ?? services.GetService<BrainActivityHub>()
        ?? services.GetService<IBrainActivityTap>() as BrainActivityHub;
    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private readonly ILogger _logger = (ILogger?)logger ?? OsConsoleLog.For<WholeBrainGraphService>();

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

        var builder = new WholeBrainGraphBuilder(_hub?.GetRecentlyActiveNodeIds(brainId, ActiveNodeWindow));

        // 0. Core Tier 0 lobes
        foreach (var (id, label, contract) in CoreLobes)
        {
            builder.UpsertNode(new BrainNodeProto
            {
                Id = id,
                Label = label,
                Kind = "lobe",
                Tier = 0,
                LobeId = id,
                ContractOrType = contract,
                Weight = 1.5,
                Active = false,
            });
        }

        // Load compiled/runtime types for alias->contract resolution and availability checks
        BrainType[] brainTypes = [];
        try
        {
            brainTypes = await _observer.Types(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to read compiled brain types.");
        }

        var contractByAlias = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in brainTypes)
        {
            if (type.Kind == TypeKind.Neuron && !string.IsNullOrWhiteSpace(type.Alias))
            {
                contractByAlias.TryAdd(type.Alias, type.Name);
            }
        }

        // 0b. Installed Experiences (Tier 0 Cortical Lobes)
        var installedTiles = await TryReadInstalledAppsAsync(brain, contractByAlias, ct).ConfigureAwait(false);
        var experienceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in installedTiles)
        {
            if (string.IsNullOrWhiteSpace(tile.Id))
            {
                continue;
            }

            experienceIds.Add(tile.Id);
            var lobeId = $"lobe:exp:{tile.Id}";
            builder.UpsertNode(new BrainNodeProto
            {
                Id = lobeId,
                Label = string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title,
                Kind = "experience_lobe",
                Tier = 0,
                LobeId = lobeId,
                ContractOrType = string.IsNullOrWhiteSpace(tile.Kind) ? "experience" : tile.Kind,
                Weight = 1.35,
                Active = builder.IsRecentlyActive(lobeId),
            });
        }

        // Fallback compiled apps if IInstalledApps wasn't registered (e.g., minimal hosts)
        if (_services.GetService<ICompiledApps>() is { } compiledApps)
        {
            foreach (var app in compiledApps.List())
            {
                if (string.IsNullOrWhiteSpace(app.Name) || ShippedApps.Services.Contains(app.Name))
                {
                    continue;
                }

                if (experienceIds.Add(app.Name))
                {
                    var lobeId = $"lobe:exp:{app.Name}";
                    builder.UpsertNode(new BrainNodeProto
                    {
                        Id = lobeId,
                        Label = string.IsNullOrWhiteSpace(app.Title) ? app.Name : app.Title,
                        Kind = "experience_lobe",
                        Tier = 0,
                        LobeId = lobeId,
                        ContractOrType = "compiled",
                        Weight = 1.25,
                        Active = builder.IsRecentlyActive(lobeId),
                    });
                }
            }
        }

        // 1a. Live grain instances (IBrainObserver.Instances)
        try
        {
            await foreach (var instance in _observer.Instances(null, ct).ConfigureAwait(false))
            {
                var neuronId = NormalizeInstanceNeuronId(brain, instance.Type, instance.Key);
                var nodeId = neuronId.ToString();
                var contract = contractByAlias.TryGetValue(instance.Type, out var c) ? c : instance.Type;
                var lobeId = ResolveLobeId(instance.Type, contract, experienceIds);

                builder.UpsertNode(new BrainNodeProto
                {
                    Id = nodeId,
                    Label = FormatNeuronLabel(neuronId),
                    Kind = ClassifyNeuronKind(neuronId.Type),
                    Tier = 1,
                    LobeId = lobeId,
                    ContractOrType = contract,
                    Weight = 1.0,
                    Active = builder.IsRecentlyActive(nodeId),
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to enumerate live neuron instances.");
        }

        // 1b. Static + dynamic unit catalogs (ISynapseCatalogSource / UnitResolver)
        await AddUnitCatalogNodesAsync(brain, builder, experienceIds, ct).ConfigureAwait(false);

        // 1c. Observed active neurons from live telemetry (captures stateless & transient neurons)
        if (_hub is not null)
        {
            foreach (var active in _hub.GetObservedNeurons(brainId))
            {
                var nodeId = active.Id.ToString();
                if (!builder.HasNode(nodeId))
                {
                    var contract = contractByAlias.TryGetValue(active.Id.Type, out var c) ? c : active.Contract;
                    builder.UpsertNode(new BrainNodeProto
                    {
                        Id = nodeId,
                        Label = FormatNeuronLabel(active.Id),
                        Kind = ClassifyNeuronKind(active.Id.Type),
                        Tier = 1,
                        LobeId = ResolveLobeId(active.Id.Type, contract, experienceIds),
                        ContractOrType = string.IsNullOrWhiteSpace(contract) ? active.Id.Type : contract,
                        Weight = 0.9,
                        Active = builder.IsRecentlyActive(nodeId),
                    });
                }
            }
        }

        // 1d. Mounted IBehaviorHost C# scripts
        var mountedScripts = await TryReadMountedBehaviorsAsync(brain, contractByAlias, ct).ConfigureAwait(false);
        var mountedById = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in mountedScripts)
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId))
            {
                continue;
            }

            mountedById.Add(script.ScriptId);
            var nodeId = $"behavior:{script.ScriptId}";
            var lobeId = ResolveLobeId(script.ExperienceId ?? script.ScriptId, script.ExperienceId, experienceIds);
            builder.UpsertNode(new BrainNodeProto
            {
                Id = nodeId,
                Label = ShortScriptLabel(script.ScriptId),
                Kind = "behavior_script",
                Tier = 1,
                LobeId = lobeId,
                ContractOrType = nameof(IBehaviorScript),
                Weight = 1.0 + Math.Min(1.0, Math.Log10(1 + script.ProcessedCount) * 0.25),
                Active = script.Status == BehaviorMountStatus.Running || builder.IsRecentlyActive(nodeId),
            });

            AddBehaviorEdges(builder, nodeId, script.SubscribedSignals, script.ScopedContracts, contractByAlias, experienceIds);
        }

        // 1e. Built-in @Ino behaviors (merged with live ino.* neurons when present)
        foreach (var builtin in CreatorBehaviorCatalog.BuiltInBehaviors())
        {
            if (mountedById.Contains(builtin.ScriptId))
            {
                continue;
            }

            var nodeId = $"behavior:{builtin.ScriptId}";
            var lobeId = ResolveLobeId(builtin.ExperienceId, builtin.ExperienceId, experienceIds);
            var runtimeNeuronType = ResolveBuiltinNeuronType(builtin.ScriptId);
            var isLive = runtimeNeuronType is not null
                && (contractByAlias.ContainsKey(runtimeNeuronType)
                    || builder.HasNode(new NeuronId(brain, runtimeNeuronType, "default").ToString()));

            builder.UpsertNode(new BrainNodeProto
            {
                Id = nodeId,
                Label = builtin.DisplayName,
                Kind = "builtin_behavior",
                Tier = 1,
                LobeId = lobeId,
                ContractOrType = runtimeNeuronType ?? "InoBehavior",
                Weight = 1.15,
                Active = isLive || builder.IsRecentlyActive(nodeId),
            });

            AddBehaviorEdges(builder, nodeId, builtin.SubscribedSignals, builtin.ScopedContracts, contractByAlias, experienceIds);
        }

        // 1f. Held synapses (active script cursor followers)
        if (_services.GetService<IHeldSynapses>() is { } heldSynapses)
        {
            try
            {
                foreach (var held in await heldSynapses.List(brain, ct).ConfigureAwait(false))
                {
                    var scriptName = IScriptCursor.ScriptOf(held.Subscriber);
                    var targetId = mountedById.Contains(scriptName) ? $"behavior:{scriptName}" : held.Subscriber.ToString();
                    if (!builder.HasNode(targetId))
                    {
                        builder.UpsertNode(new BrainNodeProto
                        {
                            Id = targetId,
                            Label = ShortScriptLabel(scriptName),
                            Kind = "behavior_script",
                            Tier = 1,
                            LobeId = ResolveLobeId(scriptName, null, experienceIds),
                            ContractOrType = nameof(IScriptCursor),
                            Weight = 1.0,
                            Active = string.Equals(held.Status, "active", StringComparison.OrdinalIgnoreCase) || builder.IsRecentlyActive(targetId),
                        });
                    }

                    foreach (var alias in held.Aliases)
                    {
                        var sourceId = held.Source is { } pub
                            ? EnsureNeuronNode(builder, pub, contractByAlias, experienceIds)
                            : ResolveSignalLobe(alias);
                        builder.UpsertEdge(new BrainEdgeProto
                        {
                            Id = $"held:{sourceId}->{targetId}:{alias}",
                            SourceId = sourceId,
                            TargetId = targetId,
                            Kind = "held_synapse",
                            Label = alias,
                        });
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "WholeBrainGraphService failed to list held synapses.");
            }
        }

        // 1g. Subscribed signal edges (IBrainObserver.Wires)
        try
        {
            var wires = await _observer.Wires(ct).ConfigureAwait(false);
            foreach (var wire in wires)
            {
                if (string.IsNullOrWhiteSpace(wire.To) || string.IsNullOrWhiteSpace(wire.Signal))
                {
                    continue;
                }

                var targetId = EnsureNodeIdFromString(builder, wire.To, contractByAlias, experienceIds);
                var sourceId = string.IsNullOrWhiteSpace(wire.From) || wire.From == "*"
                    ? ResolveSignalLobe(wire.Signal)
                    : EnsureNodeIdFromString(builder, wire.From, contractByAlias, experienceIds);

                builder.UpsertEdge(new BrainEdgeProto
                {
                    Id = $"wire:{sourceId}->{targetId}:{wire.Signal}",
                    SourceId = sourceId,
                    TargetId = targetId,
                    Kind = "synapse",
                    Label = wire.Signal,
                });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to enumerate brain wires.");
        }

        // 1h. Observed dynamic Brain.Get<T> call edges from BrainActivityHub
        if (_hub is not null)
        {
            foreach (var callEdge in _hub.GetObservedEdges(brainId))
            {
                var sourceId = EnsureNeuronNode(builder, callEdge.Source, contractByAlias, experienceIds);
                var targetId = EnsureNeuronNode(builder, callEdge.Target, contractByAlias, experienceIds);
                var label = BrainActivityHub.ShortContractName(callEdge.Contract);
                builder.UpsertEdge(new BrainEdgeProto
                {
                    Id = $"call:{sourceId}->{targetId}:{label}",
                    SourceId = sourceId,
                    TargetId = targetId,
                    Kind = "call",
                    Label = label,
                });
            }
        }

        // 2. Tier 2 Constellations (IMemory & RelateDB)
        if (includeTier2Constellations)
        {
            await AddTier2MemoryAsync(brain, builder, contractByAlias, ct).ConfigureAwait(false);
            await AddTier2RelateDbAsync(brain, builder, ct).ConfigureAwait(false);
        }

        // Mark lobe activity when any child node is active
        builder.PropagateLobeActivity();

        return builder.BuildSnapshot(nowMs);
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
            await Task.WhenAny(tasks).ConfigureAwait(false);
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
                _logger.LogSwallowed(ex, "WholeBrainGraphService stream pump ended with an error.");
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

            var builtinId = ResolveBuiltinScriptId(neuronId.Type);
            if (builtinId is not null)
            {
                var builtin = CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => b.ScriptId == builtinId);
                if (builtin is not null)
                {
                    csharpSource = builtin.CSharpSource;
                    featureSource = builtin.FeatureText;
                }
            }
        }
        else if (elementId.StartsWith("behavior:", StringComparison.Ordinal))
        {
            var scriptId = elementId["behavior:".Length..];
            title = ShortScriptLabel(scriptId);
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "behavior_script" : kind;
            var details = await InspectBehaviorScriptAsync(brain, scriptId, ct).ConfigureAwait(false);
            stateJson = details.StateJson;
            csharpSource = details.CSharpSource;
            featureSource = details.FeatureSource;
        }
        else if (elementId.StartsWith("mem:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "memory_node" : kind;
            var memDetails = await InspectMemoryElementAsync(brain, elementId, ct).ConfigureAwait(false);
            title = memDetails.Title;
            stateJson = memDetails.StateJson;
            payloadJson = memDetails.PayloadJson;
        }
        else if (elementId.StartsWith("relate:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "relate_node" : kind;
            var relateDetails = await InspectRelateElementAsync(brain, elementId, ct).ConfigureAwait(false);
            title = relateDetails.Title;
            stateJson = relateDetails.StateJson;
        }
        else if (elementId.StartsWith("lobe:", StringComparison.Ordinal))
        {
            resolvedKind = string.IsNullOrWhiteSpace(kind) ? "lobe" : kind;
            var snapshot = await BuildSnapshotAsync(request.BrainId, includeTier2Constellations: false, ct).ConfigureAwait(false);
            var lobe = snapshot.Nodes.FirstOrDefault(n => n.Id == elementId);
            title = lobe?.Label ?? elementId;
            var childCount = snapshot.Nodes.Count(n => n.LobeId == elementId && n.Tier > 0);
            stateJson = WriteJson(w =>
            {
                w.WriteStartObject();
                w.WriteString("lobeId", elementId);
                w.WriteString("label", title);
                w.WriteNumber("childCount", childCount);
                w.WriteEndObject();
            });
        }

        // Populate causal chain from BrainActivityHub (by traceId or elementId)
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

        // Enrich payload_json from journaled signal history when trace_id is provided and payload is still empty
        if (string.IsNullOrEmpty(payloadJson) && !string.IsNullOrWhiteSpace(request.TraceId))
        {
            payloadJson = await TryReadTracePayloadAsync(brain, request.TraceId, ct).ConfigureAwait(false);
        }

        // MANDATORY vault secret redaction on all inspectable text fields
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
            nextNodeIds.Add(node.Id);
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
            nextEdgeIds.Add(edge.Id);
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

        return delta.UpsertedNodes.Count == 0
            && delta.RemovedNodeIds.Count == 0
            && delta.UpsertedEdges.Count == 0
            && delta.RemovedEdgeIds.Count == 0
            ? null
            : delta;
    }

    private async Task RunFlightPumpAsync(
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
                writeGate.Release();
            }
        }
    }

    private async Task RunTopologyDeltaLoopAsync(
        string brainId,
        bool includeTier2Constellations,
        BrainGraphSnapshotProto currentSnapshot,
        IServerStreamWriter<BrainActivityFrameProto> responseStream,
        SemaphoreSlim writeGate,
        CancellationToken ct)
    {
        var lastVersion = _hub?.GetTopologyVersion(brainId) ?? 0;
        var lastRefresh = _time.GetUtcNow();

        while (!ct.IsCancellationRequested)
        {
            await Task.Delay(TopologyCheckTick, ct).ConfigureAwait(false);
            var now = _time.GetUtcNow();
            var version = _hub?.GetTopologyVersion(brainId) ?? 0;
            if (version == lastVersion && now - lastRefresh < TopologyRefreshInterval)
            {
                continue;
            }

            lastVersion = version;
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
                writeGate.Release();
            }
        }
    }

    private async Task<AppTile[]> TryReadInstalledAppsAsync(
        BrainId brain,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if (contractByAlias.Count > 0 && !contractByAlias.ContainsKey("apps.installed"))
        {
            return [];
        }

        if (TryGetNeuronProxy<IInstalledApps>(new NeuronId(brain, "apps.installed", IInstalledApps.DefaultKey)) is not { } apps)
        {
            return [];
        }

        try
        {
            return await apps.List().WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to read IInstalledApps.");
            return [];
        }
    }

    private async Task<BehaviorScriptManifest[]> TryReadMountedBehaviorsAsync(
        BrainId brain,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if (contractByAlias.Count > 0 && !contractByAlias.ContainsKey("behavior.host"))
        {
            return [];
        }

        if (TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is not { } host)
        {
            return [];
        }

        try
        {
            return await host.ListMounted(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to read IBehaviorHost.ListMounted.");
            return [];
        }
    }

    private async Task AddUnitCatalogNodesAsync(
        BrainId brain,
        WholeBrainGraphBuilder builder,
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
            try
            {
                catalogs.AddRange(await resolver.Catalogs(brain, ct).WaitAsync(ct).ConfigureAwait(false));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "WholeBrainGraphService failed to resolve dynamic unit catalogs.");
            }
        }

        foreach (var catalog in catalogs)
        {
            foreach (var alias in catalog.States.Keys)
            {
                var neuronId = new NeuronId(brain, alias, BrainTopologyNode.UnitStateKey);
                var nodeId = neuronId.ToString();
                if (!builder.HasNode(nodeId))
                {
                    builder.UpsertNode(new BrainNodeProto
                    {
                        Id = nodeId,
                        Label = alias,
                        Kind = "unit",
                        Tier = 1,
                        LobeId = ResolveLobeId(alias, alias, experienceIds),
                        ContractOrType = alias,
                        Weight = 1.0,
                        Active = builder.IsRecentlyActive(nodeId),
                    });
                }
            }

            foreach (var synapse in catalog.Synapses.Where(static s => s.Kind != SynapseKind.View))
            {
                var signal = synapse.SignalAlias ?? synapse.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? synapse.Signal?.Name ?? "";
                if (signal.Length == 0)
                {
                    continue;
                }

                var targetId = new NeuronId(brain, synapse.StateAlias, BrainTopologyNode.UnitStateKey).ToString();
                var sourceId = ResolveSignalLobe(signal);
                builder.UpsertEdge(new BrainEdgeProto
                {
                    Id = $"unit:{sourceId}->{targetId}:{signal}",
                    SourceId = sourceId,
                    TargetId = targetId,
                    Kind = "reaction",
                    Label = signal,
                });
            }
        }
    }

    private async Task AddTier2MemoryAsync(
        BrainId brain,
        WholeBrainGraphBuilder builder,
        IReadOnlyDictionary<string, string> contractByAlias,
        CancellationToken ct)
    {
        if (contractByAlias.Count > 0 && !contractByAlias.ContainsKey("ai.memory"))
        {
            return;
        }

        if (TryGetNeuronProxy<IMemory>(new NeuronId(brain, "ai.memory", IMemory.DefaultKey)) is not { } memory)
        {
            return;
        }

        MemorySnapshot snapshot;
        try
        {
            snapshot = await memory.Read().WaitAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to read IMemory snapshot for Tier 2 constellations.");
            return;
        }

        foreach (var note in snapshot.Notes
            .OrderByDescending(static n => n.Trust)
            .ThenByDescending(static n => n.Importance)
            .ThenByDescending(static n => n.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:note:{note.Id}";
            builder.UpsertNode(new BrainNodeProto
            {
                Id = id,
                Label = Truncate(string.IsNullOrWhiteSpace(note.Subject) ? note.Body : note.Subject, 48),
                Kind = note.Trust == MemoryTrust.Owner ? "memory_rule" : "memory_note",
                Tier = 2,
                LobeId = "lobe:memory",
                ContractOrType = note.Scope,
                Weight = Math.Clamp(note.Importance / 10.0, 0.25, 1.5),
                Active = false,
            });
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"mem:{id}->lobe:memory",
                SourceId = "lobe:memory",
                TargetId = id,
                Kind = "constellation",
                Label = note.Trust == MemoryTrust.Owner ? "rule" : note.Kind,
            });
        }

        foreach (var fact in snapshot.Facts
            .OrderByDescending(static f => f.Importance)
            .ThenByDescending(static f => f.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:fact:{fact.Id}";
            builder.UpsertNode(new BrainNodeProto
            {
                Id = id,
                Label = Truncate(string.IsNullOrWhiteSpace(fact.Subject) ? fact.Text : fact.Subject, 48),
                Kind = "memory_fact",
                Tier = 2,
                LobeId = "lobe:memory",
                ContractOrType = "fact",
                Weight = Math.Clamp(fact.Importance / 10.0, 0.25, 1.5),
                Active = false,
            });
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"mem:{id}->lobe:memory",
                SourceId = "lobe:memory",
                TargetId = id,
                Kind = "constellation",
                Label = "fact",
            });
        }

        foreach (var episode in snapshot.Episodes
            .OrderByDescending(static e => e.Importance)
            .ThenByDescending(static e => e.RecordedAt)
            .Take(MaxTier2MemoryItemsPerKind))
        {
            var id = $"mem:ep:{episode.Id}";
            builder.UpsertNode(new BrainNodeProto
            {
                Id = id,
                Label = Truncate(episode.Summary, 48),
                Kind = "memory_episode",
                Tier = 2,
                LobeId = "lobe:memory",
                ContractOrType = episode.Agent,
                Weight = Math.Clamp(episode.Importance / 10.0, 0.25, 1.5),
                Active = false,
            });
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"mem:{id}->lobe:memory",
                SourceId = "lobe:memory",
                TargetId = id,
                Kind = "constellation",
                Label = episode.Agent,
            });
        }

        var entityBudget = MaxTier2MemoryEntities;
        foreach (var edge in snapshot.Edges.OrderByDescending(static e => e.Weight))
        {
            var srcId = $"mem:entity:{edge.SourceEntity}";
            var dstId = $"mem:entity:{edge.TargetEntity}";
            if (!builder.HasNode(srcId) && entityBudget > 0)
            {
                entityBudget--;
                builder.UpsertNode(new BrainNodeProto
                {
                    Id = srcId,
                    Label = Truncate(edge.SourceEntity, 40),
                    Kind = "memory_entity",
                    Tier = 2,
                    LobeId = "lobe:memory",
                    ContractOrType = "entity",
                    Weight = 0.65,
                    Active = false,
                });
            }
            if (!builder.HasNode(dstId) && entityBudget > 0)
            {
                entityBudget--;
                builder.UpsertNode(new BrainNodeProto
                {
                    Id = dstId,
                    Label = Truncate(edge.TargetEntity, 40),
                    Kind = "memory_entity",
                    Tier = 2,
                    LobeId = "lobe:memory",
                    ContractOrType = "entity",
                    Weight = 0.65,
                    Active = false,
                });
            }

            if (builder.HasNode(srcId) && builder.HasNode(dstId))
            {
                builder.UpsertEdge(new BrainEdgeProto
                {
                    Id = $"mem:rel:{srcId}->{dstId}:{edge.Relation}",
                    SourceId = srcId,
                    TargetId = dstId,
                    Kind = "memory_link",
                    Label = edge.Relation,
                });
            }
        }
    }

    private async Task AddTier2RelateDbAsync(BrainId brain, WholeBrainGraphBuilder builder, CancellationToken ct)
    {
        if (_services.GetService<IRelateGraphs>()?.For(brain) is not { IsAvailable: true } store)
        {
            return;
        }

        RelateGraphSnapshot snap;
        try
        {
            snap = await store.SnapshotAsync(MaxTier2RelateNodes, MaxTier2RelateEdges, ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "WholeBrainGraphService failed to read RelateDB snapshot for Tier 2 constellations.");
            return;
        }

        if (!snap.IsAvailable)
        {
            return;
        }

        var snappedIds = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in snap.Nodes)
        {
            var id = $"relate:{node.ElementId}";
            snappedIds.Add(node.ElementId);
            var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
            var displayName = ExtractRelateNodeLabel(node, primaryLabel);
            builder.UpsertNode(new BrainNodeProto
            {
                Id = id,
                Label = Truncate(displayName, 48),
                Kind = "relate_node",
                Tier = 2,
                LobeId = "lobe:relatedb",
                ContractOrType = primaryLabel,
                Weight = 0.75,
                Active = false,
            });
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"relate:orbit:{id}",
                SourceId = "lobe:relatedb",
                TargetId = id,
                Kind = "constellation",
                Label = primaryLabel,
            });
        }

        foreach (var rel in snap.Relationships)
        {
            if (snappedIds.Contains(rel.StartNodeElementId) && snappedIds.Contains(rel.EndNodeElementId))
            {
                var src = $"relate:{rel.StartNodeElementId}";
                var dst = $"relate:{rel.EndNodeElementId}";
                builder.UpsertEdge(new BrainEdgeProto
                {
                    Id = $"relate:edge:{rel.ElementId}",
                    SourceId = src,
                    TargetId = dst,
                    Kind = "relate_link",
                    Label = rel.Type,
                });
            }
        }
    }

    private async Task<(string StateJson, string CSharpSource, string FeatureSource)> InspectBehaviorScriptAsync(
        BrainId brain,
        string scriptId,
        CancellationToken ct)
    {
        var builtin = CreatorBehaviorCatalog.BuiltInBehaviors().FirstOrDefault(b => string.Equals(b.ScriptId, scriptId, StringComparison.Ordinal));
        var csharp = builtin?.CSharpSource ?? string.Empty;
        var feature = builtin?.FeatureText ?? string.Empty;

        BehaviorScriptManifest? mountedManifest = null;
        if (TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is { } host)
        {
            try
            {
                var list = await host.ListMounted(ct).ConfigureAwait(false);
                mountedManifest = list.FirstOrDefault(m => string.Equals(m.ScriptId, scriptId, StringComparison.Ordinal));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "InspectBehaviorScript failed querying IBehaviorHost.");
            }
        }

        if (string.IsNullOrEmpty(csharp)
            && TryGetNeuronProxy<ISavedScripts>(new NeuronId(brain, "workspace.scripts", IScriptHost.DefaultKey)) is { } savedHost)
        {
            try
            {
                var saved = await savedHost.ListAsync(ct).ConfigureAwait(false);
                var match = saved.FirstOrDefault(s => string.Equals(s.Name, scriptId, StringComparison.Ordinal));
                if (match is not null)
                {
                    csharp = match.Source;
                    if (string.IsNullOrEmpty(feature))
                    {
                        feature = match.Summary;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _logger.LogSwallowed(ex, "InspectBehaviorScript failed querying ISavedScripts.");
            }
        }

        var stateJson = WriteJson(w =>
        {
            w.WriteStartObject();
            w.WriteString("scriptId", scriptId);
            if (mountedManifest is not null)
            {
                w.WriteString("status", mountedManifest.Status.ToString());
                w.WriteString("sha256", mountedManifest.Sha256);
                w.WriteNumber("processedCount", mountedManifest.ProcessedCount);
                if (!string.IsNullOrWhiteSpace(mountedManifest.LastError))
                {
                    w.WriteString("lastError", mountedManifest.LastError);
                }
                w.WriteStartArray("scopedContracts");
                foreach (var c in mountedManifest.ScopedContracts) { w.WriteStringValue(c); }
                w.WriteEndArray();
                w.WriteStartArray("subscribedSignals");
                foreach (var s in mountedManifest.SubscribedSignals) { w.WriteStringValue(s); }
                w.WriteEndArray();
            }
            else if (builtin is not null)
            {
                w.WriteString("status", "builtin");
                w.WriteString("sha256", builtin.Sha256);
                w.WriteStartArray("scopedContracts");
                foreach (var c in builtin.ScopedContracts) { w.WriteStringValue(c); }
                w.WriteEndArray();
                w.WriteStartArray("subscribedSignals");
                foreach (var s in builtin.SubscribedSignals) { w.WriteStringValue(s); }
                w.WriteEndArray();
            }
            w.WriteEndObject();
        });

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

        try
        {
            var snap = await memory.Read().WaitAsync(ct).ConfigureAwait(false);
            if (elementId.StartsWith("mem:note:", StringComparison.Ordinal))
            {
                var id = elementId["mem:note:".Length..];
                if (snap.Notes.FirstOrDefault(n => n.Id == id) is { } note)
                {
                    var json = WriteJson(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("id", note.Id);
                        w.WriteString("kind", note.Kind);
                        w.WriteString("scope", note.Scope);
                        w.WriteString("trust", note.Trust.ToString());
                        w.WriteString("subject", note.Subject);
                        w.WriteString("body", note.Body);
                        w.WriteNumber("importance", note.Importance);
                        w.WriteString("recordedAt", note.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
                        w.WriteEndObject();
                    });
                    return (note.Subject, json, note.Body);
                }
            }
            else if (elementId.StartsWith("mem:fact:", StringComparison.Ordinal))
            {
                var id = elementId["mem:fact:".Length..];
                if (snap.Facts.FirstOrDefault(f => f.Id == id) is { } fact)
                {
                    var json = WriteJson(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("id", fact.Id);
                        w.WriteString("subject", fact.Subject);
                        w.WriteString("text", fact.Text);
                        w.WriteNumber("importance", fact.Importance);
                        w.WriteString("recordedAt", fact.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
                        w.WriteEndObject();
                    });
                    return (fact.Subject, json, fact.Text);
                }
            }
            else if (elementId.StartsWith("mem:ep:", StringComparison.Ordinal))
            {
                var id = elementId["mem:ep:".Length..];
                if (snap.Episodes.FirstOrDefault(e => e.Id == id) is { } ep)
                {
                    var json = WriteJson(w =>
                    {
                        w.WriteStartObject();
                        w.WriteString("id", ep.Id);
                        w.WriteString("agent", ep.Agent);
                        w.WriteString("summary", ep.Summary);
                        w.WriteNumber("importance", ep.Importance);
                        w.WriteString("recordedAt", ep.RecordedAt.ToString("O", CultureInfo.InvariantCulture));
                        w.WriteEndObject();
                    });
                    return ($"{ep.Agent} episode", json, ep.Summary);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "InspectMemoryElement failed reading IMemory.");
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
        try
        {
            var snap = await store.SnapshotAsync(200, 400, ct).ConfigureAwait(false);
            var node = snap.Nodes.FirstOrDefault(n => string.Equals(n.ElementId, targetElementId, StringComparison.Ordinal));
            if (node is null)
            {
                return (elementId, "{}");
            }

            var primaryLabel = node.Labels.Count > 0 ? node.Labels[0] : "Node";
            var title = ExtractRelateNodeLabel(node, primaryLabel);
            var json = WriteJson(w =>
            {
                w.WriteStartObject();
                w.WriteString("elementId", node.ElementId);
                w.WriteStartArray("labels");
                foreach (var l in node.Labels) { w.WriteStringValue(l); }
                w.WriteEndArray();
                w.WriteStartObject("properties");
                foreach (var (k, v) in node.Properties)
                {
                    w.WritePropertyName(k);
                    WriteAnyJsonValue(w, v);
                }
                w.WriteEndObject();
                w.WriteEndObject();
            });
            return (title, json);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "InspectRelateElement failed reading RelateDB snapshot.");
            return (elementId, "{}");
        }
    }

    private async Task<string> TryReadTracePayloadAsync(BrainId brain, string traceId, CancellationToken ct)
    {
        if (_services.GetService<Func<BrainId, ISignalHistory>>() is not { } historyFactory)
        {
            return string.Empty;
        }

        try
        {
            var history = historyFactory(brain);
            var page = await history.ReadTrace(traceId, 0, 20, ct).ConfigureAwait(false);
            if (page.Signals.Count == 0)
            {
                return string.Empty;
            }

            return WriteJson(w =>
            {
                w.WriteStartArray();
                foreach (var item in page.Signals)
                {
                    w.WriteStartObject();
                    w.WriteNumber("sequence", item.Sequence);
                    w.WriteString("publisher", item.Publisher.ToString());
                    w.WriteString("alias", item.Signal?.GetType().GetCustomAttribute<SignalAttribute>()?.Alias ?? item.Signal?.GetType().Name ?? string.Empty);
                    w.WriteString("at", item.At.ToString("O", CultureInfo.InvariantCulture));
                    w.WriteEndObject();
                }
                w.WriteEndArray();
            });
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, "TryReadTracePayload failed reading ISignalHistory.");
            return string.Empty;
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
                _logger.LogSwallowed(ex, $"Could not create INeuronProxies proxy for {id}.");
                return null;
            }
        }

        try
        {
            return SiloNeurons.Get<T>(_services, id);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _logger.LogSwallowed(ex, $"Could not create SiloNeurons proxy for {id}.");
            return null;
        }
    }

    private void AddBehaviorEdges(
        WholeBrainGraphBuilder builder,
        string behaviorNodeId,
        IReadOnlyList<string> subscribedSignals,
        IReadOnlyList<string> scopedContracts,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        foreach (var signal in subscribedSignals)
        {
            if (string.IsNullOrWhiteSpace(signal))
            {
                continue;
            }

            var sourceLobe = ResolveSignalLobe(signal);
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"sub:{sourceLobe}->{behaviorNodeId}:{signal}",
                SourceId = sourceLobe,
                TargetId = behaviorNodeId,
                Kind = "subscription",
                Label = signal,
            });
        }

        foreach (var contract in scopedContracts)
        {
            if (string.IsNullOrWhiteSpace(contract))
            {
                continue;
            }

            var targetId = ResolveContractTargetNode(builder, contract, contractByAlias, experienceIds);
            var label = BrainActivityHub.ShortContractName(contract);
            builder.UpsertEdge(new BrainEdgeProto
            {
                Id = $"scope:{behaviorNodeId}->{targetId}:{label}",
                SourceId = behaviorNodeId,
                TargetId = targetId,
                Kind = "scoped_call",
                Label = label,
            });
        }
    }

    private static string ResolveContractTargetNode(
        WholeBrainGraphBuilder builder,
        string contract,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var shortName = BrainActivityHub.ShortContractName(contract);
        var match = builder.FindNodeByContract(contract, shortName);
        if (match is not null)
        {
            return match;
        }

        if (contractByAlias.TryGetValue(contract, out var mapped) && builder.FindNodeByContract(mapped, shortName) is { } mappedMatch)
        {
            return mappedMatch;
        }

        return ResolveLobeId(contract, contract, experienceIds);
    }

    private static string EnsureNodeIdFromString(
        WholeBrainGraphBuilder builder,
        string rawId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        if (NeuronId.TryParse(rawId, out var parsed))
        {
            return EnsureNeuronNode(builder, parsed, contractByAlias, experienceIds);
        }

        if (!builder.HasNode(rawId))
        {
            builder.UpsertNode(new BrainNodeProto
            {
                Id = rawId,
                Label = rawId.Split('/') is { Length: > 2 } parts ? string.Join('/', parts[2..]) : rawId,
                Kind = ClassifyNeuronKind(rawId),
                Tier = 1,
                LobeId = ResolveLobeId(rawId, null, experienceIds),
                ContractOrType = rawId,
                Weight = 0.9,
                Active = builder.IsRecentlyActive(rawId),
            });
        }

        return rawId;
    }

    private static string EnsureNeuronNode(
        WholeBrainGraphBuilder builder,
        NeuronId neuronId,
        IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds)
    {
        var nodeId = neuronId.ToString();
        if (!builder.HasNode(nodeId))
        {
            var contract = contractByAlias.TryGetValue(neuronId.Type, out var c) ? c : neuronId.Type;
            builder.UpsertNode(new BrainNodeProto
            {
                Id = nodeId,
                Label = FormatNeuronLabel(neuronId),
                Kind = ClassifyNeuronKind(neuronId.Type),
                Tier = 1,
                LobeId = ResolveLobeId(neuronId.Type, contract, experienceIds),
                ContractOrType = contract,
                Weight = 0.9,
                Active = builder.IsRecentlyActive(nodeId),
            });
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
        if (type.StartsWith("ino.", StringComparison.Ordinal)) { return "builtin_behavior"; }
        if (type.StartsWith("control.", StringComparison.Ordinal)) { return "control"; }
        if (type.StartsWith("app.", StringComparison.Ordinal)) { return "app"; }
        if (string.Equals(type, "script", StringComparison.Ordinal)) { return "behavior_script"; }
        return "twin";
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

        var t = typeOrAlias.ToLowerInvariant();
        if (t.StartsWith("app.screen.", StringComparison.Ordinal))
        {
            var appId = t["app.screen.".Length..].Split('.')[0];
            if (experienceIds.Contains(appId)) { return $"lobe:exp:{appId}"; }
        }
        else if (t.StartsWith("app.", StringComparison.Ordinal))
        {
            var appId = t["app.".Length..].Split('.')[0];
            if (experienceIds.Contains(appId)) { return $"lobe:exp:{appId}"; }
        }
        else if (experienceIds.Contains(typeOrAlias))
        {
            return $"lobe:exp:{typeOrAlias}";
        }

        if (t.Contains("memory", StringComparison.Ordinal) || t.Contains("knowledge", StringComparison.Ordinal) || t.Contains("journal", StringComparison.Ordinal))
        {
            return "lobe:memory";
        }
        if (t.Contains("conversation", StringComparison.Ordinal) || t.StartsWith("ino.", StringComparison.Ordinal) || t.Contains("ai.", StringComparison.Ordinal) || t.Contains("chat", StringComparison.Ordinal) || t.Contains("llm", StringComparison.Ordinal))
        {
            return "lobe:chat";
        }
        if (t.Contains("identity", StringComparison.Ordinal) || t.Contains("secret", StringComparison.Ordinal) || t.Contains("vault", StringComparison.Ordinal) || t.Contains("grant", StringComparison.Ordinal) || t.Contains("friend", StringComparison.Ordinal))
        {
            return "lobe:identity";
        }
        if (t.Contains("devbox", StringComparison.Ordinal) || t.Contains("roslyn", StringComparison.Ordinal) || t.Contains("sandbox", StringComparison.Ordinal) || t.Contains("creator", StringComparison.Ordinal) || t.Contains("behavior", StringComparison.Ordinal) || t.Contains("script", StringComparison.Ordinal))
        {
            return "lobe:devbox";
        }
        if (t.Contains("relate", StringComparison.Ordinal))
        {
            return "lobe:relatedb";
        }
        if (t.Contains("github", StringComparison.Ordinal) || t.Contains("linear", StringComparison.Ordinal) || t.Contains("gmail", StringComparison.Ordinal) || t.Contains("drive", StringComparison.Ordinal) || t.Contains("salesforce", StringComparison.Ordinal) || t.Contains("azure", StringComparison.Ordinal) || t.Contains("postgres", StringComparison.Ordinal) || t.Contains("clickhouse", StringComparison.Ordinal) || t.Contains("windows", StringComparison.Ordinal) || t.Contains("mcp", StringComparison.Ordinal) || t.Contains("connection", StringComparison.Ordinal) || t.Contains("integration", StringComparison.Ordinal))
        {
            return "lobe:integrations";
        }

        return "lobe:ui";
    }

    private static string ResolveSignalLobe(string signalAlias)
    {
        var s = signalAlias.ToLowerInvariant();
        if (s.StartsWith("conversation.", StringComparison.Ordinal) || s.StartsWith("ino.", StringComparison.Ordinal)) { return "lobe:chat"; }
        if (s.StartsWith("ai.memory", StringComparison.Ordinal)) { return "lobe:memory"; }
        if (s.StartsWith("identity.", StringComparison.Ordinal) || s.StartsWith("secrets.", StringComparison.Ordinal) || s.StartsWith("friends.", StringComparison.Ordinal)) { return "lobe:identity"; }
        if (s.StartsWith("relate.", StringComparison.Ordinal)) { return "lobe:relatedb"; }
        if (s.StartsWith("devbox.", StringComparison.Ordinal) || s.StartsWith("behavior.", StringComparison.Ordinal) || s.StartsWith("synapse.", StringComparison.Ordinal)) { return "lobe:devbox"; }
        if (s.StartsWith("github.", StringComparison.Ordinal) || s.StartsWith("linear.", StringComparison.Ordinal) || s.StartsWith("connection.", StringComparison.Ordinal) || s.StartsWith("mcp.", StringComparison.Ordinal)) { return "lobe:integrations"; }
        return "lobe:ui";
    }

    private static string ExtractRelateNodeLabel(RelateGraphNode node, string fallback)
    {
        foreach (var key in new[] { "name", "title", "identifier", "id", "slug" })
        {
            if (node.Properties.TryGetValue(key, out var val) && val is not null)
            {
                var str = val.ToString();
                if (!string.IsNullOrWhiteSpace(str))
                {
                    return str;
                }
            }
        }
        return $"{fallback}:{node.ElementId}";
    }

    private static string Truncate(string text, int maxLength)
    {
        if (string.IsNullOrEmpty(text) || text.Length <= maxLength)
        {
            return text;
        }
        return text[..(maxLength - 1)] + "…";
    }

    private static async ValueTask<string> RedactAsync(ISecretRedactor redactor, string value, CancellationToken ct)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }
        return await redactor.Redact(value, ct).ConfigureAwait(false) ?? string.Empty;
    }

    private static string WriteJson(Action<Utf8JsonWriter> write)
    {
        var buffer = new ArrayBufferWriter<byte>(256);
        using (var writer = new Utf8JsonWriter(buffer))
        {
            write(writer);
        }
        return Encoding.UTF8.GetString(buffer.WrittenSpan);
    }

    private static void WriteAnyJsonValue(Utf8JsonWriter writer, object? value)
    {
        switch (value)
        {
            case null: writer.WriteNullValue(); break;
            case string s: writer.WriteStringValue(s); break;
            case bool b: writer.WriteBooleanValue(b); break;
            case int i: writer.WriteNumberValue(i); break;
            case long l: writer.WriteNumberValue(l); break;
            case double d: writer.WriteNumberValue(d); break;
            case float f: writer.WriteNumberValue(f); break;
            case decimal m: writer.WriteNumberValue(m); break;
            default: writer.WriteStringValue(value.ToString()); break;
        }
    }

    private static bool NodesEqual(BrainNodeProto a, BrainNodeProto b)
        => string.Equals(a.Label, b.Label, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && a.Tier == b.Tier
            && string.Equals(a.LobeId, b.LobeId, StringComparison.Ordinal)
            && string.Equals(a.ContractOrType, b.ContractOrType, StringComparison.Ordinal)
            && Math.Abs(a.Weight - b.Weight) < 0.0001
            && a.Active == b.Active;

    private static bool EdgesEqual(BrainEdgeProto a, BrainEdgeProto b)
        => string.Equals(a.SourceId, b.SourceId, StringComparison.Ordinal)
            && string.Equals(a.TargetId, b.TargetId, StringComparison.Ordinal)
            && string.Equals(a.Kind, b.Kind, StringComparison.Ordinal)
            && string.Equals(a.Label, b.Label, StringComparison.Ordinal);
}

internal sealed class WholeBrainGraphBuilder(HashSet<string>? recentlyActive)
{
    private readonly Dictionary<string, BrainNodeProto> _nodes = new(StringComparer.Ordinal);
    private readonly Dictionary<string, BrainEdgeProto> _edges = new(StringComparer.Ordinal);
    private readonly HashSet<string> _recentlyActive = recentlyActive ?? new HashSet<string>(StringComparer.Ordinal);

    public bool HasNode(string id) => _nodes.ContainsKey(id);

    public bool IsRecentlyActive(string id) => _recentlyActive.Contains(id);

    public void UpsertNode(BrainNodeProto node) => _nodes[node.Id] = node;

    public void UpsertEdge(BrainEdgeProto edge) => _edges[edge.Id] = edge;

    public string? FindNodeByContract(string fullContract, string shortName)
    {
        foreach (var node in _nodes.Values)
        {
            if (node.Tier == 1
                && (string.Equals(node.ContractOrType, fullContract, StringComparison.OrdinalIgnoreCase)
                    || string.Equals(node.ContractOrType, shortName, StringComparison.OrdinalIgnoreCase)
                    || node.ContractOrType.EndsWith("." + shortName, StringComparison.OrdinalIgnoreCase)))
            {
                return node.Id;
            }
        }
        return null;
    }

    public void PropagateLobeActivity()
    {
        var activeLobes = new HashSet<string>(StringComparer.Ordinal);
        foreach (var node in _nodes.Values)
        {
            if (node.Tier > 0 && node.Active && !string.IsNullOrEmpty(node.LobeId))
            {
                activeLobes.Add(node.LobeId);
            }
        }

        foreach (var lobeId in activeLobes)
        {
            if (_nodes.TryGetValue(lobeId, out var lobe))
            {
                lobe.Active = true;
            }
        }
    }

    public BrainGraphSnapshotProto BuildSnapshot(long serverTimeMs)
    {
        var snapshot = new BrainGraphSnapshotProto { ServerTimeMs = serverTimeMs };
        foreach (var node in _nodes.Values.OrderBy(static n => n.Tier).ThenBy(static n => n.Id, StringComparer.Ordinal))
        {
            snapshot.Nodes.Add(node);
        }
        foreach (var edge in _edges.Values.OrderBy(static e => e.Id, StringComparer.Ordinal))
        {
            snapshot.Edges.Add(edge);
        }
        return snapshot;
    }
}
