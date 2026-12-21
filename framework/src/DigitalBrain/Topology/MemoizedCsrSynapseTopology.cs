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
    private readonly Dictionary<string, ISynapse> _synapsesById = new(StringComparer.Ordinal);

    private int[] _memoizedRowOffsets = [0];
    private CompiledAdjacencyEdge[] _memoizedOutgoingEdges = [];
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

    public void UpsertSynapse(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        if (_synapsesById.TryGetValue(synapse.Id, out var existing) && !synapse.Ring.CanOverwrite(existing.Ring))
        {
            throw new InvalidOperationException(
                $"AuthorityRing violation: ring '{synapse.Ring}' cannot overwrite synapse '{existing.Id}' owned by ring '{existing.Ring}'.");
        }

        _synapsesById[synapse.Id] = synapse;
        InvalidateMemoizedAdjacency();
    }

    public int RemoveKnowledgePack(string knowledgePackId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(knowledgePackId);
        var matchingIds = _synapsesById.Values
            .Where(s => string.Equals(s.KnowledgePackId, knowledgePackId, StringComparison.Ordinal))
            .Select(static s => s.Id)
            .ToArray();

        foreach (var id in matchingIds) { _ = _synapsesById.Remove(id); }
        if (matchingIds.Length > 0) { InvalidateMemoizedAdjacency(); }
        return matchingIds.Length;
    }

    public void InvalidateMemoizedAdjacency() => _isMemoizedAdjacencyValid = false;

    public bool TryGetNeuronIndex(NeuronId id, out int index) => _neuronIndices.TryGetValue(id, out index);

    public bool TryGetSynapse(string synapseId, out ISynapse? synapse) => _synapsesById.TryGetValue(synapseId, out synapse);

    public ReadOnlySpan<CompiledAdjacencyEdge> GetOrCompileMemoizedOutgoingEdges(NeuronId publisherId)
    {
        if (_neuronIndices.TryGetValue(publisherId, out var sourceIndex))
        {
            return GetOrCompileMemoizedOutgoingEdges(sourceIndex);
        }

        return CompileAdHocEdgesForExternalPublisher(publisherId);
    }

    public ReadOnlySpan<CompiledAdjacencyEdge> GetOrCompileMemoizedOutgoingEdges(int sourceNeuronIndex)
    {
        EnsureMemoizedAdjacencyCompiled();
        if ((uint)sourceNeuronIndex >= (uint)_registeredNeurons.Count)
        {
            return [];
        }

        var rowStart = _memoizedRowOffsets[sourceNeuronIndex];
        var rowLength = _memoizedRowOffsets[sourceNeuronIndex + 1] - rowStart;
        return _memoizedOutgoingEdges.AsSpan(rowStart, rowLength);
    }

    private ReadOnlySpan<CompiledAdjacencyEdge> CompileAdHocEdgesForExternalPublisher(NeuronId externalPublisherId)
    {
        var stub = new ExternalPublisherNeuronProxy(externalPublisherId);
        var matching = _synapsesById.Values.Where(s => s.Source.IsSatisfiedBy(stub)).ToList();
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

        foreach (var synapse in _synapsesById.Values)
        {
            MatchSources(synapse, outgoingBuckets);
        }

        CompileCsrTables(outgoingBuckets);
        _isMemoizedAdjacencyValid = true;
    }

    private void MatchSources(ISynapse synapse, List<ISynapse>[] outgoingBuckets)
    {
        for (var src = 0; src < _registeredNeurons.Count; src++)
        {
            if (synapse.Source.IsSatisfiedBy(_registeredNeurons[src]))
            {
                outgoingBuckets[src].Add(synapse);
            }
        }
    }

    private void CompileCsrTables(List<ISynapse>[] outgoingBuckets)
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

    private sealed class ExternalPublisherNeuronProxy(NeuronId id) : INeuron
    {
        public NeuronId Id { get; } = id;
        public IReadOnlyList<CapabilityId> Capabilities => [];

        public async IAsyncEnumerable<Signal> ReactAsync(
            SignalEnvelope stimulus,
            INeuronTurnContext context,
            [EnumeratorCancellation] CancellationToken ct = default)
        {
            await Task.CompletedTask;
            yield break;
        }
    }
}
