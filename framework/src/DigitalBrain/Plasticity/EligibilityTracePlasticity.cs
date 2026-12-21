using DigitalBrain.Configuration;
using DigitalBrain.Topology;

namespace DigitalBrain.Plasticity;

internal readonly record struct CausalEligibilityTraceEntry(
    SynapseId SynapseId,
    float PreSynapticActivation,
    float PostSynapticActivation,
    int PropagationHopDepth);

internal sealed class EligibilityTracePlasticity
{
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<string, List<CausalEligibilityTraceEntry>> _traces = new(StringComparer.Ordinal);
    private readonly float _learningRate;
    private readonly float _hopDecayFactor;
    private readonly int _maxRetainedTraces;

    public EligibilityTracePlasticity(BrainConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.EnsureValid();
        _learningRate = config.LearningRate;
        _hopDecayFactor = config.HopDecay;
        _maxRetainedTraces = config.MaxRetainedTraces;
    }

    public void RecordCausalTraversal(
        string traceId,
        SynapseId synapseId,
        float preSynapticActivation,
        float postSynapticActivation,
        int propagationHopDepth)
    {
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrEmpty(synapseId.Value) || postSynapticActivation <= 0f)
        {
            return;
        }

        lock (_gate)
        {
            if (!_traces.TryGetValue(traceId, out var entries))
            {
                entries = [];
                _traces.Add(traceId, entries);
            }

            entries.Add(new CausalEligibilityTraceEntry(synapseId, preSynapticActivation, postSynapticActivation, propagationHopDepth));
            while (_traces.Count > _maxRetainedTraces)
            {
                _traces.RemoveAt(0);
            }
        }
    }

    public async ValueTask<int> ApplyOutcomeFeedbackAsync(string traceId, float outcome, ISynapseGraph synapseGraph, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapseGraph);
        if (string.IsNullOrWhiteSpace(traceId) || !float.IsFinite(outcome)) { return 0; }
        var clampedOutcome = Math.Clamp(outcome, -1f, 1f);
        if (MathF.Abs(clampedOutcome) <= 1e-5f) { return 0; }

        var snapshot = DetachTraceEntries(traceId);
        var modifiedCount = 0;
        foreach (var entry in snapshot)
        {
            if (await TryReinforceEntryAsync(entry, clampedOutcome, synapseGraph, ct)) { modifiedCount++; }
        }

        return modifiedCount;
    }

    private CausalEligibilityTraceEntry[] DetachTraceEntries(string traceId)
    {
        lock (_gate)
        {
            return _traces.Remove(traceId, out var entries) ? [.. entries] : [];
        }
    }

    private ValueTask<bool> TryReinforceEntryAsync(CausalEligibilityTraceEntry entry, float outcome, ISynapseGraph synapseGraph, CancellationToken ct)
    {
        var eligibility = Math.Clamp(
            MathF.Abs(entry.PreSynapticActivation)
            * entry.PostSynapticActivation
            * MathF.Pow(_hopDecayFactor, Math.Max(0, entry.PropagationHopDepth)),
            0f,
            1f);
        if (eligibility <= 1e-6f) { return ValueTask.FromResult(false); }

        return synapseGraph.TryTransformSynapseAsync(
            entry.SynapseId,
            current => current.Reinforce(outcome, eligibility, _learningRate),
            ct);
    }
}
