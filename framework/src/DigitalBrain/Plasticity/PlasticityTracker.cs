using DigitalBrain.Configuration;
using DigitalBrain.Topology;

namespace DigitalBrain.Plasticity;

internal sealed class PlasticityTracker
{
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<string, Dictionary<SynapseId, float>> _traces = new(StringComparer.Ordinal);
    private readonly float _learningRate;
    private readonly float _hopDecay;
    private readonly int _maxTraces;

    public PlasticityTracker(BrainConfig config)
    {
        ArgumentNullException.ThrowIfNull(config);
        config.EnsureValid();
        _learningRate = config.LearningRate;
        _hopDecay = config.HopDecay;
        _maxTraces = config.MaxRetainedTraces;
    }

    public void Record(
        string traceId,
        SynapseId synapseId,
        float preActivation,
        float postActivation,
        int hopDepth)
    {
        var eligibility = Math.Clamp(
            MathF.Abs(preActivation) * postActivation * MathF.Pow(_hopDecay, Math.Max(0, hopDepth)),
            0f,
            1f);
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrEmpty(synapseId.Value) || eligibility <= DgiMath.Epsilon)
        {
            return;
        }

        lock (_gate)
        {
            if (!_traces.TryGetValue(traceId, out var weights))
            {
                weights = [];
                _traces.Add(traceId, weights);
            }

            weights[synapseId] = Math.Clamp(weights.GetValueOrDefault(synapseId) + eligibility, 0f, 1f);
            while (_traces.Count > _maxTraces) { _traces.RemoveAt(0); }
        }
    }

    public async ValueTask<int> ApplyFeedbackAsync(
        string traceId,
        float outcome,
        ISynapseGraph graph,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (string.IsNullOrWhiteSpace(traceId) || !float.IsFinite(outcome)) { return 0; }
        var clampedOutcome = Math.Clamp(outcome, -1f, 1f);
        if (MathF.Abs(clampedOutcome) <= DgiMath.Epsilon) { return 0; }

        Dictionary<SynapseId, float>? weights;
        lock (_gate) { _ = _traces.Remove(traceId, out weights); }
        if (weights is null) { return 0; }

        var count = 0;
        foreach (var (synapseId, eligibility) in weights)
        {
            if (!graph.TryGetSynapse(synapseId, out var current)) { continue; }
            var updated = current.Reinforce(clampedOutcome, eligibility, _learningRate);
            if (Equals(current, updated)) { continue; }
            await graph.SetAsync(updated, ct);
            count++;
        }

        return count;
    }
}
