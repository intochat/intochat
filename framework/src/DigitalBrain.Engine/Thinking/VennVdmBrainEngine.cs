using System.Collections.Concurrent;
using DigitalBrain.Engine.Synapses;

namespace DigitalBrain.Engine.Thinking;

public interface IVectorSignal
{
    ReadOnlyMemory<float> Vector384 { get; }
}

public sealed class VennVdmBrainEngine : IBrainEngine
{
    private readonly ConcurrentDictionary<NeuronId, float> _neurons = new();
    private readonly ConcurrentDictionary<SynapseId, VennSynapse> _synapses = new();
    private readonly ConcurrentDictionary<CauseId, List<(SynapseId SynapseId, NeuronTarget Target, float[] Vector384)>> _pendingTraces = new();
    private readonly ConcurrentDictionary<SynapseId, List<VennTrainingCase>> _precedents = new();

    public static VennSynapse CompileHead(
        SynapseId id,
        NeuronTarget source,
        VennHeadKind kind,
        IReadOnlyList<VennTrainingCase> cases,
        float abstentionThreshold = 0.55f,
        float awrTau = 0.25f,
        int maxEpochs = 60)
    {
        var (branches, branchToIndex) = ValidateAndIndexCases(id, cases);
        var (trainIdx, selectionIdx, reportIdx) = VennHeadCalibration.SplitInsertionChunks(cases.Count);
        var threshold = Math.Clamp(abstentionThreshold, 0.05f, 0.99f);
        var (weights, biases) = FitWeights(kind, cases, trainIdx, selectionIdx, branchToIndex, branches.Length, awrTau, maxEpochs);
        var temp = VennHeadCalibration.CalibrateTemperatureOnSelection(kind, VennSynapse.Dimensions, branches.Length, weights, biases, cases, selectionIdx, branchToIndex);
        var (reportEce, isCalibrated) = VennHeadCalibration.EvaluateReportCalibration(kind, VennSynapse.Dimensions, branches.Length, weights, biases, temp, cases, reportIdx, branchToIndex);
        var sha = VennSynapse.ComputeWeightsSha256(kind, branches, weights, biases, temp, threshold);
        return new VennSynapse(id, source, NeuronTarget.All, kind, branches, weights, biases, temp, threshold, reportEce, isCalibrated, sha);
    }

    public IReadOnlyList<VennTrainingCase> GetPrecedents(SynapseId synapseId)
        => _precedents.TryGetValue(synapseId, out var list) ? [.. list] : [];

