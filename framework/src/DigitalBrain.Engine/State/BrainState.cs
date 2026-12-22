using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.State;

public sealed class BrainState
{
    private readonly Lock _gate = new();
    private readonly BrainOptions _options;
    private readonly Dictionary<NeuronId, float?> _neurons = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapses = [];
    private readonly CausalMemory _causalMemory;
    private CsrSynapseField? _field;
    private bool _csrDirty = true;

    public BrainState(BrainId brainId, BrainOptions? options = null)
    {
        if (brainId.IsEmpty) { throw new ArgumentException("BrainId cannot be empty.", nameof(brainId)); }
        BrainId = brainId;
        _options = options ?? new BrainOptions();
        _options.Validate();
        _causalMemory = new CausalMemory(_options.Learning.MaxRetainedCauses);
    }

    public BrainId BrainId { get; }

    public void RegisterNeuron(NeuronId id, float? thresholdOverride = null)
    {
        if (id.IsEmpty || id.Brain != BrainId) { throw new ArgumentException($"Neuron '{id}' does not belong to brain '{BrainId}'.", nameof(id)); }
        if (thresholdOverride is { } t && (!float.IsFinite(t) || t < 0f || t > 1f)) { throw new ArgumentOutOfRangeException(nameof(thresholdOverride)); }
        lock (_gate)
        {
            _neurons[id] = thresholdOverride;
            _csrDirty = true;
        }
    }

    public bool UnregisterNeuron(NeuronId id)
    {
        lock (_gate)
        {
            var removed = _neurons.Remove(id);
            if (removed) { _csrDirty = true; }
            return removed;
        }
    }

    public void UpsertSynapse(ISynapse synapse)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_gate)
        {
            _synapses[synapse.Id] = synapse;
            _csrDirty = true;
        }
    }

    public bool RemoveSynapse(SynapseId id)
    {
        lock (_gate)
        {
            var removed = _synapses.Remove(id);
            if (removed) { _csrDirty = true; }
            return removed;
        }
    }

    public bool TryGetSynapse(SynapseId id, out ISynapse? synapse)
    {
        lock (_gate) { return _synapses.TryGetValue(id, out synapse); }
    }

    public IReadOnlyList<ISynapse> GetSynapses()
    {
        lock (_gate)
        {
            return [.. _synapses.Values.OrderBy(static s => s.Id.Value, StringComparer.Ordinal)];
        }
    }

    public IReadOnlyList<NeuronId> GetNeurons()
    {
        lock (_gate)
        {
            var list = _neurons.Keys.ToList();
            list.Sort(static (a, b) =>
            {
                var cmp = StringComparer.Ordinal.Compare(a.Type, b.Type);
                return cmp != 0 ? cmp : StringComparer.Ordinal.Compare(a.Key, b.Key);
            });
            return list;
        }
    }

    public float? GetThresholdOverride(NeuronId id)
    {
        lock (_gate) { return _neurons.TryGetValue(id, out var ov) ? ov : null; }
    }

    public void PatchWeightedSynapse(WeightedSynapse updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        lock (_gate)
        {
            _synapses[updated.Id] = updated;
            if (!_csrDirty && _field is not null)
            {
                _field.PatchWeight(updated.Id, updated.EffectiveWeight);
            }
        }
    }

    public CsrSynapseField GetCompiledField()
    {
        lock (_gate)
        {
            if (!_csrDirty && _field is not null) { return _field; }
            _field = CsrSynapseField.Compile(BrainId, _neurons.Keys, ResolveThresholdUnsafe, _synapses.Values);
            _csrDirty = false;
            return _field;
        }
    }

    public void RecordStep(
        CauseId cause,
        int hopDepth,
        float hopScale,
        ReadOnlySpan<ActivatedTarget> targets,
        ReadOnlySpan<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility,
        CsrSynapseField field)
    {
        lock (_gate)
        {
            var trace = _causalMemory.GetOrCreateTrace(cause);
            if (hopDepth == 0) { trace.Reset(); }
            for (var i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (!field.TryGetIndex(target.NeuronId, out var targetIndex)) { continue; }
                trace.RecordScheduled(hopDepth, target, targetIndex, hopScale, eligibility);
            }
        }
    }

    public void RecordNeuronExecution(
        CauseId cause,
        int hopDepth,
        NeuronId neuronId,
        ReadOnlySpan<Signal> incoming,
        IReadOnlyList<Signal> emitted)
    {
        lock (_gate)
        {
            _causalMemory.RecordNeuronExecution(cause, hopDepth, neuronId, incoming, emitted);
        }
    }

    public bool TryGetTrace(CauseId cause, out CauseTrace? trace)
    {
        lock (_gate) { return _causalMemory.TryGetTrace(cause, out trace); }
    }

    public bool HasObservedAcceptance(NeuronId target, string signalType)
    {
        lock (_gate)
        {
            if (_causalMemory.HasObservedAcceptance(target, signalType)) { return true; }
            foreach (var synapse in _synapses.Values)
            {
                if (synapse is WeightedSynapse w
                    && w.Target.Matches(target)
                    && string.Equals(w.SignalType, signalType, StringComparison.Ordinal))
                {
                    return true;
                }
            }

            return false;
        }
    }

    private float ResolveThresholdUnsafe(NeuronId id)
        => _neurons.TryGetValue(id, out var ov) && ov.HasValue ? ov.Value : _options.GetThreshold(id);
}
