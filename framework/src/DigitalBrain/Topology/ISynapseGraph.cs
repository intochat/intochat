using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Configuration;
using DigitalBrain.Neurons;
using DigitalBrain.Synapses;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Topology;

public interface ISynapseGraph
{
    void Connect(ISynapse synapse);

    bool Disconnect(SynapseId synapseId);

    bool TryGet(SynapseId synapseId, [NotNullWhen(true)] out ISynapse? synapse);

    IReadOnlyList<SynapseSnapshot> ExportSnapshots();

    void NotifyWeightsModified();

    CompiledAdjacencySnapshot GetCompiledSnapshot(INeuronRuntime neuronRuntime);
}

public sealed class InMemorySynapseGraph : ISynapseGraph
{
    private readonly Lock _mutationGate = new();
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];
    private readonly ActivationThreshold _defaultThreshold;
    private readonly float _maxExcitatoryRowBudget;
    private long _synapseVersion;
    private CompiledAdjacencySnapshot? _compiledSnapshot;

    public InMemorySynapseGraph(IOptions<BrainOptions>? options = null)
    {
        var validated = BrainDomainOptionsValidator.FreezeOrThrow(options?.Value ?? new BrainOptions());
        _defaultThreshold = validated.DefaultActivationThreshold;
        _maxExcitatoryRowBudget = validated.MaxExcitatoryRowBudget;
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
            _compiledSnapshot = null;
        }
    }

    public bool Disconnect(SynapseId synapseId)
    {
        lock (_mutationGate)
        {
            if (!_synapsesById.Remove(synapseId)) { return false; }
            _synapseVersion++;
            _compiledSnapshot = null;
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
        lock (_mutationGate)
        {
            copy = [.. _synapsesById.Values];
        }

        return [.. copy.Where(static s => s.CanSnapshot).Select(static s => s.ToSnapshot())];
    }

    public void NotifyWeightsModified()
    {
        lock (_mutationGate)
        {
            _synapseVersion++;
            _compiledSnapshot = null;
        }
    }

    public CompiledAdjacencySnapshot GetCompiledSnapshot(INeuronRuntime neuronRuntime)
    {
        ArgumentNullException.ThrowIfNull(neuronRuntime);
        var currentNeuronVersion = neuronRuntime.TopologyVersion;
        var current = Volatile.Read(ref _compiledSnapshot);
        if (current is not null
            && current.NeuronVersion == currentNeuronVersion
            && current.SynapseVersion == Volatile.Read(ref _synapseVersion))
        {
            return current;
        }

        lock (_mutationGate)
        {
            currentNeuronVersion = neuronRuntime.TopologyVersion;
            if (_compiledSnapshot is not null
                && _compiledSnapshot.NeuronVersion == currentNeuronVersion
                && _compiledSnapshot.SynapseVersion == _synapseVersion)
            {
                return _compiledSnapshot;
            }

            var rebuilt = BuildSnapshot(
                neuronRuntime.GetNeurons(),
                currentNeuronVersion,
                [.. _synapsesById.Values],
                _synapseVersion,
                _defaultThreshold,
                _maxExcitatoryRowBudget);
            Volatile.Write(ref _compiledSnapshot, rebuilt);
            return rebuilt;
        }
    }

    internal static void CompileRow(
        int sourceIndex,
        IReadOnlyList<NeuronDescriptor> neurons,
        IReadOnlyList<ISynapse> rowSynapses,
        float maxExcitatoryRowBudget,
        List<CompiledAdjacencyEdge> destination)
    {
        var positiveSum = 0f;
        var pairs = new List<(int TargetIndex, ISynapse Synapse)>();
        foreach (var synapse in rowSynapses)
        {
            for (var dst = 0; dst < neurons.Count; dst++)
            {
                if (dst == sourceIndex || !synapse.Target.IsSatisfiedBy(neurons[dst])) { continue; }
                pairs.Add((dst, synapse));
                if (synapse.IsExcitatory)
                {
                    var w = synapse.Weight.EffectiveWeight;
                    if (w > 0f) { positiveSum += w; }
                }
            }
        }

        var scale = positiveSum > maxExcitatoryRowBudget ? maxExcitatoryRowBudget / positiveSum : 1f;
        foreach (var (dst, synapse) in pairs)
        {
            destination.Add(new CompiledAdjacencyEdge(dst, synapse, synapse.IsExcitatory ? scale : 1f));
        }
    }

    private static CompiledAdjacencySnapshot BuildSnapshot(
        IReadOnlyList<NeuronDescriptor> neuronList,
        long neuronVersion,
        ISynapse[] synapses,
        long synapseVersion,
        ActivationThreshold defaultThreshold,
        float maxExcitatoryRowBudget)
    {
        NeuronDescriptor[] neurons = [.. neuronList];
        var indices = new Dictionary<NeuronId, int>(neurons.Length);
        var buckets = new List<ISynapse>[neurons.Length];
        for (var i = 0; i < neurons.Length; i++)
        {
            indices[neurons[i].Id] = i;
            buckets[i] = [];
        }

        var externalBucket = new List<ISynapse>();
        foreach (var synapse in synapses)
        {
            if (synapse.Source.MatchesExternalStimulus) { externalBucket.Add(synapse); }
            for (var src = 0; src < neurons.Length; src++)
            {
                if (synapse.Source.IsSatisfiedBy(neurons[src])) { buckets[src].Add(synapse); }
            }
        }

        var offsets = new int[neurons.Length + 1];
        var outgoing = new List<CompiledAdjacencyEdge>();
        for (var src = 0; src < neurons.Length; src++)
        {
            offsets[src] = outgoing.Count;
            CompileRow(src, neurons, buckets[src], maxExcitatoryRowBudget, outgoing);
        }

        offsets[neurons.Length] = outgoing.Count;
        var externalEdges = new List<CompiledAdjacencyEdge>();
        CompileRow(sourceIndex: -1, neurons, externalBucket, maxExcitatoryRowBudget, externalEdges);

        return new CompiledAdjacencySnapshot(
            neuronVersion, synapseVersion, neurons, indices, synapses,
            offsets, [.. outgoing], [.. externalEdges], defaultThreshold, maxExcitatoryRowBudget);
    }
}
