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

public sealed partial class WholeBrainGraphService
{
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

}
