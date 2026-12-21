using System.Collections.Concurrent;
using DigitalBrain.Topology;

namespace DigitalBrain.Plasticity;

public readonly record struct CausalEligibilityTraceEntry(
    string SynapseId,
    float PreSynapticActivation,
    int PropagationHopDepth);

public interface ISynapsePlasticityEngine
{
    void RecordCausalTraversal(string correlationTraceId, string synapseId, float preSynapticActivation, int propagationHopDepth);

    int ApplyVerificationOutcome(string correlationTraceId, OutcomeValence outcome, MemoizedCsrSynapseTopology topology);
}

public sealed class EligibilityTracePlasticityEngine : ISynapsePlasticityEngine
{
    private readonly ConcurrentDictionary<string, List<CausalEligibilityTraceEntry>> _tracesByCorrelationId = new(StringComparer.Ordinal);
    private readonly ConcurrentQueue<string> _chronologicalTraceIds = new();
    private readonly float _learningRate;
    private readonly float _hopDepthDecayFactor;
    private readonly int _maxRetainedTraces;

    public EligibilityTracePlasticityEngine(
        float learningRate = 0.18f,
        float hopDepthDecayFactor = 0.85f,
        int maxRetainedTraces = 1024)
    {
        _learningRate = Math.Clamp(learningRate, 0.001f, 1f);
        _hopDepthDecayFactor = Math.Clamp(hopDepthDecayFactor, 0.1f, 1f);
        _maxRetainedTraces = Math.Max(16, maxRetainedTraces);
    }

    public void RecordCausalTraversal(
        string correlationTraceId,
        string synapseId,
        float preSynapticActivation,
        int propagationHopDepth)
    {
        if (string.IsNullOrWhiteSpace(correlationTraceId) || string.IsNullOrWhiteSpace(synapseId)) { return; }

        var traceList = _tracesByCorrelationId.GetOrAdd(correlationTraceId, id =>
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

    public int ApplyVerificationOutcome(
        string correlationTraceId,
        OutcomeValence outcome,
        MemoizedCsrSynapseTopology topology)
    {
        ArgumentNullException.ThrowIfNull(topology);
        if (string.IsNullOrWhiteSpace(correlationTraceId) || !outcome.HasVerificationFeedback) { return 0; }
        if (!_tracesByCorrelationId.TryRemove(correlationTraceId, out var traceList)) { return 0; }

        CausalEligibilityTraceEntry[] snapshot;
        lock (traceList) { snapshot = [.. traceList]; }

        var modifiedCount = 0;
        foreach (var entry in snapshot)
        {
            if (!topology.TryGetSynapse(entry.SynapseId, out var synapse) || synapse is null || !synapse.IsPlastic)
            {
                continue;
            }

            var eligibility = Math.Clamp(
                MathF.Abs(entry.PreSynapticActivation) * MathF.Pow(_hopDepthDecayFactor, entry.PropagationHopDepth),
                0.05f,
                1f);

            synapse.ApplyPlasticityOutcome(outcome.Value, eligibility, _learningRate);
            modifiedCount++;
        }

        if (modifiedCount > 0)
        {
            topology.InvalidateMemoizedAdjacency();
        }

        return modifiedCount;
    }

    private void EvictOldestTracesBeyondCapacity()
    {
        while (_tracesByCorrelationId.Count > _maxRetainedTraces && _chronologicalTraceIds.TryDequeue(out var oldestId))
        {
            _ = _tracesByCorrelationId.TryRemove(oldestId, out _);
        }
    }
}
