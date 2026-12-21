using DigitalBrain.Configuration;
using DigitalBrain.Topology;

namespace DigitalBrain.Plasticity;

public readonly record struct OutcomeValence
{
    public static OutcomeValence Neutral { get; } = new(0f);
    public static OutcomeValence Positive { get; } = new(1f);
    public static OutcomeValence Negative { get; } = new(-1f);

    public OutcomeValence(float value)
    {
        if (!float.IsFinite(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
        Value = Math.Clamp(value, -1f, 1f);
    }

    public float Value { get; }

    public bool IsNonZero => MathF.Abs(Value) > 1e-5f;
}

public readonly record struct CausalEligibilityTraceEntry(
    SynapseId SynapseId,
    float PreSynapticActivation,
    float PostSynapticActivation,
    int PropagationHopDepth);

public interface ISynapsePlasticity
{
    void RecordCausalTraversal(
        CausalTraceId traceId,
        SynapseId synapseId,
        float preSynapticActivation,
        float postSynapticActivation,
        int propagationHopDepth);

    int ApplyOutcomeFeedback(CausalTraceId traceId, OutcomeValence outcome, ISynapseGraph synapseGraph);
}

public sealed class EligibilityTracePlasticity : ISynapsePlasticity
{
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<CausalTraceId, List<CausalEligibilityTraceEntry>> _traces = new();
    private readonly float _learningRate;
    private readonly float _hopDecayFactor;
    private readonly int _maxRetainedTraces;
    private readonly float _rowExcitatoryBudget;

    public EligibilityTracePlasticity(BrainPlasticityConfig? config = null)
    {
        var cfg = config ?? new BrainPlasticityConfig();
        cfg.EnsureValid();
        _learningRate = cfg.LearningRate;
        _hopDecayFactor = cfg.HopDecayFactor;
        _maxRetainedTraces = cfg.MaxRetainedTraces;
        _rowExcitatoryBudget = cfg.RowExcitatoryBudget;
    }

    public void RecordCausalTraversal(
        CausalTraceId traceId,
        SynapseId synapseId,
        float preSynapticActivation,
        float postSynapticActivation,
        int propagationHopDepth)
    {
        if (string.IsNullOrEmpty(traceId.Value) || string.IsNullOrEmpty(synapseId.Value) || postSynapticActivation <= 0f)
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

    public int ApplyOutcomeFeedback(CausalTraceId traceId, OutcomeValence outcome, ISynapseGraph synapseGraph)
    {
        ArgumentNullException.ThrowIfNull(synapseGraph);
        if (string.IsNullOrEmpty(traceId.Value) || !outcome.IsNonZero) { return 0; }

        var snapshot = DetachTraceEntries(traceId);
        var modifiedCount = 0;
        foreach (var entry in snapshot)
        {
            if (TryReinforceEntry(entry, outcome, synapseGraph)) { modifiedCount++; }
        }

        return modifiedCount;
    }

    private CausalEligibilityTraceEntry[] DetachTraceEntries(CausalTraceId traceId)
    {
        lock (_gate)
        {
            return _traces.Remove(traceId, out var entries) ? [.. entries] : [];
        }
    }

    private bool TryReinforceEntry(CausalEligibilityTraceEntry entry, OutcomeValence outcome, ISynapseGraph synapseGraph)
    {
        var eligibility = Math.Clamp(
            MathF.Abs(entry.PreSynapticActivation)
            * entry.PostSynapticActivation
            * MathF.Pow(_hopDecayFactor, Math.Max(0, entry.PropagationHopDepth)),
            0f,
            1f);
        if (eligibility <= 1e-6f) { return false; }

        var effectiveWeight = synapseGraph.GetEffectiveWeight(entry.SynapseId, 0f);
        var deltaStep = _learningRate * outcome.Value * eligibility * (1f - MathF.Abs(effectiveWeight));
        return synapseGraph.ReinforceSynapse(entry.SynapseId, deltaStep, _rowExcitatoryBudget);
    }
}
