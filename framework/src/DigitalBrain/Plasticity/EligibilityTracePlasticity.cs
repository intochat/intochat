using DigitalBrain.Configuration;
using DigitalBrain.Topology;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Plasticity;

public readonly record struct OutcomeValence
{
    public static OutcomeValence Neutral { get; } = new(0f);
    public static OutcomeValence Positive { get; } = new(1f);
    public static OutcomeValence Negative { get; } = new(-1f);

    public OutcomeValence(float value)
    {
        if (float.IsNaN(value)) { throw new ArgumentOutOfRangeException(nameof(value)); }
        Value = Math.Clamp(value, -1f, 1f);
    }

    public float Value { get; }

    public bool IsNonZero => MathF.Abs(Value) > 1e-5f;
}

public readonly record struct CausalEligibilityTraceEntry(
    SynapseId SynapseId,
    float PreSynapticActivation,
    int PropagationHopDepth);

public interface ISynapsePlasticity
{
    void RecordCausalTraversal(CausalTraceId traceId, SynapseId synapseId, float preSynapticActivation, int propagationHopDepth);

    int ApplyOutcomeFeedback(CausalTraceId traceId, OutcomeValence outcome, ISynapseGraph synapseGraph);
}

public sealed class EligibilityTracePlasticity : ISynapsePlasticity
{
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<CausalTraceId, List<CausalEligibilityTraceEntry>> _traces = new();
    private readonly float _learningRate;
    private readonly float _hopDecayFactor;
    private readonly int _maxRetainedTraces;

    public EligibilityTracePlasticity(IOptions<BrainOptions>? options = null)
    {
        var opts = options?.Value ?? new BrainOptions();
        if (options is not null) { opts.EnsureValid(); }
        _learningRate = opts.Plasticity.LearningRate;
        _hopDecayFactor = opts.Plasticity.HopDecayFactor;
        _maxRetainedTraces = opts.Plasticity.MaxRetainedTraces;
    }

    public void RecordCausalTraversal(
        CausalTraceId traceId,
        SynapseId synapseId,
        float preSynapticActivation,
        int propagationHopDepth)
    {
        if (string.IsNullOrEmpty(traceId.Value) || string.IsNullOrEmpty(synapseId.Value)) { return; }

        lock (_gate)
        {
            if (!_traces.TryGetValue(traceId, out var entries))
            {
                entries = [];
                _traces.Add(traceId, entries);
            }

            entries.Add(new CausalEligibilityTraceEntry(synapseId, preSynapticActivation, propagationHopDepth));
            while (_traces.Count > _maxRetainedTraces)
            {
                _traces.RemoveAt(0);
            }
        }
    }

    public int ApplyOutcomeFeedback(
        CausalTraceId traceId,
        OutcomeValence outcome,
        ISynapseGraph synapseGraph)
    {
        ArgumentNullException.ThrowIfNull(synapseGraph);
        if (string.IsNullOrEmpty(traceId.Value) || !outcome.IsNonZero) { return 0; }

        CausalEligibilityTraceEntry[] snapshot;
        lock (_gate)
        {
            if (!_traces.Remove(traceId, out var entries)) { return 0; }
            snapshot = [.. entries];
        }

        var modifiedCount = 0;
        foreach (var entry in snapshot)
        {
            if (!synapseGraph.TryGetSynapse(entry.SynapseId, out var synapse) || !synapse.IsPlastic)
            {
                continue;
            }

            var eligibility = MathF.Abs(entry.PreSynapticActivation) * MathF.Pow(_hopDecayFactor, Math.Max(0, entry.PropagationHopDepth));
            if (eligibility <= 1e-6f) { continue; }

            if (synapse.TryApplyPlasticity(outcome, Math.Clamp(eligibility, 0f, 1f), _learningRate))
            {
                modifiedCount++;
            }
        }

        return modifiedCount;
    }
}
