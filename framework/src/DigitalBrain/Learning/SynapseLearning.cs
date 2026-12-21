using System.Diagnostics.CodeAnalysis;
using DigitalBrain.Topology;

namespace DigitalBrain.Learning;

internal sealed class SynapseLearning
{
    private readonly Lock _gate = new();
    private readonly OrderedDictionary<string, Dictionary<SynapseId, float>> _traces = new(StringComparer.Ordinal);
    private readonly float _learningRate;
    private readonly float _hopDecay;
    private readonly int _maxTraces;

    public SynapseLearning(LearningOptions options)
    {
        ArgumentNullException.ThrowIfNull(options);
        _ = options.Validate();
        _learningRate = options.Rate;
        _hopDecay = options.HopDecay;
        _maxTraces = options.MaxRetainedTraces;
    }

    public void Record(
        string traceId,
        SynapseId synapseId,
        float preActivation,
        float postActivation,
        int hopDepth)
    {
        var contribution = Math.Clamp(
            MathF.Abs(preActivation) * postActivation * MathF.Pow(_hopDecay, Math.Max(0, hopDepth)),
            0f,
            1f);
        if (string.IsNullOrWhiteSpace(traceId) || synapseId.IsEmpty || contribution <= 1e-6f)
        {
            return;
        }

        lock (_gate)
        {
            if (!_traces.TryGetValue(traceId, out var contributions))
            {
                contributions = [];
                _traces.Add(traceId, contributions);
            }

            contributions[synapseId] = Math.Clamp(contributions.GetValueOrDefault(synapseId) + contribution, 0f, 1f);
            while (_traces.Count > _maxTraces) { _traces.RemoveAt(0); }
        }
    }

    public async ValueTask ApplyRewardAsync(
        string traceId,
        float reward,
        ISynapseGraph graph,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(graph);
        if (!IsActionable(traceId, reward, out var clamped) || !TryTakeTrace(traceId, out var contributions))
        {
            return;
        }

        foreach (var (synapseId, contribution) in contributions)
        {
            if (graph.TryGetSynapse(synapseId, out var current)
                && current.Adapt(clamped, contribution, _learningRate) is var updated
                && !ReferenceEquals(current, updated))
            {
                await graph.SetAsync(updated, ct);
            }
        }

        static bool IsActionable(string id, float raw, out float valid)
        {
            valid = float.IsFinite(raw) ? Math.Clamp(raw, -1f, 1f) : 0f;
            return !string.IsNullOrWhiteSpace(id) && MathF.Abs(valid) > 1e-6f;
        }

        bool TryTakeTrace(string id, [NotNullWhen(true)] out Dictionary<SynapseId, float>? map)
        {
            lock (_gate) { return _traces.Remove(id, out map); }
        }
    }
}
