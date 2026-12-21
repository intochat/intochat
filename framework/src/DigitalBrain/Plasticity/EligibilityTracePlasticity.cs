using System.Text.Json.Serialization;
using DigitalBrain.Configuration;
using DigitalBrain.Serialization;
using DigitalBrain.Topology;
using Microsoft.Extensions.Options;

namespace DigitalBrain.Plasticity;

[JsonConverter(typeof(SingleScalarJsonConverter<OutcomeValence>))]
public readonly record struct OutcomeValence : IScalarValue<OutcomeValence, float>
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

    public static OutcomeValence CreateChecked(float value) => new(value);
}

[JsonConverter(typeof(SingleScalarJsonConverter<LearningRate>))]
public readonly record struct LearningRate : IScalarValue<LearningRate, float>
{
    public LearningRate(float value)
    {
        if (float.IsNaN(value) || value <= 0f || value > 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "LearningRate must lie in (0, 1.0].");
        }

        Value = value;
    }

    public float Value { get; }

    public static LearningRate CreateChecked(float value) => new(value);
}

[JsonConverter(typeof(SingleScalarJsonConverter<DecayFactor>))]
public readonly record struct DecayFactor : IScalarValue<DecayFactor, float>
{
    public DecayFactor(float value)
    {
        if (float.IsNaN(value) || value < 0f || value >= 1.0f)
        {
            throw new ArgumentOutOfRangeException(nameof(value), "DecayFactor must lie in [0, 1.0).");
        }

        Value = value;
    }

    public float Value { get; }

    public static DecayFactor CreateChecked(float value) => new(value);

    public float AtHopDepth(int hopDepth) => MathF.Pow(Value, Math.Max(0, hopDepth));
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
    private readonly LearningRate _learningRate;
    private readonly DecayFactor _hopDecay;
    private readonly float _minimumEligibilityFloor;
    private readonly int _maxRetainedTraces;

    public EligibilityTracePlasticity(IOptions<BrainOptions>? options = null)
    {
        var validated = BrainDomainOptionsValidator.FreezeOrThrow(options?.Value ?? new BrainOptions());
        _learningRate = validated.PlasticityLearningRate;
        _hopDecay = validated.PlasticityHopDecay;
        _minimumEligibilityFloor = validated.MinimumEligibilityFloor;
        _maxRetainedTraces = validated.MaxRetainedTraces;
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
            if (!synapseGraph.TryGet(entry.SynapseId, out var synapse) || !synapse.IsPlastic)
            {
                continue;
            }

            var eligibility = Math.Clamp(
                MathF.Abs(entry.PreSynapticActivation) * _hopDecay.AtHopDepth(entry.PropagationHopDepth),
                _minimumEligibilityFloor,
                1f);

            _ = synapse.ApplyPlasticity(outcome, eligibility, _learningRate);
            modifiedCount++;
        }

        if (modifiedCount > 0)
        {
            synapseGraph.NotifyWeightsModified();
        }

        return modifiedCount;
    }
}
