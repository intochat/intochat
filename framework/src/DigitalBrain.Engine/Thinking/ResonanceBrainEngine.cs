using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public readonly record struct CausalActivation(NeuronId NeuronId, int HopDepth, float Activation);

public sealed class ResonanceBrainEngine : IBrainEngine
{
    private readonly BrainOptions _options;
    private readonly Lock _gate = new();
    private readonly HashSet<NeuronId> _neurons = [];
    private readonly HashSet<NeuronId> _conceptNodes = [];
    private readonly Dictionary<NeuronId, float> _thresholds = [];
    private readonly Dictionary<SynapseId, ISynapse> _synapses = [];
    private readonly Dictionary<CauseId, CauseTrace> _traces = [];
    private readonly Queue<CauseId> _traceOrder = new();
    private CsrSynapseField _field = CsrSynapseField.Empty;
    private bool _dirty;

    public ResonanceBrainEngine(BrainOptions? options = null)
    {
        _options = options ?? new BrainOptions();
        _options.Validate();
    }

    public ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default)
    {
        lock (_gate)
        {
            _ = _neurons.Add(id);
            if (thresholdOverride is { } threshold) { _thresholds[id] = threshold; }
            _dirty = true;
        }

        return ValueTask.CompletedTask;
    }

    public void RegisterConceptNode(NeuronId id)
    {
        lock (_gate)
        {
            _ = _neurons.Add(id);
            _ = _conceptNodes.Add(id);
            _dirty = true;
        }
    }

    public ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var removed = _neurons.Remove(id);
            _ = _conceptNodes.Remove(id);
            _ = _thresholds.Remove(id);
            if (removed) { _dirty = true; }
            return ValueTask.FromResult(removed);
        }
    }

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        lock (_gate)
        {
            _synapses[synapse.Id] = synapse;
            _dirty = true;
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
    {
        lock (_gate)
        {
            var removed = _synapses.Remove(id);
            if (removed) { _dirty = true; }
            return ValueTask.FromResult(removed);
        }
    }

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
    {
        lock (_gate)
        {
            ISynapse[] snapshot = [.. _synapses.Values.OrderBy(static s => s.Id.Value, StringComparer.Ordinal)];
            return ValueTask.FromResult<IReadOnlyList<ISynapse>>(snapshot);
        }
    }

    public IReadOnlyList<CausalActivation> GetCausalChain(CauseId cause)
    {
        lock (_gate)
        {
            return _traces.TryGetValue(cause, out var trace) ? [.. trace.Activations] : [];
        }
    }

    public ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause,
        ReadOnlyMemory<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct = default)
    {
        if (impulses.IsEmpty) { return ValueTask.FromResult(ReadOnlyMemory<ActivatedTarget>.Empty); }

        lock (_gate)
        {
            var field = EnsureCompiled();
            if (field.Neurons.Length == 0) { return ValueTask.FromResult(ReadOnlyMemory<ActivatedTarget>.Empty); }

            var activated = ResonanceStepper.Evaluate(
                field,
                impulses.Span,
                hopDepth,
                maxFrontier,
                _options.Learning.HopDecay,
                _conceptNodes,
                GetThreshold,
                out var eligibility);
            RecordTrace(cause, hopDepth, activated, eligibility, field);
            return ValueTask.FromResult<ReadOnlyMemory<ActivatedTarget>>(activated);
        }
    }

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        lock (_gate)
        {
            if (!_traces.TryGetValue(cause, out var trace)) { return ValueTask.CompletedTask; }
            var rate = _options.Learning.Rate;
            var changed = false;
            foreach (var entry in trace.Eligibility)
            {
                if (!_synapses.TryGetValue(entry.Key, out var synapse)) { continue; }
                var updated = AdaptSynapse(synapse, outcome, entry.Value, rate);
                if (!ReferenceEquals(updated, synapse))
                {
                    _synapses[entry.Key] = updated;
                    changed = true;
                }
            }

            if (changed)
            {
                ResonanceStepper.EnforceRowExcitatoryBudget(_synapses, _options.Learning.RowExcitatoryBudget);
                _dirty = true;
            }
        }

        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;

    private CsrSynapseField EnsureCompiled()
    {
        if (!_dirty) { return _field; }
        _field = CsrSynapseField.Compile(_neurons, _synapses.Values);
        _dirty = false;
        return _field;
    }

    private void RecordTrace(
        CauseId cause,
        int hopDepth,
        ActivatedTarget[] activated,
        List<(SynapseId SynapseId, int TargetIdx, float Contribution)> eligibility,
        CsrSynapseField field)
    {
        if (activated.Length == 0) { return; }
        var trace = GetOrCreateTrace(cause);
        var activeSet = new HashSet<int>();
        for (var i = 0; i < activated.Length; i++)
        {
            var item = activated[i];
            trace.Activations.Add(new CausalActivation(item.NeuronId, hopDepth, item.Activation));
            if (field.NeuronIndex.TryGetValue(item.NeuronId, out var idx)) { _ = activeSet.Add(idx); }
        }

        for (var i = 0; i < eligibility.Count; i++)
        {
            var (synapseId, targetIdx, contribution) = eligibility[i];
            if (!activeSet.Contains(targetIdx)) { continue; }
            trace.Eligibility[synapseId] = trace.Eligibility.GetValueOrDefault(synapseId) + contribution;
        }
    }

    private CauseTrace GetOrCreateTrace(CauseId cause)
    {
        if (_traces.TryGetValue(cause, out var existing)) { return existing; }
        var created = new CauseTrace();
        _traces[cause] = created;
        _traceOrder.Enqueue(cause);
        while (_traceOrder.Count > _options.Learning.MaxRetainedCauses)
        {
            _ = _traces.Remove(_traceOrder.Dequeue());
        }

        return created;
    }

    private float GetThreshold(NeuronId id)
        => _thresholds.TryGetValue(id, out var threshold) ? threshold : _options.GetThreshold(id);

    private static ISynapse AdaptSynapse(ISynapse synapse, Outcome outcome, float contribution, float rate)
        => synapse switch
        {
            WeightedSynapse weighted => weighted.Adapt(outcome, contribution, rate),
            IResonanceSynapse resonance => resonance.Adapt(outcome, contribution, rate),
            _ => synapse
        };

    private sealed class CauseTrace
    {
        public Dictionary<SynapseId, float> Eligibility { get; } = [];
        public List<CausalActivation> Activations { get; } = [];
    }
}
