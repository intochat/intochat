namespace DigitalBrain.Engine;

internal readonly record struct ActiveImpulse(Impulse<Signal> Impulse, float Activation);

internal readonly record struct ActivatedTarget(NeuronId NeuronId, float Activation, ReadOnlyMemory<Signal> Signals);

internal readonly record struct CausalHopActivation(
    NeuronId NeuronId,
    int HopDepth,
    float Activation,
    IReadOnlySet<string> IncomingSignalTypes,
    IReadOnlySet<string> EmittedSignalTypes);

internal sealed class CauseTrace
{
    private readonly List<HashSet<string>> _emittedSets = [];

    public Dictionary<SynapseId, float> Eligibility { get; } = [];
    public List<CausalHopActivation> Activations { get; } = [];
    public List<(IBrain Region, CauseId ChildCause)> SubBrainCauses { get; } = [];

    public void Reset()
    {
        Eligibility.Clear();
        Activations.Clear();
        _emittedSets.Clear();
        SubBrainCauses.Clear();
    }

    public void RecordScheduled(
        int hopDepth,
        ActivatedTarget target,
        int targetIndex,
        float hopScale,
        ReadOnlySpan<(SynapseId SynapseId, int TargetIdx, float PreDrive)> eligibility,
        bool trackShortcuts)
    {
        for (var i = 0; i < eligibility.Length; i++)
        {
            var entry = eligibility[i];
            if (entry.TargetIdx != targetIndex) { continue; }
            var delta = entry.PreDrive * target.Activation * hopScale;
            Eligibility[entry.SynapseId] = Eligibility.GetValueOrDefault(entry.SynapseId) + delta;
        }

        if (!trackShortcuts) { return; }

        var incoming = new HashSet<string>(StringComparer.Ordinal);
        var span = target.Signals.Span;
        for (var i = 0; i < span.Length; i++) { _ = incoming.Add(SignalName.Of(span[i])); }

        var emitted = new HashSet<string>(StringComparer.Ordinal);
        _emittedSets.Add(emitted);
        Activations.Add(new CausalHopActivation(target.NeuronId, hopDepth, target.Activation, incoming, emitted));
    }

    public void RecordEmitted(int hopDepth, NeuronId neuronId, IReadOnlyList<Signal> emitted)
    {
        for (var i = Activations.Count - 1; i >= 0; i--)
        {
            var act = Activations[i];
            if (act.HopDepth != hopDepth || act.NeuronId != neuronId) { continue; }
            var set = _emittedSets[i];
            for (var s = 0; s < emitted.Count; s++) { _ = set.Add(SignalName.Of(emitted[s])); }
            return;
        }
    }

    public void RecordSubBrainCause(IBrain region, CauseId childCause)
        => SubBrainCauses.Add((region, childCause));
}

internal sealed class CausalMemory
{
    private readonly int _maxRetainedCauses;
    private readonly bool _enableCausalShortcuts;
    private readonly Dictionary<CauseId, CauseTrace> _traces = [];
    private readonly Queue<CauseId> _order = new();
    private readonly Dictionary<NeuronId, HashSet<string>> _acceptedSignalTypes = [];

    public CausalMemory(int maxRetainedCauses, bool enableCausalShortcuts)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(maxRetainedCauses);
        _maxRetainedCauses = maxRetainedCauses;
        _enableCausalShortcuts = enableCausalShortcuts;
    }

    public CauseTrace GetOrCreateTrace(CauseId cause)
    {
        if (_traces.TryGetValue(cause, out var existing)) { return existing; }
        while (_traces.Count >= _maxRetainedCauses && _order.TryDequeue(out var oldest))
        {
            _ = _traces.Remove(oldest);
        }

        var created = new CauseTrace();
        _traces[cause] = created;
        _order.Enqueue(cause);
        return created;
    }

    public bool TryGetTrace(CauseId cause, out CauseTrace? trace)
        => _traces.TryGetValue(cause, out trace);

    public void RecordNeuronExecution(
        CauseId cause,
        int hopDepth,
        NeuronId neuronId,
        ReadOnlySpan<Signal> incoming,
        IReadOnlyList<Signal> emitted)
    {
        if (!_enableCausalShortcuts) { return; }
        if (_traces.TryGetValue(cause, out var trace))
        {
            trace.RecordEmitted(hopDepth, neuronId, emitted);
        }

        if (emitted.Count == 0) { return; }
        if (!_acceptedSignalTypes.TryGetValue(neuronId, out var accepted))
        {
            accepted = new HashSet<string>(StringComparer.Ordinal);
            _acceptedSignalTypes[neuronId] = accepted;
        }

        for (var i = 0; i < incoming.Length; i++) { _ = accepted.Add(SignalName.Of(incoming[i])); }
    }

    public bool HasObservedAcceptance(NeuronId target, string signalType)
        => _acceptedSignalTypes.TryGetValue(target, out var set) && set.Contains(signalType);
}
