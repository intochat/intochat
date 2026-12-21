using System.Runtime.CompilerServices;

namespace DigitalBrain.Topology;

public readonly record struct CompiledAdjacencyEdge(
    int SourceNeuronIndex,
    int TargetNeuronIndex,
    ISynapse Synapse,
    float ExcitatoryRowNormalizationScale);

public sealed class MemoizedCsrSynapseTopology
{
    public const float MaxExcitatoryRowBudget = 4.0f;

    private readonly List<INeuron> _registeredNeurons = [];
    private readonly Dictionary<NeuronId, int> _neuronIndices = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapsesById = [];

    private int[] _memoizedRowOffsets = [0];
    private CompiledAdjacencyEdge[] _memoizedOutgoingEdges = [];
    private CompiledAdjacencyEdge[] _memoizedExternalStimulusEdges = [];
    private bool _isMemoizedAdjacencyValid;

    public IReadOnlyList<INeuron> Neurons => _registeredNeurons;

    public IReadOnlyCollection<ISynapse> Synapses => _synapsesById.Values;

    public bool IsMemoizedAdjacencyValid => _isMemoizedAdjacencyValid;

    public void RegisterOrReplaceNeuron(INeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (_neuronIndices.TryGetValue(neuron.Id, out var index))
        {
            _registeredNeurons[index] = neuron;
        }
        else
        {
            _neuronIndices[neuron.Id] = _registeredNeurons.Count;
            _registeredNeurons.Add(neuron);
        }

        InvalidateMemoizedAdjacency();
    }

    public bool UnregisterNeuron(NeuronId id)
    {
        if (!_neuronIndices.ContainsKey(id)) { return false; }
        _ = _registeredNeurons.RemoveAll(neuron => neuron.Id == id);
        _neuronIndices.Clear();
        for (var i = 0; i < _registeredNeurons.Count; i++)
        {
            _neuronIndices[_registeredNeurons[i].Id] = i;
        }

        InvalidateMemoizedAdjacency();
        return true;
    }

    public void AddSynapse(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        if (_synapsesById.ContainsKey(synapse.Id))
        {
            throw new InvalidOperationException(
                $"Synapse '{synapse.Id}' is already connected. Disconnect it explicitly before replacing.");
        }

        _synapsesById.Add(synapse.Id, synapse);
        InvalidateMemoizedAdjacency();
    }

    public bool RemoveSynapse(SynapseId synapseId)
    {
        var removed = _synapsesById.Remove(synapseId);
        if (removed) { InvalidateMemoizedAdjacency(); }
        return removed;
    }

    public void InvalidateMemoizedAdjacency() => _isMemoizedAdjacencyValid = false;

    public bool TryGetNeuronIndex(NeuronId id, out int index) => _neuronIndices.TryGetValue(id, out index);

    public bool TryGetSynapse(SynapseId synapseId, out ISynapse? synapse) => _synapsesById.TryGetValue(synapseId, out synapse);

    public ReadOnlySpan<CompiledAdjacencyEdge> GetOrCompileMemoizedOutgoingEdges(NeuronId? publisherId)
    {
        EnsureMemoizedAdjacencyCompiled();
        if (publisherId is null)
        {
            return _memoizedExternalStimulusEdges;
        }

        return _neuronIndices.TryGetValue(publisherId.Value, out var sourceIndex)
            ? GetMemoizedRowSlice(sourceIndex)
            : CompileAdHocEdgesForUnmountedPublisher(publisherId.Value);
    }

    private ReadOnlySpan<CompiledAdjacencyEdge> GetMemoizedRowSlice(int sourceNeuronIndex)
    {
        var rowStart = _memoizedRowOffsets[sourceNeuronIndex];
        var rowLength = _memoizedRowOffsets[sourceNeuronIndex + 1] - rowStart;
        return _memoizedOutgoingEdges.AsSpan(rowStart, rowLength);
    }

    private ReadOnlySpan<CompiledAdjacencyEdge> CompileAdHocEdgesForUnmountedPublisher(NeuronId publisherId)
    {
        var proxy = new UnmountedPublisherProxy(publisherId);
        var matching = _synapsesById.Values.Where(s => s.Source.IsSatisfiedBy(proxy)).ToList();
        var destination = new List<CompiledAdjacencyEdge>();
        CompileSingleRow(sourceIndex: -1, matching, destination);
        CompiledAdjacencyEdge[] edges = [.. destination];
        return edges;
    }

    private void EnsureMemoizedAdjacencyCompiled()
    {
        if (_isMemoizedAdjacencyValid) { return; }

        var neuronCount = _registeredNeurons.Count;
        var outgoingBuckets = new List<ISynapse>[neuronCount];
        for (var i = 0; i < neuronCount; i++) { outgoingBuckets[i] = []; }
        var externalBucket = new List<ISynapse>();

        foreach (var synapse in _synapsesById.Values)
        {
            if (synapse.Source.MatchesExternalStimulus)
            {
                externalBucket.Add(synapse);
            }

            for (var src = 0; src < neuronCount; src++)
            {
                if (synapse.Source.IsSatisfiedBy(_registeredNeurons[src]))
                {
                    outgoingBuckets[src].Add(synapse);
                }
            }
        }

        CompileCsrTables(outgoingBuckets, externalBucket);
        _isMemoizedAdjacencyValid = true;
    }

    private void CompileCsrTables(List<ISynapse>[] outgoingBuckets, List<ISynapse> externalBucket)
    {
        var offsets = new int[_registeredNeurons.Count + 1];
        var edges = new List<CompiledAdjacencyEdge>();
        for (var src = 0; src < _registeredNeurons.Count; src++)
        {
            offsets[src] = edges.Count;
            CompileSingleRow(src, outgoingBuckets[src], edges);
        }

        offsets[_registeredNeurons.Count] = edges.Count;
        _memoizedRowOffsets = offsets;
        _memoizedOutgoingEdges = [.. edges];

        var externalEdges = new List<CompiledAdjacencyEdge>();
        CompileSingleRow(sourceIndex: -1, externalBucket, externalEdges);
        _memoizedExternalStimulusEdges = [.. externalEdges];
    }

    private void CompileSingleRow(int sourceIndex, List<ISynapse> rowSynapses, List<CompiledAdjacencyEdge> destination)
    {
        var positiveBudgetSum = 0f;
        var matchedPairs = new List<(int TargetIndex, ISynapse Synapse)>();
        foreach (var synapse in rowSynapses)
        {
            for (var dst = 0; dst < _registeredNeurons.Count; dst++)
            {
                if (dst == sourceIndex || !synapse.Target.IsSatisfiedBy(_registeredNeurons[dst])) { continue; }
                matchedPairs.Add((dst, synapse));
                if (synapse.IsExcitatory && synapse.Weight.EffectiveWeight > 0f)
                {
                    positiveBudgetSum += synapse.Weight.EffectiveWeight;
                }
            }
        }

        var excitatoryScale = positiveBudgetSum > MaxExcitatoryRowBudget
            ? MaxExcitatoryRowBudget / positiveBudgetSum
            : 1f;

        foreach (var (dst, synapse) in matchedPairs)
        {
            var scale = synapse.IsExcitatory ? excitatoryScale : 1f;
            destination.Add(new CompiledAdjacencyEdge(sourceIndex, dst, synapse, scale));
        }
    }

    private sealed class UnmountedPublisherProxy(NeuronId id) : INeuron
    {
        public NeuronId Id { get; } = id;

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
