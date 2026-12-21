using System.Collections.Concurrent;
using DigitalBrain.Topology;

namespace DigitalBrain.Plasticity;

public readonly record struct CausalEligibilityTraceEntry(
    SynapseId SynapseId,
    float PreSynapticActivation,
    int PropagationHopDepth);

public interface ISynapsePlasticityEngine
{
    void RecordCausalTraversal(CausalTraceId traceId, SynapseId synapseId, float preSynapticActivation, int propagationHopDepth);

    IReadOnlyList<SynapseWeightRefined> ApplyVerificationOutcome(
        CausalTraceId traceId,
        OutcomeValence outcome,
        MemoizedCsrSynapseTopology topology);
}

public sealed class EligibilityTracePlasticityEngine : ISynapsePlasticityEngine
{
    private readonly ConcurrentDictionary<CausalTraceId, List<CausalEligibilityTraceEntry>> _tracesByCorrelationId = new();
    private readonly ConcurrentQueue<CausalTraceId> _chronologicalTraceIds = new();
    private readonly LearningRate _learningRate;
    private readonly DecayFactor _hopDepthDecayFactor;
    private readonly int _maxRetainedTraces;

    public EligibilityTracePlasticityEngine(
        LearningRate? learningRate = null,
        DecayFactor? hopDepthDecayFactor = null,
        int maxRetainedTraces = 1024)
    {
        _learningRate = learningRate ?? LearningRate.Default;
        _hopDepthDecayFactor = hopDepthDecayFactor ?? DecayFactor.DefaultEligibilityHop;
        _maxRetainedTraces = Math.Max(16, maxRetainedTraces);
    }

    public void RecordCausalTraversal(
        CausalTraceId traceId,
        SynapseId synapseId,
        float preSynapticActivation,
        int propagationHopDepth)
    {
        if (string.IsNullOrEmpty(traceId.Value) || string.IsNullOrEmpty(synapseId.Value)) { return; }

        var traceList = _tracesByCorrelationId.GetOrAdd(traceId, id =>
        {
            _chronologicalTraceIds.Enqueue(id);
            return [];
        });

        lock (traceList)
        {
            traceList.Add(new CausalEligibilityTraceEntry(synapseId, preSynapticActivation, propagationHopDepth));
        }

        EvictOldestTracesBeyondCapacity();
    }

    public IReadOnlyList<SynapseWeightRefined> ApplyVerificationOutcome(
        CausalTraceId traceId,
        OutcomeValence outcome,
        MemoizedCsrSynapseTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        if (string.IsNullOrEmpty(traceId.Value) || !outcome.HasVerificationFeedback) { return []; }
        if (!_tracesByCorrelationId.TryRemove(traceId, out var traceList)) { return []; }

        CausalEligibilityTraceEntry[] snapshot;
        lock (traceList) { snapshot = [.. traceList]; }

        var refinements = new List<SynapseWeightRefined>();
        foreach (var entry in snapshot)
        {
            if (!topology.TryGetSynapse(entry.SynapseId, out var synapse) || synapse is null || !synapse.IsPlastic)
            {
                continue;
            }

            var previous = synapse.Weight;
            var eligibility = Math.Clamp(
                MathF.Abs(entry.PreSynapticActivation) * _hopDepthDecayFactor.AtHopDepth(entry.PropagationHopDepth),
                0.05f,
                1f);

            var updated = synapse.ApplyPlasticityOutcome(outcome, eligibility, _learningRate);
            refinements.Add(new SynapseWeightRefined(synapse.Id, traceId, previous, updated));
        }

        if (refinements.Count > 0)
        {
            topology.InvalidateMemoizedAdjacency();
        }

        return refinements;
    }

    private void EvictOldestTracesBeyondCapacity()
    {
        while (_tracesByCorrelationId.Count > _maxRetainedTraces && _chronologicalTraceIds.TryDequeue(out var oldestId))
        {
            _ = _tracesByCorrelationId.TryRemove(oldestId, out _);
        }
    }
}
