using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Kernel.Platform.BrainTelemetry;

public sealed partial class WholeBrainGraphService
{
    private static void AddCoreLobes(BrainTopologyGraph graph)
    {
        foreach (var (id, label, contract) in CoreLobes)
        {
            graph.UpsertNode(id, label, "lobe", tier: 0, id, contract, weight: 1.5, active: false);
        }
    }

    private async Task<Dictionary<string, string>> BuildContractAliasMapAsync(CancellationToken ct)
    {
        var brainTypes = await TryReadAsync(
            () => _observer.Types(ct),
            [],
            "WholeBrainGraphService failed to read compiled brain types.").ConfigureAwait(false);
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var type in brainTypes)
        {
            if (type.Kind == TypeKind.Neuron && !string.IsNullOrWhiteSpace(type.Alias))
            {
                _ = map.TryAdd(type.Alias, type.Name);
            }
        }

        return map;
    }

    private async Task<HashSet<string>> AddExperienceLobesAsync(
        BrainId brain, BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias, CancellationToken ct)
    {
        var experienceIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var tile in await ReadInstalledAppsAsync(brain, contractByAlias, ct).ConfigureAwait(false))
        {
            if (string.IsNullOrWhiteSpace(tile.Id)) { continue; }
            _ = experienceIds.Add(tile.Id);
            var lobeId = $"lobe:exp:{tile.Id}";
            var label = string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title;
            var contract = string.IsNullOrWhiteSpace(tile.Kind) ? "experience" : tile.Kind;
            graph.UpsertNode(lobeId, label, "experience_lobe", tier: 0, lobeId, contract, 1.35, graph.IsRecentlyActive(lobeId));
        }

        AddCompiledExperienceLobes(graph, experienceIds);
        return experienceIds;
    }

    private void AddCompiledExperienceLobes(BrainTopologyGraph graph, HashSet<string> experienceIds)
    {
        if (_services.GetService<ICompiledApps>() is not { } compiledApps)
        {
            return;
        }

        foreach (var app in compiledApps.List())
        {
            if (!string.IsNullOrWhiteSpace(app.Name) && !ShippedApps.Services.Contains(app.Name) && experienceIds.Add(app.Name))
            {
                var lobeId = $"lobe:exp:{app.Name}";
                var label = string.IsNullOrWhiteSpace(app.Title) ? app.Name : app.Title;
                graph.UpsertNode(lobeId, label, "experience_lobe", tier: 0, lobeId, "compiled", 1.25, graph.IsRecentlyActive(lobeId));
            }
        }
    }

    private async Task PopulateTier1TopologyAsync(
        string brainId, BrainId brain, BrainTopologyGraph graph,
        IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        await AddLiveInstancesAsync(brain, graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddUnitCatalogNodesAsync(brain, graph, experienceIds, ct).ConfigureAwait(false);
        AddObservedActivityNodes(brainId, graph, contractByAlias, experienceIds);
        var mountedById = await AddBehaviorNodesAsync(brain, graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddHeldSynapsesAsync(brain, graph, mountedById, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        await AddSubscribedWiresAsync(graph, contractByAlias, experienceIds, ct).ConfigureAwait(false);
        AddObservedCallEdges(brainId, graph, contractByAlias, experienceIds);
    }

    private void AddObservedActivityNodes(
        string brainId, BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds)
    {
        if (_hub is null) { return; }
        foreach (var active in _hub.GetObservedNeurons(brainId))
        {
            var nodeId = active.Id.ToString();
            if (graph.HasNode(nodeId)) { continue; }
            var contract = contractByAlias.TryGetValue(active.Id.Type, out var c) ? c : active.Contract;
            var resolved = string.IsNullOrWhiteSpace(contract) ? active.Id.Type : contract;
            graph.UpsertNode(nodeId, FormatNeuronLabel(active.Id), ClassifyNeuronKind(active.Id.Type), tier: 1,
                ResolveLobeId(active.Id.Type, contract, experienceIds), resolved, 0.9, graph.IsRecentlyActive(nodeId));
        }
    }

    private void AddObservedCallEdges(
        string brainId, BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias, IReadOnlySet<string> experienceIds)
    {
        if (_hub is null) { return; }
        foreach (var callEdge in _hub.GetObservedEdges(brainId))
        {
            var sourceId = EnsureNeuronNode(graph, callEdge.Source, contractByAlias, experienceIds);
            var targetId = EnsureNeuronNode(graph, callEdge.Target, contractByAlias, experienceIds);
            var label = BrainActivityHub.ShortContractName(callEdge.Contract);
            graph.UpsertEdge($"call:{sourceId}->{targetId}:{label}", sourceId, targetId, "call", label);
        }
    }

    private async Task AddLiveInstancesAsync(
        BrainId brain, BrainTopologyGraph graph, IReadOnlyDictionary<string, string> contractByAlias,
        IReadOnlySet<string> experienceIds, CancellationToken ct)
    {
        try
        {
            await foreach (var instance in _observer.Instances(null, ct).ConfigureAwait(false))
            {
                var neuronId = NormalizeInstanceNeuronId(brain, instance.Type, instance.Key);
                var nodeId = neuronId.ToString();
                var contract = contractByAlias.TryGetValue(instance.Type, out var c) ? c : instance.Type;
                graph.UpsertNode(nodeId, FormatNeuronLabel(neuronId), ClassifyNeuronKind(neuronId.Type), tier: 1,
                    ResolveLobeId(instance.Type, contract, experienceIds), contract, 1.0, graph.IsRecentlyActive(nodeId));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            Warn_WholeBrainGraphService_failed_to_enu(_logger, ex);
        }
    }
}
