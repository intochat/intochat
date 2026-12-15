using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Modules.AI.Memory;
using IntoChat.OS.Modules.Apps.Scripts;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Debugger;

// The Creator's reads, run inside the brain. State and View forward to the unit's state neuron; Signals finds the journal's head
// and reads back a window of it; Topology merges the synapse catalog (static + dynamic), compiled/installed apps, live neuron
// instances & wires (IBrainObserver), mounted C# behaviors (IBehaviorHost), held script cursors, memory, and RelateDB.
[Neuron("creator.reads"), StatelessNeuron]
internal sealed partial class DebuggerReadsNeuron(
    ISignalHistory history,
    ILogger<DebuggerReadsNeuron> logger,
    ISynapseCatalogSource? catalogSource = null,
    ICompiledApps? compiledApps = null,
    UnitResolver? unitResolver = null,
    IHeldSynapses? heldSynapses = null,
    IRelateGraphs? relateGraphs = null,
    IBrainObserver? observer = null) : Neuron, IDebuggerReads
{
    private readonly ISignalHistory _history = history ?? throw new ArgumentNullException(nameof(history));
    private readonly ISynapseCatalogSource? _catalogSource = catalogSource;
    private readonly ICompiledApps? _compiledApps = compiledApps;
    private readonly UnitResolver? _unitResolver = unitResolver;
    private readonly IHeldSynapses? _heldSynapses = heldSynapses;
    private readonly IRelateGraphs? _relateGraphs = relateGraphs;
    private readonly ILogger _logger = logger;
    private readonly IBrainObserver? _observer = observer;

    public async Task<string?> State(string alias)
    {
        if (!await IsLoaded(Require(alias))) { return null; }
        var state = await Get<IStateReader>(StateNeuron(alias)).Read(alias);
        return state.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined ? null : state.GetRawText();
    }

    public async Task<string?> View(string alias)
    {
        if (!await IsLoaded(Require(alias))) { return null; }
        var view = await Get<IViewReader>(StateNeuron(alias)).Read(alias);
        return view is null ? null : JsonSerializer.Serialize(view, IntoChat.OS.Modules.Flutter.ShellUiJsonContext.Default.View);
    }

    public async Task<TracePage> Signals(string alias, string? publisher, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var take = Math.Clamp(limit, 1, IDebuggerReads.MaxSignals);
        if (!await Consumed(alias)) { return new TracePage([]); }
        var head = await Head(_history);
        var since = Math.Max(0, head - IDebuggerReads.Window);
        var kept = new Queue<TraceEntry>();
        while (since < head)
        {
            var page = await history.Read(since, SignalPage.MaxLimit, CancellationToken.None);
            if (page.Signals.Count == 0) { break; }
            foreach (var signal in page.Signals)
            {
                var entry = TraceReaderNeuron.Entry(signal, _logger);
                if (entry.Signal != alias || publisher is { } from && entry.Publisher != from) { continue; }
                kept.Enqueue(entry);
                if (kept.Count > take) { kept.Dequeue(); }
            }
            since = page.Signals[^1].Sequence;
        }
        return new TracePage([.. kept]);
    }

    public async Task<TracePage> Failures(string alias, int limit)
    {
        var take = Math.Clamp(limit, 1, IDebuggerReads.MaxSignals);
        var failed = (await Own(alias)).Where(entry => entry.Signal == "synapse.failed").TakeLast(take).ToArray();
        return new TracePage(failed);
    }

    public async Task<TraceEntry?> Failing(string alias)
        => (await Own(alias)) is [.., { Signal: "synapse.failed" } newest] ? newest : null;

    private async Task<List<TraceEntry>> Own(string alias)
    {
        if (!await IsLoaded(Require(alias))) { return []; }
        var publisher = StateNeuron(alias);
        var history = _history;
        var head = await Head(history);
        var since = Math.Max(0, head - IDebuggerReads.Window);
        List<TraceEntry> entries = [];
        while (since < head)
        {
            var page = await history.Read(since, SignalPage.MaxLimit, CancellationToken.None);
            if (page.Signals.Count == 0) { break; }
            foreach (var signal in page.Signals)
            {
                if (signal.Publisher == publisher) { entries.Add(TraceReaderNeuron.Entry(signal, _logger)); }
            }
            since = page.Signals[^1].Sequence;
        }
        return entries;
    }

    public async Task<bool> Loaded(string alias) => await IsLoaded(Require(alias));

    public Task<long> Head() => Head(_history);

    // The highest journaled sequence: doubles until a read after it is empty, then halves back.
    internal static async Task<long> Head(ISignalHistory history)
    {
        ArgumentNullException.ThrowIfNull(history);
        long known = 0, beyond = 1;
        while ((await history.Read(beyond, 1, CancellationToken.None)).Signals.Count > 0 && beyond < long.MaxValue / 4)
        {
            known = beyond;
            beyond *= 2;
        }
        // A read after `known` holds something (or known is 0); a read after `beyond` holds nothing.
        long low = known, high = beyond;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if ((await history.Read(mid, 1, CancellationToken.None)).Signals.Count > 0) { low = mid + 1; }
            else { high = mid; }
        }
        return low;
    }

    public async Task<BrainTopology> Topology()
    {
        var brain = Id.Brain.Value;
        List<BrainTopologyNode> nodes = [];
        HashSet<string> nodeIds = new(StringComparer.Ordinal);
        List<BrainTopologyEdge> edges = [];

        void AddNode(BrainTopologyNode node)
        {
            if (nodeIds.Add(node.Id)) { nodes.Add(node); }
        }

        var catalog = _catalogSource?.Static;
        var units = catalog?.States.Keys.ToHashSet(StringComparer.Ordinal) ?? [];
        List<DigitalBrain.Units.SynapseCatalog> catalogs = [];
        if (catalog is not null)
        {
            catalogs.Add(catalog);
        }
        if (_unitResolver is { } resolver)
        {
            try
            {
                var dynamicCatalogs = await resolver.Catalogs(Id.Brain);
                catalogs.AddRange(dynamicCatalogs);
                foreach (var dc in dynamicCatalogs)
                {
                    foreach (var alias in dc.States.Keys) { units.Add(alias); }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_resolve_dynamic_unit_catal(_logger, ex);
            }
        }

        foreach (var cat in catalogs)
        {
            foreach (var alias in cat.States.Keys.Order(StringComparer.Ordinal))
            {
                AddNode(new BrainTopologyNode(StateNeuron(alias).ToString(), alias, BrainGraph.RoleOf(StateNeuron(alias), units)));
            }
            foreach (var synapse in cat.Synapses.Where(s => s.Kind != SynapseKind.View))
            {
                var signal = synapse.SignalAlias ?? synapse.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? synapse.Signal?.Name ?? "";
                if (signal.Length == 0) { continue; }
                edges.Add(new BrainTopologyEdge("*", StateNeuron(synapse.StateAlias).ToString(), signal, "reaction"));
            }
        }
        foreach (var compiled in _compiledApps?.List() ?? [])
        {
            var name = compiled.Name;
            if (ShippedApps.Services.Contains(name)) { continue; }
            var app = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain), name).Key;
            AddNode(new BrainTopologyNode(app, compiled.Title is { Length: > 0 } title ? title : name, BrainGraph.RoleOf(app, units)));
        }

        // Runtime-installed non-compiled experiences (e.g. runtime IApp / agent apps).
        if (Context.ClassOf("apps.installed") is not null)
        {
            try
            {
                var installed = await Brain.Get<IInstalledApps>(new NeuronId(Id.Brain, "apps.installed", IInstalledApps.DefaultKey)).List();
                foreach (var tile in installed)
                {
                    if (string.IsNullOrWhiteSpace(tile.Id)
                        || string.Equals(tile.Kind, "compiled", StringComparison.OrdinalIgnoreCase)
                        || ShippedApps.Services.Contains(tile.Id))
                    {
                        continue;
                    }

                    var appId = IntoChat.OS.Host.Primitives.AppRef.Of(new DigitalBrain.BrainId(brain), tile.Id).Key;
                    AddNode(new BrainTopologyNode(appId, string.IsNullOrWhiteSpace(tile.Title) ? tile.Id : tile.Title, BrainTopologyNode.AppRole)
                    {
                        Subtitle = tile.Kind,
                    });
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_read_IInstalledApps_for_To(_logger, ex);
            }
        }

        // Live grain instances and durable synapse wires from IBrainObserver.
        if (_observer is { } observer)
        {
            try
            {
                await foreach (var instance in observer.Instances(null, CancellationToken.None))
                {
                    var neuronId = NeuronId.TryParse(instance.Key, out var parsed)
                        ? parsed
                        : new NeuronId(Id.Brain, instance.Type, instance.Key.StartsWith(brain + "/", StringComparison.Ordinal) ? instance.Key[(brain.Length + 1)..] : instance.Key);
                    var label = neuronId.Key is "default" or "main" ? neuronId.Type : $"{neuronId.Type}/{neuronId.Key}";
                    AddNode(new BrainTopologyNode(neuronId.ToString(), label, BrainGraph.RoleOf(neuronId, units)));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_enumerate_live_instances_f(_logger, ex);
            }

            try
            {
                foreach (var wire in await observer.Wires(CancellationToken.None))
                {
                    if (string.IsNullOrWhiteSpace(wire.To) || string.IsNullOrWhiteSpace(wire.Signal)) { continue; }
                    if (NeuronId.TryParse(wire.To, out var toId))
                    {
                        AddNode(new BrainTopologyNode(toId.ToString(), toId.Key is "default" or "main" ? toId.Type : $"{toId.Type}/{toId.Key}", BrainGraph.RoleOf(toId, units)));
                    }
                    if (!string.IsNullOrWhiteSpace(wire.From) && wire.From != "*" && NeuronId.TryParse(wire.From, out var fromId))
                    {
                        AddNode(new BrainTopologyNode(fromId.ToString(), fromId.Key is "default" or "main" ? fromId.Type : $"{fromId.Type}/{fromId.Key}", BrainGraph.RoleOf(fromId, units)));
                    }
                    edges.Add(new BrainTopologyEdge(string.IsNullOrWhiteSpace(wire.From) ? "*" : wire.From, wire.To, wire.Signal, "reaction"));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_enumerate_wires_from_IBrai(_logger, ex);
            }

            try
            {
                foreach (var type in await observer.Types(CancellationToken.None))
                {
                    if (type.Kind == TypeKind.Neuron && type.Alias.StartsWith("ino.", StringComparison.Ordinal))
                    {
                        var inoId = new NeuronId(Id.Brain, type.Alias, BrainTopologyNode.UnitStateKey);
                        AddNode(new BrainTopologyNode(inoId.ToString(), type.Alias, BrainTopologyNode.ScriptRole)
                        {
                            Subtitle = "builtin",
                            Status = "active",
                        });
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_enumerate_built_in_Ino_neu(_logger, ex);
            }
        }

        // Mounted C# behavior scripts from IBehaviorHost.
        if (Context.ClassOf("behavior.host") is not null)
        {
            try
            {
                var mounted = await Brain.Get<IBehaviorHost>(new NeuronId(Id.Brain, "behavior.host", IBehaviorHost.DefaultKey)).ListMounted();
                foreach (var script in mounted)
                {
                    if (string.IsNullOrWhiteSpace(script.ScriptId)) { continue; }
                    var scriptId = IScriptCursor.Subscriber(brain, script.ScriptId, null).ToString();
                    AddNode(new BrainTopologyNode(scriptId, script.ScriptId, BrainTopologyNode.ScriptRole)
                    {
                        Subtitle = $"{script.Status} · {script.ProcessedCount} handled",
                        Status = script.Status.ToString().ToLowerInvariant(),
                    });
                    foreach (var sig in script.SubscribedSignals)
                    {
                        if (!string.IsNullOrWhiteSpace(sig))
                        {
                            edges.Add(new BrainTopologyEdge("*", scriptId, sig, "script"));
                        }
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_list_mounted_behavior_scri(_logger, ex);
            }
        }

        // A script is one node, its brain-wide subscriber, however many follows it holds; each follow adds its edges, from its
        // publisher or from any ("*"). The node shows the slowest follow's cursor.
        if (_heldSynapses is { } held)
        {
            foreach (var script in (await held.List(Id.Brain)).GroupBy(synapse => IScriptCursor.ScriptOf(synapse.Subscriber), StringComparer.Ordinal))
            {
                var scriptId = IScriptCursor.Subscriber(brain, script.Key, null);
                var cursor = script.Min(synapse => synapse.Cursor);
                var head = script.Max(synapse => synapse.StreamHead);
                var status = script.Any(synapse => synapse.Status == "active") ? "active" : script.First().Status;
                AddNode(new BrainTopologyNode(scriptId.ToString(), script.Key, BrainGraph.RoleOf(scriptId, units))
                {
                    Subtitle = $"cursor {cursor}/{head} · {status}",
                    Status = status,
                    Cursor = cursor,
                    Head = head,
                });
                foreach (var synapse in script)
                {
                    var sourceId = synapse.Source?.ToString() ?? "*";
                    if (synapse.Source is { } publisher)
                    {
                        AddNode(new BrainTopologyNode(sourceId, $"{publisher.Type}/{publisher.Key}", BrainGraph.RoleOf(publisher, units)));
                    }
                    edges.AddRange(synapse.Aliases.Select(alias => new BrainTopologyEdge(sourceId, scriptId.ToString(), alias, "script")));
                }
            }
        }

        // Memory summary node when ai.memory is hosted.
        if (Context.ClassOf("ai.memory") is not null)
        {
            try
            {
                var memSnap = await Brain.Get<IMemory>(new NeuronId(Id.Brain, "ai.memory", IMemory.DefaultKey)).Read();
                var memId = new NeuronId(Id.Brain, "ai.memory", IMemory.DefaultKey).ToString();
                AddNode(new BrainTopologyNode(memId, "Memory", BrainTopologyNode.KernelRole)
                {
                    Subtitle = $"{memSnap.Notes.Length} notes · {memSnap.Facts.Length} facts · {memSnap.Episodes.Length} episodes",
                    Status = "active",
                });
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_read_IMemory_snapshot_for_(_logger, ex);
            }
        }

        RelateGraphSummary? relateSummary = null;
        if (_relateGraphs?.For(Id.Brain) is { } relate)
        {
            var snap = await relate.SnapshotAsync(maxNodes: 200, maxRelationships: 400);
            relateSummary = new RelateGraphSummary(
                IsAvailable: snap.IsAvailable,
                NodeCount: snap.Nodes.Count,
                RelationshipCount: snap.Relationships.Count,
                LabelCounts: snap.LabelCounts);
            if (snap.IsAvailable)
            {
                AddNode(new BrainTopologyNode("relate.db", "RelateDB", BrainTopologyNode.RelateRole)
                {
                    Subtitle = $"{snap.Nodes.Count} nodes · {snap.Relationships.Count} rels",
                    Status = "active",
                });
                foreach (var rNode in snap.Nodes.Take(40))
                {
                    var label = rNode.Labels.Count > 0 ? rNode.Labels[0] : "Node";
                    var nodeKey = $"relate:{rNode.ElementId}";
                    AddNode(new BrainTopologyNode(nodeKey, $"{label}:{rNode.ElementId}", BrainTopologyNode.RelateRole));
                    edges.Add(new BrainTopologyEdge("relate.db", nodeKey, label, "relate"));
                }
                foreach (var rEdge in snap.Relationships.Take(80))
                {
                    var src = $"relate:{rEdge.StartNodeElementId}";
                    var dst = $"relate:{rEdge.EndNodeElementId}";
                    if (nodeIds.Contains(src) && nodeIds.Contains(dst))
                    {
                        edges.Add(new BrainTopologyEdge(src, dst, rEdge.Type, "relate"));
                    }
                }
            }
        }

        return new BrainTopology(nodes, [.. edges.Distinct()])
        {
            RelateGraph = relateSummary,
        };
    }

    // A host with a synapse catalog answers nothing for an alias no loaded unit declares, without activating a neuron for it.
    private async Task<bool> IsLoaded(string alias)
    {
        if (_catalogSource is not { } catalog || catalog.Static.States.ContainsKey(alias))
        {
            return true;
        }

        if (_unitResolver is { } resolver)
        {
            try
            {
                var catalogs = await resolver.Catalogs(Id.Brain);
                if (catalogs.Any(c => c.States.ContainsKey(alias)))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_inspect_unit_resolver_cata(_logger, ex);
            }
        }

        try
        {
            var installs = Context.Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default"));
            if (await installs.Describe(alias, CancellationToken.None) is not null)
            {
                return true;
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            Warn_Failed_to_describe_install_for_alias(_logger, ex);
        }

        return false;
    }

    // Whether a loaded synapse reacts to or gates on the signal alias (true without a catalog).
    private async Task<bool> Consumed(string signal)
    {
        if (_catalogSource is not { } catalog)
        {
            return true;
        }

        if (catalog.Static.Synapses.Any(s => s.Kind != SynapseKind.View && (s.SignalAlias ?? s.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? s.Signal?.Name) == signal))
        {
            return true;
        }

        if (_unitResolver is { } resolver)
        {
            try
            {
                var catalogs = await resolver.Catalogs(Id.Brain);
                foreach (var c in catalogs)
                {
                    if (c.Synapses.Any(s => s.Kind != SynapseKind.View && (s.SignalAlias ?? s.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? s.Signal?.Name) == signal))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_inspect_resolver_catalogs_(_logger, ex);
            }
        }

        if (signal == "time.tick")
        {
            try
            {
                var installs = Context.Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default"));
                var list = await installs.List(CancellationToken.None);
                if (list.Any(r => r.Schedules.Count > 0))
                {
                    return true;
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
            {
                Warn_Failed_to_list_schedules_for_consume(_logger, ex);
            }
        }

        return false;
    }

    // An alias is one path segment of a neuron id; anything else would address another neuron.
    private static string Require(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias) || !alias.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
        { throw new ArgumentException("Name a state alias.", nameof(alias)); }
        return alias;
    }

    private NeuronId StateNeuron(string alias) => new(Id.Brain, alias, BrainTopologyNode.UnitStateKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to resolve dynamic unit catalogs for Topology.")]
    private static partial void Warn_Failed_to_resolve_dynamic_unit_catal(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read IInstalledApps for Topology.")]
    private static partial void Warn_Failed_to_read_IInstalledApps_for_To(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate live instances from IBrainObserver for Topology.")]
    private static partial void Warn_Failed_to_enumerate_live_instances_f(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate wires from IBrainObserver for Topology.")]
    private static partial void Warn_Failed_to_enumerate_wires_from_IBrai(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to enumerate built-in Ino neuron types for Topology.")]
    private static partial void Warn_Failed_to_enumerate_built_in_Ino_neu(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to list mounted behavior scripts for Topology.")]
    private static partial void Warn_Failed_to_list_mounted_behavior_scri(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to read IMemory snapshot for Topology.")]
    private static partial void Warn_Failed_to_read_IMemory_snapshot_for_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to inspect unit resolver catalogs for alias.")]
    private static partial void Warn_Failed_to_inspect_unit_resolver_cata(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to describe install for alias.")]
    private static partial void Warn_Failed_to_describe_install_for_alias(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to inspect resolver catalogs for consumed signal.")]
    private static partial void Warn_Failed_to_inspect_resolver_catalogs_(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to list schedules for consumed time.tick signal.")]
    private static partial void Warn_Failed_to_list_schedules_for_consume(ILogger logger, Exception exception);
}
