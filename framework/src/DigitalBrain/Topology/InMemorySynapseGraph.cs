using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, NeuronDescriptor> _neurons = [];
    private readonly Dictionary<string, ISynapse> _synapses = new(StringComparer.Ordinal);
    private RoutingSnapshot? _snapshot;

    public void RegisterNeuron(NeuronDescriptor neuron)
    {
        lock (_gate) { _neurons[neuron.Id] = neuron; _snapshot = null; }
    }

    public bool UnregisterNeuron(NeuronId neuronId)
    {
        lock (_gate)
        {
            if (!_neurons.Remove(neuronId)) { return false; }
            _snapshot = null;
            return true;
        }
    }

    public bool TryGetNeuron(NeuronId neuronId, out NeuronDescriptor descriptor)
        => GetSnapshot().NeuronsById.TryGetValue(neuronId, out descriptor);

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_gate)
        {
            if (_synapses.ContainsKey(synapse.Id))
            {
                throw new InvalidOperationException($"Synapse '{synapse.Id}' is already connected.");
            }

            _synapses.Add(synapse.Id, synapse);
            _snapshot = null;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask SetAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_gate) { _synapses[synapse.Id] = synapse; _snapshot = null; }
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DisconnectAsync(string synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        if (string.IsNullOrEmpty(synapseId)) { return ValueTask.FromResult(false); }
        lock (_gate)
        {
            if (!_synapses.Remove(synapseId)) { return ValueTask.FromResult(false); }
            _snapshot = null;
            return ValueTask.FromResult(true);
        }
    }

    public bool TryGetSynapse(string synapseId, [NotNullWhen(true)] out ISynapse? synapse)
    {
        if (string.IsNullOrEmpty(synapseId))
        {
            synapse = null;
            return false;
        }

        return GetSnapshot().SynapsesById.TryGetValue(synapseId, out synapse);
    }

    public IReadOnlyList<ISynapse> GetSynapses() => GetSnapshot().Synapses;

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
    {
        var snapshot = GetSnapshot();
        if (publisherId is null) { return snapshot.External; }

        var sourceId = publisherId.Value;
        var routes = new List<SynapseRoute>();
        if (snapshot.ByExact.TryGetValue((sourceId.Type, sourceId.Key), out var exact)) { AppendNonSelf(exact); }
        if (snapshot.ByType.TryGetValue(sourceId.Type, out var byType)) { AppendNonSelf(byType); }
        AppendNonSelf(snapshot.General);
        return routes;

        void AppendNonSelf(SynapseRoute[] bucket)
        {
            foreach (var route in bucket)
            {
                if (route.Target.Id != sourceId) { routes.Add(route); }
            }
        }
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private RoutingSnapshot GetSnapshot()
    {
        var current = Volatile.Read(ref _snapshot);
        if (current is not null) { return current; }
        lock (_gate) { return _snapshot ??= RoutingSnapshot.Build(_neurons, _synapses); }
    }

    private sealed record RoutingSnapshot(
        Dictionary<NeuronId, NeuronDescriptor> NeuronsById,
        Dictionary<string, ISynapse> SynapsesById,
        ISynapse[] Synapses,
        Dictionary<(string Type, string Key), SynapseRoute[]> ByExact,
        Dictionary<string, SynapseRoute[]> ByType,
        SynapseRoute[] General,
        SynapseRoute[] External)
    {
        public static RoutingSnapshot Build(
            Dictionary<NeuronId, NeuronDescriptor> sourceNeurons,
            Dictionary<string, ISynapse> sourceSynapses)
        {
            var neuronsById = new Dictionary<NeuronId, NeuronDescriptor>(sourceNeurons);
            var neurons = neuronsById.Values.ToArray();
            var synapsesById = new Dictionary<string, ISynapse>(sourceSynapses, StringComparer.Ordinal);
            var synapses = synapsesById.Values.ToArray();
            var (byExact, byType, general, external) = BuildRoutes(neurons, synapses);
            return new RoutingSnapshot(neuronsById, synapsesById, synapses, byExact, byType, general, external);
        }

        private static (
            Dictionary<(string Type, string Key), SynapseRoute[]>,
            Dictionary<string, SynapseRoute[]>,
            SynapseRoute[],
            SynapseRoute[]) BuildRoutes(NeuronDescriptor[] neurons, ISynapse[] synapses)
        {
            var (targetsByExact, targetsByType) = IndexTargetNeurons(neurons);
            var byExact = new Dictionary<(string, string), List<SynapseRoute>>();
            var byType = new Dictionary<string, List<SynapseRoute>>(StringComparer.Ordinal);
            var general = new List<SynapseRoute>();
            var external = new List<SynapseRoute>();
            foreach (var synapse in synapses)
            {
                foreach (var target in ResolveTargets(synapse.Target, neurons, targetsByExact, targetsByType))
                {
                    AddRoute(new SynapseRoute(synapse, target), byExact, byType, general, external);
                }
            }

            return (
                byExact.ToDictionary(static kv => kv.Key, static kv => kv.Value.ToArray()),
                byType.ToDictionary(static kv => kv.Key, static kv => kv.Value.ToArray(), StringComparer.Ordinal),
                [.. general],
                [.. external]);
        }

        private static (
            Dictionary<(string Type, string Key), List<NeuronDescriptor>> ByExact,
            Dictionary<string, List<NeuronDescriptor>> ByType) IndexTargetNeurons(NeuronDescriptor[] neurons)
        {
            var byExact = new Dictionary<(string Type, string Key), List<NeuronDescriptor>>();
            var byType = new Dictionary<string, List<NeuronDescriptor>>(StringComparer.Ordinal);
            foreach (var neuron in neurons)
            {
                AddToBucket(byExact, (neuron.Id.Type, neuron.Id.Key), neuron);
                AddToBucket(byType, neuron.Id.Type, neuron);
            }

            return (byExact, byType);
        }

        private static IReadOnlyList<NeuronDescriptor> ResolveTargets(
            NeuronTarget targetFilter,
            NeuronDescriptor[] allNeurons,
            Dictionary<(string Type, string Key), List<NeuronDescriptor>> targetsByExact,
            Dictionary<string, List<NeuronDescriptor>> targetsByType)
        {
            if (targetFilter.Type is not null && targetFilter.Key is not null)
            {
                return targetsByExact.TryGetValue((targetFilter.Type, targetFilter.Key), out var exactTargets)
                    ? exactTargets
                    : [];
            }

            if (targetFilter.Type is not null)
            {
                return targetsByType.TryGetValue(targetFilter.Type, out var typedTargets)
                    ? typedTargets
                    : [];
            }

            return allNeurons;
        }

        private static void AddRoute(
            SynapseRoute route,
            Dictionary<(string, string), List<SynapseRoute>> byExact,
            Dictionary<string, List<SynapseRoute>> byType,
            List<SynapseRoute> general,
            List<SynapseRoute> external)
        {
            var source = route.Synapse.Source;
            if (source.Type is not null && source.Key is not null) { AddToBucket(byExact, (source.Type, source.Key), route); return; }
            if (source.Type is not null) { AddToBucket(byType, source.Type, route); return; }
            external.Add(route);
            general.Add(route);
        }

        private static void AddToBucket<TKey, TValue>(Dictionary<TKey, List<TValue>> map, TKey key, TValue value)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list)) { list = []; map.Add(key, list); }
            list.Add(value);
        }
    }
}
