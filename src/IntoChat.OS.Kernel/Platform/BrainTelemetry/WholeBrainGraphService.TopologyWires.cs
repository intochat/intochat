using System.Reflection;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Creator;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private async Task<HashSet<string>> AddBehaviorNodesAsync(
        BrainId brain, BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        var mountedById = new HashSet<string>(StringComparer.Ordinal);
        foreach (var script in await ReadMountedBehaviorsAsync(brain, contractByAlias, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
            _ = mountedById.Add(script.ScriptId);
            var nodeId = $"behavior:{script.ScriptId}";
            var weight = 1.0 + Math.Min(1.0, Math.Log10(1 + script.ProcessedCount) * 0.25);
            graph.UpsertNode(nodeId, ShortScriptLabel(script.ScriptId), "behavior_script", tier: 1,
                ResolveLobeId(script.ExperienceId ?? script.ScriptId, script.ExperienceId, experienceIds),
                nameof(IBrain), weight, script.Status == BehaviorMountStatus.Running || graph.IsRecentlyActive(nodeId));
            AddBehaviorEdges(graph, nodeId, script.SubscribedSignals, script.ScopedContracts, contractByAlias, experienceIds);
        }

        AddBuiltinBehaviorNodes(brain, graph, mountedById, contractByAlias, experienceIds);
        return mountedById;
    }

    private static void AddBuiltinBehaviorNodes(
        BrainId brain, BrainTopologyGraph graph, HashSet<string> mountedById,
        IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds)
    {
        foreach (var builtin in CreatorBehaviorCatalog.BuiltInBehaviors())
        {
            if (mountedById.Contains(builtin.ScriptId)) { continue; }
            var nodeId = $"behavior:{builtin.ScriptId}";
            var runtimeNeuronType = ResolveBuiltinNeuronType(builtin.ScriptId);
            var isLive = runtimeNeuronType is not null
                && (contractByAlias.ContainsKey(runtimeNeuronType)
                    || graph.HasNode(new NeuronId(brain, runtimeNeuronType, "default").ToString()));
            graph.UpsertNode(nodeId, builtin.DisplayName, "builtin_behavior", tier: 1,
                ResolveLobeId(builtin.ExperienceId, builtin.ExperienceId, experienceIds),
                runtimeNeuronType ?? "InoBehavior", 1.15, isLive || graph.IsRecentlyActive(nodeId));
            AddBehaviorEdges(graph, nodeId, builtin.SubscribedSignals, builtin.ScopedContracts, contractByAlias, experienceIds);
        }
    }

    private async Task AddHeldSynapsesAsync(
        BrainId brain, BrainTopologyGraph graph, HashSet<string> mountedById,
        IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        if (_services.GetService<IHeldSynapses>() is not { } heldSynapses) { return; }
        var list = await TryReadAsync<IReadOnlyList<HeldSynapseSummary>>(() => heldSynapses.List(brain, ct), [], "WholeBrainGraphService failed to list held synapses.").ConfigureAwait(false);
        foreach (var held in list)
        {
            var scriptName = IScriptCursor.ScriptOf(held.Subscriber);
            var targetId = mountedById.Contains(scriptName) ? $"behavior:{scriptName}" : held.Subscriber.ToString();
            if (!graph.HasNode(targetId))
            {
                var active = string.Equals(held.Status, "active", StringComparison.OrdinalIgnoreCase) || graph.IsRecentlyActive(targetId);
                graph.UpsertNode(targetId, ShortScriptLabel(scriptName), "behavior_script", tier: 1, ResolveLobeId(scriptName, null, experienceIds), nameof(IScriptCursor), 1.0, active);
            }

            foreach (var alias in held.Aliases)
            {
                var sourceId = held.Source is { } pub ? EnsureNeuronNode(graph, pub, contractByAlias, experienceIds) : ResolveSignalLobe(alias);
                graph.UpsertEdge($"held:{sourceId}->{targetId}:{alias}", sourceId, targetId, "held_synapse", alias);
            }
        }
    }

    private async Task AddSubscribedWiresAsync(
        BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        var wires = await TryReadAsync(() => _observer.Wires(ct), [], "WholeBrainGraphService failed to enumerate brain wires.").ConfigureAwait(false);
        foreach (var wire in wires)
        {
            if (string.IsNullOrWhiteSpace(wire.To) || string.IsNullOrWhiteSpace(wire.Signal)) { continue; }
            var targetId = EnsureNodeIdFromString(graph, wire.To, contractByAlias, experienceIds);
            var sourceId = string.IsNullOrWhiteSpace(wire.From) || wire.From == "*"
                ? ResolveSignalLobe(wire.Signal)
                : EnsureNodeIdFromString(graph, wire.From, contractByAlias, experienceIds);
            graph.UpsertEdge($"wire:{sourceId}->{targetId}:{wire.Signal}", sourceId, targetId, "synapse", wire.Signal);
        }
    }

    private Task<AppTile[]> ReadInstalledAppsAsync(BrainId brain, IReadOnlyDictionary<string, string> contractByAlias, CancellationToken ct)
        => (contractByAlias.Count > 0 && !contractByAlias.ContainsKey("apps.installed"))
            || TryGetNeuronProxy<IInstalledApps>(new NeuronId(brain, "apps.installed", IInstalledApps.DefaultKey)) is not { } apps
            ? Task.FromResult<AppTile[]>([])
            : TryReadAsync(() => apps.List().WaitAsync(ct), [], "WholeBrainGraphService failed to read IInstalledApps.");

    private Task<BehaviorScriptManifest[]> ReadMountedBehaviorsAsync(BrainId brain, IReadOnlyDictionary<string, string> contractByAlias, CancellationToken ct)
        => (contractByAlias.Count > 0 && !contractByAlias.ContainsKey("behavior.host"))
            || TryGetNeuronProxy<IBehaviorHost>(new NeuronId(brain, "behavior.host", IBehaviorHost.DefaultKey)) is not { } host
            ? Task.FromResult<BehaviorScriptManifest[]>([])
            : TryReadAsync(() => host.ListMounted(ct), [], "WholeBrainGraphService failed to read IBehaviorHost.ListMounted.");

    private async Task AddUnitCatalogNodesAsync(BrainId brain, BrainTopologyGraph graph, IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        var catalogs = new List<SynapseCatalog>();
        if (_services.GetService<ISynapseCatalogSource>() is { } source) { catalogs.Add(source.Static); }
        if (_services.GetService<UnitResolver>() is { } resolver)
        {
            catalogs.AddRange(await TryReadAsync(() => resolver.Catalogs(brain, ct).WaitAsync(ct), [], "WholeBrainGraphService failed to resolve dynamic unit catalogs.").ConfigureAwait(false));
        }

        foreach (var catalog in catalogs)
        {
            foreach (var alias in catalog.States.Keys) { _ = EnsureUnitNode(brain, graph, alias, experienceIds); }
            foreach (var synapse in catalog.Synapses.Where(static s => s.Kind != SynapseKind.View))
            {
                var signal = synapse.SignalAlias ?? synapse.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? synapse.Signal?.Name ?? string.Empty;
                if (signal.Length == 0) { continue; }
                var targetId = EnsureUnitNode(brain, graph, synapse.StateAlias, experienceIds);
                var sourceId = ResolveSignalLobe(signal);
                graph.UpsertEdge($"unit:{sourceId}->{targetId}:{signal}", sourceId, targetId, "reaction", signal);
            }
        }
    }

    private static string EnsureUnitNode(BrainId brain, BrainTopologyGraph graph, string alias, IReadOnlySet<string> experienceIds)
    {
        var nodeId = new NeuronId(brain, alias, BrainTopologyNode.UnitStateKey).ToString();
        if (!graph.HasNode(nodeId))
        {
            graph.UpsertNode(nodeId, alias, "unit", tier: 1, ResolveLobeId(alias, alias, experienceIds), alias, 1.0, graph.IsRecentlyActive(nodeId));
        }

        return nodeId;
    }
}
