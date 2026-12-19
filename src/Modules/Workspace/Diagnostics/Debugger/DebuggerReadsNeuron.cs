using System.Reflection;
using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Kernel;
using DigitalBrain.Neurons;
using DigitalBrain.Units;
using IntoChat.OS.Modules.Apps.Trace;
using IntoChat.OS.Modules.RelateDb;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Debugger;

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
        return view is null ? null : JsonSerializer.Serialize(view, WorkspaceJsonContext.Default.View);
    }

    public async Task<TracePage> Signals(string alias, string? publisher, int limit)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(alias);
        var take = Math.Clamp(limit, 1, IDebuggerReads.MaxSignals);
        if (!await Consumed(alias)) { return new TracePage([]); }
        var head = await Head(history);
        var since = Math.Max(0, head - IDebuggerReads.Window);
        var kept = new Queue<TraceEntry>();
        while (since < head)
        {
            var page = await history.Read(since, SignalPage.MaxLimit, CancellationToken.None);
            if (page.Signals.Count == 0) { break; }
            EnqueueMatchingSignals(page.Signals, alias, publisher, kept, take);
            since = page.Signals[^1].Sequence;
        }
        return new TracePage([.. kept]);
    }

    private void EnqueueMatchingSignals(IReadOnlyList<JournaledSignal> signals, string alias, string? publisher, Queue<TraceEntry> kept, int take)
    {
        foreach (var signal in signals)
        {
            var entry = TraceReaderNeuron.Entry(signal, logger);
            if (entry.Signal != alias || publisher is { } from && entry.Publisher != from) { continue; }
            kept.Enqueue(entry);
            if (kept.Count > take) { kept.Dequeue(); }
        }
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
        var head = await Head(history);
        var since = Math.Max(0, head - IDebuggerReads.Window);
        List<TraceEntry> entries = [];
        while (since < head)
        {
            var page = await history.Read(since, SignalPage.MaxLimit, CancellationToken.None);
            if (page.Signals.Count == 0) { break; }
            foreach (var signal in page.Signals)
            {
                if (signal.Publisher == publisher) { entries.Add(TraceReaderNeuron.Entry(signal, logger)); }
            }
            since = page.Signals[^1].Sequence;
        }
        return entries;
    }

    public async Task<bool> Loaded(string alias) => await IsLoaded(Require(alias));

    public Task<long> Head() => Head(history);

    internal static async Task<long> Head(ISignalHistory signalHistory)
    {
        ArgumentNullException.ThrowIfNull(signalHistory);
        long known = 0, beyond = 1;
        while ((await signalHistory.Read(beyond, 1, CancellationToken.None)).Signals.Count > 0 && beyond < long.MaxValue / 4)
        {
            known = beyond;
            beyond *= 2;
        }
        long low = known, high = beyond;
        while (low < high)
        {
            var mid = low + (high - low) / 2;
            if ((await signalHistory.Read(mid, 1, CancellationToken.None)).Signals.Count > 0) { low = mid + 1; }
            else { high = mid; }
        }
        return low;
    }

    public Task<BrainTopology> Topology()
        => new TopologySnapshotBuilder(Brain, Context, Id.Brain, logger, catalogSource, compiledApps, unitResolver, heldSynapses, relateGraphs, observer).BuildAsync();

    private async Task<bool> IsLoaded(string alias)
    {
        if (catalogSource is not { } catalog || catalog.Static.States.ContainsKey(alias)) { return true; }
        if (await HasDynamicStateAsync(alias)) { return true; }
        return await HasInstalledUnitAsync(alias);
    }

    private async Task<bool> HasDynamicStateAsync(string alias)
    {
        if (unitResolver is not { } resolver) { return false; }
        try { return (await resolver.Catalogs(Id.Brain)).Any(c => c.States.ContainsKey(alias)); }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnInspectResolverCatalogs(logger, ex);
            return false;
        }
    }

    private async Task<bool> HasInstalledUnitAsync(string alias)
    {
        try { return await Context.Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default")).Describe(alias, CancellationToken.None) is not null; }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnDescribeInstall(logger, ex);
            return false;
        }
    }

    private async Task<bool> Consumed(string signal)
    {
        if (catalogSource is not { } catalog) { return true; }
        if (catalog.Static.Synapses.Any(s => SignalOf(s) == signal)) { return true; }
        if (await IsConsumedInDynamicCatalogsAsync(signal)) { return true; }
        return signal == "time.tick" && await HasScheduledInstallsAsync();
    }

    private async Task<bool> IsConsumedInDynamicCatalogsAsync(string signal)
    {
        if (unitResolver is not { } resolver) { return false; }
        try { return (await resolver.Catalogs(Id.Brain)).Any(c => c.Synapses.Any(s => SignalOf(s) == signal)); }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnInspectConsumedCatalogs(logger, ex);
            return false;
        }
    }

    private async Task<bool> HasScheduledInstallsAsync()
    {
        try
        {
            var list = await Context.Get<IInstalls>(new NeuronId(Id.Brain, "synapse.installs", "default")).List(CancellationToken.None);
            return list.Any(r => r.Schedules.Count > 0);
        }
        catch (Exception ex) when (ex is not OperationCanceledException and not OutOfMemoryException)
        {
            WarnListSchedules(logger, ex);
            return false;
        }
    }

    private static string? SignalOf(SynapseDescriptor s)
        => s.Kind == SynapseKind.View ? null : (s.SignalAlias ?? s.Signal?.GetCustomAttribute<SignalAttribute>()?.Alias ?? s.Signal?.Name);

    private static string Require(string alias)
    {
        if (string.IsNullOrWhiteSpace(alias) || !alias.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_'))
        {
            throw new ArgumentException("Name a state alias.", nameof(alias));
        }
        return alias;
    }

    private NeuronId StateNeuron(string alias) => new(Id.Brain, alias, BrainTopologyNode.UnitStateKey);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to inspect unit resolver catalogs for alias.")]
    private static partial void WarnInspectResolverCatalogs(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to describe install for alias.")]
    private static partial void WarnDescribeInstall(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to inspect resolver catalogs for consumed signal.")]
    private static partial void WarnInspectConsumedCatalogs(ILogger logger, Exception exception);
    [LoggerMessage(Level = LogLevel.Warning, Message = "Failed to list schedules for consumed time.tick signal.")]
    private static partial void WarnListSchedules(ILogger logger, Exception exception);
}
