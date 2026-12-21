using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Synapses;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Topology;

public readonly record struct SynapseRoute(ISynapse Synapse, NeuronDescriptor Target);

public interface ISynapseGraph
{
    void Connect(ISynapse synapse);

    bool Disconnect(SynapseId synapseId);

    bool TryGet(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse);

    IReadOnlyList<SynapseSnapshot> ExportSnapshots();

    IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(INeuronRuntime neuronRuntime, NeuronId? publisherId);

    IReadOnlyList<ISynapse> ResolveVetoSynapses(INeuronRuntime neuronRuntime, NeuronId? publisherId, NeuronDescriptor subscriber);
}

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _mutationGate = new();
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];
    private readonly ActivationThreshold _defaultThreshold;
    private long _synapseVersion;
    private MemoizedRoutingTable? _memoizedTable;

    public InMemorySynapseGraph(IOptions<BrainOptions>? options = null)
    {
        var opts = options?.Value ?? new BrainOptions();
        opts.EnsureValid();
        _defaultThreshold = new ActivationThreshold(opts.Propagation.DefaultActivationThreshold);
    }

    public void Connect(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_mutationGate)
        {
            if (_synapsesById.ContainsKey(synapse.Id))
            {
                throw new InvalidOperationException(
                    $"Synapse '{synapse.Id}' is already connected. Disconnect it explicitly before replacing.");
            }

            _synapsesById.Add(synapse.Id, synapse);
            _synapseVersion++;
            _memoizedTable = null;
        }
    }

    public bool Disconnect(SynapseId synapseId)
    {
        lock (_mutationGate)
        {
            if (!_synapsesById.Remove(synapseId)) { return false; }
            _synapseVersion++;
            _memoizedTable = null;
            return true;
        }
    }

    public bool TryGet(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse)
    {
        lock (_mutationGate)
        {
            return _synapsesById.TryGetValue(synapseId, out synapse);
        }
    }

    public IReadOnlyList<SynapseSnapshot> ExportSnapshots()
    {
        ISynapse[] copy;
        lock (_mutationGate) { copy = [.. _synapsesById.Values]; }
        return [.. copy.Where(static s => s.CanSnapshot).Select(static s => s.ToSnapshot())];
    }

    public IReadOnlyList<SynapseRoute> ResolveOutgoingRoutes(INeuronRuntime neuronRuntime, NeuronId? publisherId)
    {
        var table = GetOrBuildMemoizedTable(neuronRuntime);
        if (publisherId is null) { return table.ExternalRoutes; }
        if (table.RoutesByNeuron.TryGetValue(publisherId.Value, out var routes)) { return routes; }

        var unmountedSource = NeuronDescriptor.Unmounted(publisherId.Value, _defaultThreshold);
        return BuildRoutesForSource(unmountedSource, table.Neurons, table.AllSynapses);
    }

    public IReadOnlyList<ISynapse> ResolveVetoSynapses(
        INeuronRuntime neuronRuntime,
        NeuronId? publisherId,
        NeuronDescriptor subscriber)
    {
        var table = GetOrBuildMemoizedTable(neuronRuntime);
        var publisherDesc = publisherId is { } id
            ? (neuronRuntime.TryGetDescriptor(id, out var mounted) ? mounted : NeuronDescriptor.Unmounted(id, _defaultThreshold))
            : (NeuronDescriptor?)null;

        var vetoes = new List<ISynapse>();
        foreach (var synapse in table.AllSynapses)
        {
            if (synapse is not VetoSynapse) { continue; }
            var sourceMatches = publisherDesc is { } pub
                ? synapse.Source.IsSatisfiedBy(pub)
                : synapse.Source.MatchesExternalStimulus;
            if (sourceMatches && synapse.Target.IsSatisfiedBy(subscriber))
            {
                vetoes.Add(synapse);
            }
        }

        return vetoes;
    }

    private MemoizedRoutingTable GetOrBuildMemoizedTable(INeuronRuntime neuronRuntime)
    {
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        var neuronVer = neuronRuntime.TopologyVersion;
        var current = Volatile.Read(ref _memoizedTable);
        if (current is not null && current.NeuronVersion == neuronVer && current.SynapseVersion == Volatile.Read(ref _synapseVersion))
        {
            return current;
        }

        lock (_mutationGate)
        {
            neuronVer = neuronRuntime.TopologyVersion;
            if (_memoizedTable is not null && _memoizedTable.NeuronVersion == neuronVer && _memoizedTable.SynapseVersion == _synapseVersion)
            {
                return _memoizedTable;
            }

            var rebuilt = BuildTable(neuronRuntime.GetNeurons(), [.. _synapsesById.Values], neuronVer, _synapseVersion);
            Volatile.Write(ref _memoizedTable, rebuilt);
            return rebuilt;
        }
    }

    private static MemoizedRoutingTable BuildTable(
        IReadOnlyList<NeuronDescriptor> neurons,
        ISynapse[] synapses,
        long neuronVersion,
        long synapseVersion)
    {
        var byNeuron = new Dictionary<NeuronId, SynapseRoute[]>(neurons.Count);
        foreach (var source in neurons)
        {
            byNeuron[source.Id] = BuildRoutesForSource(source, neurons, synapses);
        }

        var external = new List<SynapseRoute>();
        foreach (var synapse in synapses)
        {
            if (!synapse.Source.MatchesExternalStimulus) { continue; }
            foreach (var target in neurons)
            {
                if (synapse.Target.IsSatisfiedBy(target)) { external.Add(new SynapseRoute(synapse, target)); }
            }
        }

        return new MemoizedRoutingTable(neuronVersion, synapseVersion, [.. neurons], synapses, byNeuron, [.. external]);
    }

    private static SynapseRoute[] BuildRoutesForSource(
        NeuronDescriptor source,
        IReadOnlyList<NeuronDescriptor> targets,
        ISynapse[] synapses)
    {
        var routes = new List<SynapseRoute>();
        foreach (var synapse in synapses)
        {
            if (!synapse.Source.IsSatisfiedBy(source)) { continue; }
            foreach (var target in targets)
            {
                if (target.Id != source.Id && synapse.Target.IsSatisfiedBy(target))
                {
                    routes.Add(new SynapseRoute(synapse, target));
                }
            }
        }

        return [.. routes];
    }

    private sealed record MemoizedRoutingTable(
        long NeuronVersion,
        long SynapseVersion,
        NeuronDescriptor[] Neurons,
        ISynapse[] AllSynapses,
        Dictionary<NeuronId, SynapseRoute[]> RoutesByNeuron,
        SynapseRoute[] ExternalRoutes);
}
