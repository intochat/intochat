using System.Reflection;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;
using HostAppRef = IntoChat.OS.Host.Primitives.AppRef;

namespace IntoChat.OS.Modules.Apps.Debugger;

internal sealed partial class TopologySnapshotBuilder(
    IBrain brain,
    INeuronContext context,
    BrainId brainId,
    ILogger logger,
    ISynapseCatalogSource? catalogSource,
    ICompiledApps? compiledApps,
    UnitResolver? unitResolver,
    IHeldSynapses? heldSynapses,
    IRelateGraphs? relateGraphs,
    IBrainObserver? observer)
{
    private readonly List<BrainTopologyNode> _nodes = [];
    private readonly HashSet<string> _nodeIds = new(StringComparer.Ordinal);
    private readonly List<BrainTopologyEdge> _edges = [];

    public async Task<BrainTopology> BuildAsync()
    {
        var units = await AddCatalogAndDynamicUnitsAsync();
        AddCompiledApps(units);
        await AddInstalledAppsAsync();
        await AddObserverGraphAsync(units);
        await AddMountedBehaviorsAsync();
        await AddHeldSynapsesAsync(units);
        await AddMemoryNodeAsync();
        var relateSummary = await AddRelateGraphAsync();
        return new BrainTopology(_nodes, [.. _edges.Distinct()]) { RelateGraph = relateSummary };
    }

    private void AddNode(BrainTopologyNode node)
    {
        if (_nodeIds.Add(node.Id)) { _nodes.Add(node); }
    }

    private async Task<HashSet<string>> AddCatalogAndDynamicUnitsAsync()
    {
        var catalog = catalogSource?.Static;
        var units = catalog?.States.Keys.ToHashSet(StringComparer.Ordinal) ?? [];
        List<SynapseCatalog> catalogs = catalog is not null ? [catalog] : [];
        if (unitResolver is not null)
        {
            try
            {
                var dynamicCatalogs = await unitResolver.Catalogs(brainId);
                catalogs.AddRange(dynamicCatalogs);
                foreach (var alias in dynamicCatalogs.SelectMany(static dc => dc.States.Keys)) { units.Add(alias); }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnDynamicCatalogs(logger, ex); }
        }
        foreach (var cat in catalogs) { AppendCatalogEntries(cat, units); }
        return units;
    }

    private void AppendCatalogEntries(SynapseCatalog cat, HashSet<string> units)
    {
        foreach (var alias in cat.States.Keys.Order(StringComparer.Ordinal))
        {
            var id = new NeuronId(brainId, alias, BrainTopologyNode.UnitStateKey);
            AddNode(new BrainTopologyNode(id.ToString(), alias, BrainGraph.RoleOf(id, units)));
        }
        foreach (var synapse in cat.Synapses.Where(static s => s.Kind != SynapseKind.View))
        {
            var signal = synapse.SignalAlias ?? synapse.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? synapse.Signal?.Name ?? "";
            if (signal.Length == 0) { continue; }
            _edges.Add(new BrainTopologyEdge("*", new NeuronId(brainId, synapse.StateAlias, BrainTopologyNode.UnitStateKey).ToString(), signal, "reaction"));
        }
    }

    private void AddCompiledApps(HashSet<string> units)
    {
        foreach (var compiled in compiledApps?.List() ?? [])
        {
            if (ShippedApps.Services.Contains(compiled.Name)) { continue; }
            var app = HostAppRef.Of(brainId, compiled.Name).Key;
            AddNode(new BrainTopologyNode(app, compiled.Title is { Length: > 0 } title ? title : compiled.Name, BrainGraph.RoleOf(app, units)));
        }
    }

    private async Task AddInstalledAppsAsync()
    {
        if (context.ClassOf("apps.installed") is null) { return; }
        try
        {
            foreach (var tile in await brain.Get<IInstalledApps>(new NeuronId(brainId, "apps.installed", IInstalledApps.DefaultKey)).List())
            {
                if (string.IsNullOrWhiteSpace(tile.Id) || string.Equals(tile.Kind, "compiled", StringComparison.OrdinalIgnoreCase) || ShippedApps.Services.Contains(tile.Id)) { continue; }
                AddNode(new BrainTopologyNode(HostAppRef.Of(brainId, tile.Id).Key, string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title, BrainTopologyNode.AppRole) { Subtitle = tile.Kind });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnInstalledApps(logger, ex); }
    }

    private async Task AddObserverGraphAsync(HashSet<string> units)
    {
        if (observer is null) { return; }
        await AddObservedInstancesAsync(observer, units);
        await AddObservedWiresAsync(observer, units);
        await AddObservedInoTypesAsync(observer);
    }

    private async Task AddObservedInstancesAsync(IBrainObserver obs, HashSet<string> units)
    {
        try
        {
            await foreach (var inst in obs.Instances(null, CancellationToken.None))
            {
                var id = NeuronId.TryParse(inst.Key, out var parsed) ? parsed : new NeuronId(brainId, inst.Type, inst.Key.StartsWith(brainId.Value + "/", StringComparison.Ordinal) ? inst.Key[(brainId.Value.Length + 1)..] : inst.Key);
                AddNode(new BrainTopologyNode(id.ToString(), LabelOf(id), BrainGraph.RoleOf(id, units)));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnInstances(logger, ex); }
    }

    private async Task AddObservedWiresAsync(IBrainObserver obs, HashSet<string> units)
    {
        try
        {
            foreach (var wire in await obs.Wires(CancellationToken.None))
            {
                if (string.IsNullOrWhiteSpace(wire.To) || string.IsNullOrWhiteSpace(wire.Signal)) { continue; }
                if (NeuronId.TryParse(wire.To, out var toId)) { AddNode(new BrainTopologyNode(toId.ToString(), LabelOf(toId), BrainGraph.RoleOf(toId, units))); }
                if (!string.IsNullOrWhiteSpace(wire.From) && wire.From != "*" && NeuronId.TryParse(wire.From, out var fromId)) { AddNode(new BrainTopologyNode(fromId.ToString(), LabelOf(fromId), BrainGraph.RoleOf(fromId, units))); }
                _edges.Add(new BrainTopologyEdge(string.IsNullOrWhiteSpace(wire.From) ? "*" : wire.From, wire.To, wire.Signal, "reaction"));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnWires(logger, ex); }
    }

    private async Task AddObservedInoTypesAsync(IBrainObserver obs)
    {
        try
        {
            foreach (var type in await obs.Types(CancellationToken.None))
            {
                if (type.Kind != TypeKind.Neuron || !type.Alias.StartsWith("ino.", StringComparison.Ordinal)) { continue; }
                var inoId = new NeuronId(brainId, type.Alias, BrainTopologyNode.UnitStateKey);
                AddNode(new BrainTopologyNode(inoId.ToString(), type.Alias, BrainTopologyNode.ScriptRole) { Subtitle = "builtin", Status = "active" });
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnInoTypes(logger, ex); }
    }

    private async Task AddMountedBehaviorsAsync()
    {
        if (context.ClassOf("behavior.host") is null) { return; }
        try
        {
            foreach (var script in await brain.Get<IBehaviorHost>(new NeuronId(brainId, "behavior.host", IBehaviorHost.DefaultKey)).ListMounted())
            {
                if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
                var scriptId = IScriptCursor.Subscriber(brainId.Value, script.ScriptId, null).ToString();
                AddNode(new BrainTopologyNode(scriptId, script.ScriptId, BrainTopologyNode.ScriptRole) { Subtitle = $"{script.Status} · {script.ProcessedCount} handled", Status = script.Status.ToString().ToLowerInvariant() });
                _edges.AddRange(script.SubscribedSignals.Where(static s => !string.IsNullOrWhiteSpace(s)).Select(sig => new BrainTopologyEdge("*", scriptId, sig, "script")));
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnMountedBehaviors(logger, ex); }
    }

    private async Task AddHeldSynapsesAsync(HashSet<string> units)
    {
        if (heldSynapses is null) { return; }
        foreach (var script in (await heldSynapses.List(brainId)).GroupBy(s => IScriptCursor.ScriptOf(s.Subscriber), StringComparer.Ordinal))
        {
            var scriptId = IScriptCursor.Subscriber(brainId.Value, script.Key, null);
            var cursor = script.Min(static s => s.Cursor);
            var head = script.Max(static s => s.StreamHead);
            var status = script.Any(static s => s.Status == "active") ? "active" : script.First().Status;
            AddNode(new BrainTopologyNode(scriptId.ToString(), script.Key, BrainGraph.RoleOf(scriptId, units)) { Subtitle = $"cursor {cursor}/{head} · {status}", Status = status, Cursor = cursor, Head = head });
            foreach (var synapse in script)
            {
                var sourceId = synapse.Source?.ToString() ?? "*";
                if (synapse.Source is { } pub) { AddNode(new BrainTopologyNode(sourceId, $"{pub.Type}/{pub.Key}", BrainGraph.RoleOf(pub, units))); }
                _edges.AddRange(synapse.Aliases.Select(alias => new BrainTopologyEdge(sourceId, scriptId.ToString(), alias, "script")));
            }
        }
    }

    private async Task AddMemoryNodeAsync()
    {
        if (context.ClassOf("ai.memory") is null) { return; }
        try
        {
            var memSnap = await brain.Get<IMemory>(new NeuronId(brainId, "ai.memory", IMemory.DefaultKey)).Read();
            AddNode(new BrainTopologyNode(new NeuronId(brainId, "ai.memory", IMemory.DefaultKey).ToString(), "Memory", BrainTopologyNode.KernelRole) { Subtitle = $"{memSnap.Notes.Length} notes · {memSnap.Facts.Length} facts · {memSnap.Episodes.Length} episodes", Status = "active" });
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException) { WarnMemoryRead(logger, ex); }
    }

    private async Task<RelateGraphSummary?> AddRelateGraphAsync()
    {
        if (relateGraphs?.For(brainId) is not { } relate) { return null; }
        var snap = await relate.SnapshotAsync(maxNodes: 200, maxRelationships: 400);
        if (snap.IsAvailable)
        {
            AddNode(new BrainTopologyNode("relate.db", "RelateDB", BrainTopologyNode.RelateRole) { Subtitle = $"{snap.Nodes.Count} nodes · {snap.Relationships.Count} rels", Status = "active" });
            foreach (var rNode in snap.Nodes.Take(40))
            {
                var label = rNode.Labels.Count > 0 ? rNode.Labels[0] : "Node";
                var nodeKey = $"relate:{rNode.ElementId}";
                AddNode(new BrainTopologyNode(nodeKey, $"{label}:{rNode.ElementId}", BrainTopologyNode.RelateRole));
                _edges.Add(new BrainTopologyEdge("relate.db", nodeKey, label, "relate"));
            }
            foreach (var rEdge in snap.Relationships.Take(80))
            {
                var src = $"relate:{rEdge.StartNodeElementId}";
                var dst = $"relate:{rEdge.EndNodeElementId}";
                if (_nodeIds.Contains(src) && _nodeIds.Contains(dst)) { _edges.Add(new BrainTopologyEdge(src, dst, rEdge.Type, "relate")); }
            }
        }
        return new RelateGraphSummary(snap.IsAvailable, snap.Nodes.Count, snap.Relationships.Count, snap.LabelCounts);
    }

    private static string LabelOf(NeuronId id) => id.Key is "default" or "main" ? id.Type : $"{id.Type}/{id.Key}";

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to resolve dynamic unit catalogs for Topology.")]
    private static partial void WarnDynamicCatalogs(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read IInstalledApps for Topology.")]
    private static partial void WarnInstalledApps(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate live instances from IBrainObserver for Topology.")]
    private static partial void WarnInstances(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate wires from IBrainObserver for Topology.")]
    private static partial void WarnWires(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate built-in Ino neuron types for Topology.")]
    private static partial void WarnInoTypes(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to list mounted behavior scripts for Topology.")]
    private static partial void WarnMountedBehaviors(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read IMemory snapshot for Topology.")]
    private static partial void WarnMemoryRead(ILogger logger, Exception exception);
}
