using System.Collections.Concurrent;
using DigitalBrain.Dgi;

namespace DigitalBrain.Engine;

public readonly record struct CausalSynapseTraverse(
    string SynapseId,
    float PreActivation,
    float PostContribution,
    int WaveDepth);

public sealed class ThreeFactorPlasticity
{
    private readonly ConcurrentDictionary<string, List<CausalSynapseTraverse>> _eligibilityByTrace = new(StringComparer.Ordinal);
    private readonly float _learningRate;
    private readonly float _depthDecay;
    private readonly int _maxTrackedTraces;

    public ThreeFactorPlasticity(float learningRate = 0.18f, float depthDecay = 0.85f, int maxTrackedTraces = 1024)
    {
        _learningRate = Math.Clamp(learningRate, 0.001f, 1.0f);
        _depthDecay = Math.Clamp(depthDecay, 0.1f, 1.0f);
        _maxTrackedTraces = Math.Max(16, maxTrackedTraces);
    }

    public void RecordTraversal(string traceId, string synapseId, float preActivation, float postContribution, int waveDepth)
    {
        if (string.IsNullOrWhiteSpace(traceId) || string.IsNullOrWhiteSpace(synapseId)) { return; }
        TrimIfNeeded();
        var list = _eligibilityByTrace.GetOrAdd(traceId, static _ => []);
        lock (list)
        {
            list.Add(new CausalSynapseTraverse(synapseId, preActivation, postContribution, waveDepth));
        }
    }

    public int ApplyOutcomeValence(string traceId, float valence, CsrSynapseField field)
    {
        ArgumentNullException.ThrowIfNull(field);
        if (string.IsNullOrWhiteSpace(traceId) || MathF.Abs(valence) <= 1e-5f) { return 0; }
        if (!_eligibilityByTrace.TryRemove(traceId, out var traversed)) { return 0; }

        var clampedValence = Math.Clamp(valence, -1f, 1f);
        var updated = 0;
        List<CausalSynapseTraverse> snapshot;
        lock (traversed) { snapshot = [.. traversed]; }

        foreach (var step in snapshot)
        {
            if (!field.TryGetSynapse(step.SynapseId, out var synapse) || synapse is null) { continue; }
            if (synapse.Plasticity != PlasticityMode.ThreeFactorVerified || synapse.Polarity == SynapsePolarity.HardVeto)
            {
                continue;
            }

            var eligibility = MathF.Abs(step.PreActivation) * MathF.Pow(_depthDecay, step.WaveDepth);
            var direction = synapse.Polarity == SynapsePolarity.Inhibitory ? -clampedValence : clampedValence;
            var delta = _learningRate * direction * Math.Clamp(eligibility, 0.05f, 1f);
            synapse.DeltaWeight = Math.Clamp(synapse.DeltaWeight + delta, -1f, 1f);
            updated++;
        }

        if (updated > 0) { field.MarkDirty(); }
        return updated;
    }

    private void TrimIfNeeded()
    {
        if (_eligibilityByTrace.Count <= _maxTrackedTraces) { return; }
        foreach (var key in _eligibilityByTrace.Keys.Take(_eligibilityByTrace.Count - (_maxTrackedTraces / 2)))
        {
            _ = _eligibilityByTrace.TryRemove(key, out _);
        }
    }
}
