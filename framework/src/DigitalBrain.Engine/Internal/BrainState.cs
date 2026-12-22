namespace DigitalBrain.Engine;

internal sealed class BrainState
{
    private readonly Lock _gate = new();
    private readonly BrainOptions _options;
    private readonly Dictionary<NeuronId, float?> _neurons = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapses = [];
    private readonly Dictionary<(NeuronTarget Target, string SignalType), int> _wiredAccepted = [];
    private readonly CausalMemory _causalMemory;
    private CsrSynapseField? _field;
    private bool _csrDirty = true;

    public BrainState(BrainId brainId, BrainOptions? options = null)
    {
        if (brainId.IsEmpty) { throw new ArgumentException("BrainId cannot be empty.", nameof(brainId)); }
        BrainId = brainId;
        _options = options ?? new BrainOptions();
        _options.Validate();
        _causalMemory = new CausalMemory(_options.Learning.MaxRetainedCauses, _options.Learning.EnableCausalShortcuts);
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
            if (_synapses.TryGetValue(synapse.Id, out var existing)) { AdjustWiredAcceptedUnsafe(existing, -1); }
            _synapses[synapse.Id] = synapse;
            AdjustWiredAcceptedUnsafe(synapse, 1);
            _csrDirty = true;
        }
    }

    public bool RemoveSynapse(SynapseId id)
    {
        lock (_gate)
        {
            if (!_synapses.Remove(id, out var existing)) { return false; }
            AdjustWiredAcceptedUnsafe(existing, -1);
            _csrDirty = true;
            return true;
        }
    }

    public bool TryGetSynapse(SynapseId id, out ISynapse? synapse)
    {
        lock (_gate) { return _synapses.TryGetValue(id, out synapse); }
    }

    public IReadOnlyList<ISynapse> GetSynapses()
    {
        lock (_gate) { return [.. _synapses.Values.OrderBy(static s => s.Id.Value, StringComparer.Ordinal)]; }
    }

    public IReadOnlySet<NeuronId> GetMountedNeurons()
    {
        lock (_gate) { return new HashSet<NeuronId>(_neurons.Keys); }
    }

    public void PatchWeightedSynapse(WeightedSynapse updated)
    {
        ArgumentNullException.ThrowIfNull(updated);
        lock (_gate)
        {
            _synapses[updated.Id] = updated;
            if (!_csrDirty && _field is not null) { _field.PatchWeight(updated.Id, updated.EffectiveWeight); }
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
        ReadOnlySpan<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility,
        CsrSynapseField field)
    {
        lock (_gate)
        {
            var trace = _causalMemory.GetOrCreateTrace(cause);
            if (hopDepth == 0) { trace.Reset(); }
            var trackShortcuts = _options.Learning.EnableCausalShortcuts;
            for (var i = 0; i < targets.Length; i++)
            {
                var target = targets[i];
                if (!field.TryGetIndex(target.NeuronId, out var targetIndex)) { continue; }
                trace.RecordScheduled(hopDepth, target, targetIndex, hopScale, eligibility, trackShortcuts);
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
        lock (_gate) { _causalMemory.RecordNeuronExecution(cause, hopDepth, neuronId, incoming, emitted); }
    }

    public void RecordSubBrainCause(CauseId cause, IBrain region, CauseId childCause)
    {
        lock (_gate) { _causalMemory.GetOrCreateTrace(cause).RecordSubBrainCause(region, childCause); }
    }

    public IReadOnlyList<(IBrain Region, CauseId ChildCause)> GetSubBrainCauses(CauseId cause)
    {
        lock (_gate)
        {
            return _causalMemory.TryGetTrace(cause, out var trace) && trace is not null && trace.SubBrainCauses.Count > 0
                ? [.. trace.SubBrainCauses]
                : [];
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
            return _causalMemory.HasObservedAcceptance(target, signalType)
                || _wiredAccepted.ContainsKey((new NeuronTarget(target.Type, target.Key), signalType))
                || _wiredAccepted.ContainsKey((new NeuronTarget(target.Type, null), signalType))
                || _wiredAccepted.ContainsKey((NeuronTarget.All, signalType));
        }
    }

    private void AdjustWiredAcceptedUnsafe(ISynapse synapse, int delta)
    {
        if (synapse is not WeightedSynapse { SignalType: { } signalType } w) { return; }
        var key = (w.Target, signalType);
        var next = _wiredAccepted.GetValueOrDefault(key) + delta;
        if (next <= 0) { _ = _wiredAccepted.Remove(key); }
        else { _wiredAccepted[key] = next; }
    }

    private float ResolveThresholdUnsafe(NeuronId id)
        => _neurons.TryGetValue(id, out var ov) && ov.HasValue ? ov.Value : _options.GetThreshold(id);
}
