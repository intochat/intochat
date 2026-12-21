using System.Diagnostics.CodeAnalysis;

namespace DigitalBrain.Topology;

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _gate = new();
    private readonly Dictionary<NeuronId, NeuronDescriptor> _neurons = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapses = [];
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

    public IReadOnlyList<NeuronDescriptor> GetNeurons() => GetSnapshot().Neurons;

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
                throw new InvalidOperationException(
                    $"Synapse '{synapse.Id}' is already connected. Use SetSynapseAsync to replace an active synapse atomically.");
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

    public ValueTask<bool> DisconnectAsync(SynapseId synapseId, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        lock (_gate)
        {
            if (!_synapses.Remove(synapseId)) { return ValueTask.FromResult(false); }
            _snapshot = null;
            return ValueTask.FromResult(true);
        }
    }

    public bool TryGetSynapse(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
        => GetSnapshot().SynapsesById.TryGetValue(synapseId, out synapse);

    public IReadOnlyList<ISynapse> GetSynapses() => GetSnapshot().Synapses;

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(NeuronId? publisherId)
    {
        var snapshot = GetSnapshot();
        if (publisherId is null) { return snapshot.External; }

        var sourceId = publisherId.Value;
        var meaning = snapshot.NeuronsById.TryGetValue(sourceId, out var desc) ? desc.Meaning : null;
        var routes = new List<SynapseRoute>();
        if (snapshot.ByExact.TryGetValue((sourceId.Type, sourceId.Key), out var exact))
        {
            AppendNonSelf(exact);
        }

        if (snapshot.ByType.TryGetValue(sourceId.Type, out var byType))
        {
            AppendNonSelf(byType);
        }

        foreach (var route in snapshot.General)
        {
            if (route.Target.Id != sourceId && route.Synapse.Source.Matches(sourceId, meaning))
            {
                routes.Add(route);
            }
        }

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
        lock (_gate)
        {
            return _snapshot ??= RoutingSnapshot.Build(_neurons, _synapses);
        }
    }

    private sealed record RoutingSnapshot(
        Dictionary<NeuronId, NeuronDescriptor> NeuronsById,
        NeuronDescriptor[] Neurons,
        Dictionary<SynapseId, ISynapse> SynapsesById,
        ISynapse[] Synapses,
        Dictionary<(string Type, string Key), SynapseRoute[]> ByExact,
        Dictionary<string, SynapseRoute[]> ByType,
        SynapseRoute[] General,
        SynapseRoute[] External)
    {
        public static RoutingSnapshot Build(
            Dictionary<NeuronId, NeuronDescriptor> sourceNeurons,
            Dictionary<SynapseId, ISynapse> sourceSynapses)
        {
            var neuronsById = new Dictionary<NeuronId, NeuronDescriptor>(sourceNeurons);
            var neurons = neuronsById.Values.ToArray();
            var synapsesById = new Dictionary<SynapseId, ISynapse>(sourceSynapses);
            var synapses = synapsesById.Values.ToArray();
            var byExact = new Dictionary<(string, string), List<SynapseRoute>>();
            var byType = new Dictionary<string, List<SynapseRoute>>(StringComparer.Ordinal);
            var general = new List<SynapseRoute>();
            var external = new List<SynapseRoute>();

            foreach (var synapse in synapses)
            {
                foreach (var target in neurons)
                {
                    if (!synapse.Target.Matches(target.Id, target.Meaning)) { continue; }
                    AddRoute(new SynapseRoute(synapse, target), byExact, byType, general, external);
                }
            }

            return new RoutingSnapshot(
                neuronsById,
                neurons,
                synapsesById,
                synapses,
                byExact.ToDictionary(static kv => kv.Key, static kv => kv.Value.ToArray()),
                byType.ToDictionary(static kv => kv.Key, static kv => kv.Value.ToArray(), StringComparer.Ordinal),
                [.. general],
                [.. external]);
        }

        private static void AddRoute(
            SynapseRoute route,
            Dictionary<(string, string), List<SynapseRoute>> byExact,
            Dictionary<string, List<SynapseRoute>> byType,
            List<SynapseRoute> general,
            List<SynapseRoute> external)
        {
            switch (route.Synapse.Source)
            {
                case NeuronTarget.Any:
                    external.Add(route);
                    general.Add(route);
                    break;
                case NeuronTarget.Exact exact:
                    AddToBucket(byExact, (exact.Type, exact.Key), route);
                    break;
                case NeuronTarget.ByType type:
                    AddToBucket(byType, type.Type, route);
                    break;
                case NeuronTarget.Near:
                    general.Add(route);
                    break;
                default:
                    general.Add(route);
                    break;
            }
        }

        private static void AddToBucket<TKey>(Dictionary<TKey, List<SynapseRoute>> map, TKey key, SynapseRoute route)
            where TKey : notnull
        {
            if (!map.TryGetValue(key, out var list))
            {
                list = [];
                map.Add(key, list);
            }

            list.Add(route);
        }
    }
}