    public ValueTask RegisterNeuronAsync(NeuronId id, float? thresholdOverride = null, CancellationToken ct = default)
    {
        if (id.IsEmpty) { throw new ArgumentException("NeuronId cannot be empty.", nameof(id)); }
        _neurons[id] = thresholdOverride ?? 0f;
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> UnregisterNeuronAsync(NeuronId id, CancellationToken ct = default)
        => ValueTask.FromResult(_neurons.TryRemove(id, out _));

    public ValueTask ConnectAsync(ISynapse synapse, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(synapse);
        if (synapse is VennSynapse venn) { _synapses[venn.Id] = venn; }
        return ValueTask.CompletedTask;
    }

    public ValueTask<bool> DisconnectAsync(SynapseId id, CancellationToken ct = default)
        => ValueTask.FromResult(_synapses.TryRemove(id, out _));

    public ValueTask<IReadOnlyList<ISynapse>> GetSynapsesAsync(CancellationToken ct = default)
        => ValueTask.FromResult<IReadOnlyList<ISynapse>>([.. _synapses.Values]);

    public ValueTask<ReadOnlyMemory<ActivatedTarget>> StepAsync(
        CauseId cause,
        ReadOnlyMemory<ActiveImpulse> impulses,
        int hopDepth,
        int maxFrontier,
        CancellationToken ct = default)
    {
        if (impulses.IsEmpty || _synapses.IsEmpty || maxFrontier <= 0)
        {
            return ValueTask.FromResult(ReadOnlyMemory<ActivatedTarget>.Empty);
        }

        var scores = new Dictionary<NeuronId, (float Activation, List<Signal> Signals)>();
        var traceList = new List<(SynapseId, NeuronTarget, float[])>();
        EvaluateImpulses(impulses.Span, scores, traceList);
        if (traceList.Count > 0 && !cause.IsEmpty) { _pendingTraces[cause] = traceList; }
        return ValueTask.FromResult(BuildFrontier(scores, maxFrontier));
    }

    public ValueTask LearnAsync(CauseId cause, Outcome outcome, CancellationToken ct = default)
    {
        if (cause.IsEmpty || !_pendingTraces.TryRemove(cause, out var traces)) { return ValueTask.CompletedTask; }
        foreach (var (synapseId, target, vec) in traces)
        {
            var list = _precedents.GetOrAdd(synapseId, static _ => []);
            lock (list) { list.Add(new VennTrainingCase(target, vec, outcome.Valence)); }
        }
        return ValueTask.CompletedTask;
    }

    public ValueTask DisposeAsync()
    {
        _neurons.Clear();
        _synapses.Clear();
        _pendingTraces.Clear();
        _precedents.Clear();
        return ValueTask.CompletedTask;
    }

    private void EvaluateImpulses(
        ReadOnlySpan<ActiveImpulse> impulses,
        Dictionary<NeuronId, (float Activation, List<Signal> Signals)> scores,
        List<(SynapseId, NeuronTarget, float[])> traceList)
    {
        foreach (var active in impulses)
        {
            if (active.Impulse.Signal is not IVectorSignal vecSignal) { continue; }
            var span = vecSignal.Vector384.Span;
            if (span.Length != VennSynapse.Dimensions) { continue; }
            EvaluateSynapsesForImpulse(active, span, scores, traceList);
        }
    }

    private void EvaluateSynapsesForImpulse(
        ActiveImpulse active,
        ReadOnlySpan<float> vecSpan,
        Dictionary<NeuronId, (float Activation, List<Signal> Signals)> scores,
        List<(SynapseId, NeuronTarget, float[])> traceList)
    {
        foreach (var synapse in _synapses.Values)
        {
            if (active.Impulse.Source is { IsEmpty: false } src && !synapse.Source.Matches(src)) { continue; }
            var decision = synapse.Evaluate(vecSpan);
            if (decision.Abstained) { continue; }
            var activation = active.Activation * decision.Confidence;
            traceList.Add((synapse.Id, decision.BestTarget, vecSpan.ToArray()));
            ApplyDecisionToNeurons(decision.BestTarget, activation, active.Impulse.Signal, scores);
        }
    }

    private void ApplyDecisionToNeurons(
        NeuronTarget target,
        float activation,
        Signal signal,
        Dictionary<NeuronId, (float Activation, List<Signal> Signals)> scores)
    {
        foreach (var (neuronId, threshold) in _neurons)
        {
            if (!target.Matches(neuronId) || activation < threshold) { continue; }
            if (scores.TryGetValue(neuronId, out var existing))
            {
                existing.Signals.Add(signal);
                scores[neuronId] = (existing.Activation + activation, existing.Signals);
            }
            else
            {
                scores[neuronId] = (activation, [signal]);
            }
        }
    }

    private static ReadOnlyMemory<ActivatedTarget> BuildFrontier(
        Dictionary<NeuronId, (float Activation, List<Signal> Signals)> scores,
        int maxFrontier)
    {
        if (scores.Count == 0) { return ReadOnlyMemory<ActivatedTarget>.Empty; }
        var ordered = scores
            .OrderByDescending(static kv => kv.Value.Activation)
            .ThenBy(static kv => kv.Key.ToString(), StringComparer.Ordinal)
            .Take(maxFrontier)
            .Select(static kv => new ActivatedTarget(kv.Key, kv.Value.Activation, kv.Value.Signals.ToArray()))
            .ToArray();
        return ordered;
    }

    private static (NeuronTarget[] Branches, Dictionary<NeuronTarget, int> Index) ValidateAndIndexCases(
        SynapseId id,
        IReadOnlyList<VennTrainingCase> cases)
    {
        if (id.IsEmpty) { throw new ArgumentException("SynapseId cannot be empty.", nameof(id)); }
        ArgumentNullException.ThrowIfNull(cases);
        if (cases.Count == 0) { throw new ArgumentException("At least one training case is required.", nameof(cases)); }
        foreach (var c in cases)
        {
            if (c.Vector384 is null || c.Vector384.Length != VennSynapse.Dimensions)
            {
                throw new ArgumentException($"Training case vector must have dimension {VennSynapse.Dimensions}.", nameof(cases));
            }
        }
        var branches = cases
            .Select(static c => c.Target)
            .Distinct()
            .OrderBy(static t => t.Type ?? string.Empty, StringComparer.Ordinal)
            .ThenBy(static t => t.Key ?? string.Empty, StringComparer.Ordinal)
            .ToArray();
        var map = new Dictionary<NeuronTarget, int>(branches.Length);
        for (var i = 0; i < branches.Length; i++) { map[branches[i]] = i; }
        return (branches, map);
    }

    private static (float[] Weights, float[] Biases) FitWeights(
        VennHeadKind kind, IReadOnlyList<VennTrainingCase> cases, int[] trainIdx, int[] selectionIdx,
        Dictionary<NeuronTarget, int> branchToIndex, int branchCount, float awrTau, int maxEpochs)
        => kind switch
        {
            VennHeadKind.CosineAbstention => VennLinearTrainer.FitCosinePrototypes(cases, trainIdx, branchToIndex, branchCount, VennSynapse.Dimensions),
            VennHeadKind.LinearChoice => VennLinearTrainer.FitLinearChoice(cases, trainIdx, selectionIdx, branchToIndex, branchCount, VennSynapse.Dimensions, maxEpochs),
            _ => VennBilinearTrainer.FitRank16Bilinear(cases, trainIdx, selectionIdx, branchToIndex, branchCount, VennSynapse.Dimensions, kind == VennHeadKind.Rank16BilinearAwr, Math.Max(0.05f, awrTau), maxEpochs),
        };
}
