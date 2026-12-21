using DigitalBrain.Dgi;

namespace DigitalBrain.Engine;

public readonly record struct CsrCompiledEdge(
    int SourceIndex,
    int TargetIndex,
    IDgiSynapse Synapse,
    float NormalizedRowScale);

public sealed class CsrSynapseField
{
    public const float MaxExcitatoryRowBudget = 4.0f;

    private readonly List<IDgiNeuron> _neurons = [];
    private readonly Dictionary<NeuronId, int> _neuronIndices = [];
    private readonly Dictionary<string, IDgiSynapse> _synapses = new(StringComparer.Ordinal);

    private int[] _rowOffsets = [0];
    private CsrCompiledEdge[] _edges = [];
    private bool _dirty = true;

    public IReadOnlyList<IDgiNeuron> Neurons => _neurons;

    public IReadOnlyCollection<IDgiSynapse> Synapses => _synapses.Values;

    public void UpsertNeuron(IDgiNeuron neuron)
    {
        ArgumentNullException.ThrowIfNull(neuron);
        if (_neuronIndices.TryGetValue(neuron.Id, out var existing))
        {
            _neurons[existing] = neuron;
        }
        else
        {
            _neuronIndices[neuron.Id] = _neurons.Count;
            _neurons.Add(neuron);
        }

        _dirty = true;
    }

    public bool RemoveNeuron(NeuronId id)
    {
        if (!_neuronIndices.ContainsKey(id)) { return false; }
        _neurons.RemoveAll(n => n.Id == id);
        _neuronIndices.Clear();
        for (var i = 0; i < _neurons.Count; i++) { _neuronIndices[_neurons[i].Id] = i; }
        _dirty = true;
        return true;
    }

    public void UpsertSynapse(IDgiSynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        EnforceRingMonotonicity(synapse);
        _synapses[synapse.Id] = synapse;
        _dirty = true;
    }

    public int RemovePack(string packId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        var ids = _synapses.Values
            .Where(s => string.Equals(s.PackId, packId, StringComparison.Ordinal))
            .Select(s => s.Id)
            .ToArray();
        foreach (var id in ids) { _ = _synapses.Remove(id); }
        if (ids.Length > 0) { _dirty = true; }
        return ids.Length;
    }

    public bool TryGetNeuronIndex(NeuronId id, out int index) => _neuronIndices.TryGetValue(id, out index);

    public bool TryGetSynapse(string synapseId, out IDgiSynapse? synapse) => _synapses.TryGetValue(synapseId, out synapse);

    public ReadOnlySpan<CsrCompiledEdge> OutgoingEdges(int sourceNeuronIndex, Signal? activeSignal = null)
    {
        EnsureCompiled();
        if ((uint)sourceNeuronIndex >= (uint)_neurons.Count) { return ReadOnlySpan<CsrCompiledEdge>.Empty; }
        var start = _rowOffsets[sourceNeuronIndex];
        var len = _rowOffsets[sourceNeuronIndex + 1] - start;
        return _edges.AsSpan(start, len);
    }

    public void MarkDirty() => _dirty = true;

    private void EnforceRingMonotonicity(IDgiSynapse candidate)
    {
        if (_synapses.TryGetValue(candidate.Id, out var existing) && candidate.Ring > existing.Ring)
        {
            throw new InvalidOperationException(
                $"AuthorityRing violation: ring '{candidate.Ring}' cannot overwrite higher-authority synapse '{existing.Id}' in ring '{existing.Ring}'.");
        }
    }

    private void EnsureCompiled()
    {
        if (!_dirty) { return; }
        var count = _neurons.Count;
        var rowBuckets = new List<IDgiSynapse>[count];
        for (var i = 0; i < count; i++) { rowBuckets[i] = []; }

        foreach (var syn in _synapses.Values)
        {
            BindMatchingEndpoints(syn, rowBuckets);
        }

        BuildCsrArrays(rowBuckets);
        _dirty = false;
    }

    private void BindMatchingEndpoints(IDgiSynapse syn, List<IDgiSynapse>[] rowBuckets)
    {
        for (var src = 0; src < _neurons.Count; src++)
        {
            if (!syn.From.Matches(_neurons[src])) { continue; }
            rowBuckets[src].Add(syn);
        }
    }

    private void BuildCsrArrays(List<IDgiSynapse>[] rowBuckets)
    {
        var offsets = new int[_neurons.Count + 1];
        var compiled = new List<CsrCompiledEdge>();
        for (var src = 0; src < _neurons.Count; src++)
        {
            offsets[src] = compiled.Count;
            AppendRowEdges(src, rowBuckets[src], compiled);
        }

        offsets[_neurons.Count] = compiled.Count;
        _rowOffsets = offsets;
        _edges = [.. compiled];
    }

    private void AppendRowEdges(int src, List<IDgiSynapse> rowSynapses, List<CsrCompiledEdge> compiled)
    {
        var posSum = 0f;
        var pairs = new List<(int Target, IDgiSynapse Synapse)>();
        foreach (var syn in rowSynapses)
        {
            for (var dst = 0; dst < _neurons.Count; dst++)
            {
                if (dst == src || !syn.To.Matches(_neurons[dst])) { continue; }
                pairs.Add((dst, syn));
                if (syn.Polarity == SynapsePolarity.Excitatory && syn.EffectiveWeight > 0f)
                {
                    posSum += syn.EffectiveWeight;
                }
            }
        }

        var scale = posSum > MaxExcitatoryRowBudget ? MaxExcitatoryRowBudget / posSum : 1f;
        foreach (var (dst, syn) in pairs)
        {
            var edgeScale = syn.Polarity == SynapsePolarity.Excitatory ? scale : 1f;
            compiled.Add(new CsrCompiledEdge(src, dst, syn, edgeScale));
        }
    }
}
