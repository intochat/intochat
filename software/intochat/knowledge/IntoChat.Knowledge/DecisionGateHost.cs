using System.Collections.Concurrent;
using System.Diagnostics;
using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using IntoChat.Knowledge.Engine;
using IntoChat.AI.Decisions;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Knowledge;

public sealed partial class DecisionGateHost
{
    private const double MaxVennIntervalWidth = 0.12;
    private const int AutoRecompileThreshold = 8;
    private const int DefaultDim = 64;

    private readonly TimeProvider _timeProvider;
    private readonly DecisionGateSnapshotStore? _snapshotStore;
    private readonly ConcurrentDictionary<BrainId, BrainGateState> _brains = new();

    [ActivatorUtilitiesConstructor]
    public DecisionGateHost(TimeProvider timeProvider, DecisionGateSnapshotStore? snapshotStore = null)
    {
        _timeProvider = timeProvider ?? throw new ArgumentNullException(nameof(timeProvider));
        _snapshotStore = snapshotStore;
    }

    public Task<DecisionGateResult> EvaluateAsync(BrainId brain, DecisionStimulus stimulus, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(stimulus);
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var state = GetState(brain);
        lock (state.Sync)
        {
            return !state.Heads.TryGetValue(stimulus.Domain, out var entry) || IsInhibited(state, entry.Head)
                ? Task.FromResult(Abstain(start))
                : Task.FromResult(EvaluateEntry(entry, stimulus.ContextText, stimulus.CandidateActions, stimulus.FeatureVector, start));
        }
    }

    public Task<DecisionBatchResult> EvaluateBatchAsync(BrainId brain, string contextText, float[]? featureVector = null, string? vectorRepresentation = null, bool includeEngineeringDomains = true, bool allowEscalation = false, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var start = Stopwatch.GetTimestamp();
        var state = GetState(brain);
        var matches = new List<DecisionBatchMatch>();
        DecisionBatchMatch? best = null;
        int maxVersion;
        lock (state.Sync)
        {
            maxVersion = state.GateVersion;
            foreach (var entry in state.Heads.Values)
            {
                if (IsInhibited(state, entry.Head) || (!includeEngineeringDomains && entry.Head.Domain.StartsWith("eng.", StringComparison.OrdinalIgnoreCase))) { continue; }
                var result = EvaluateEntry(entry, contextText, [], featureVector, start);
                var match = new DecisionBatchMatch(entry.Head, result);
                matches.Add(match);
                if (!result.Abstained && (best is null || result.Confidence > best.Result.Confidence)) { best = match; }
            }
        }
        return Task.FromResult(new DecisionBatchResult(best, [.. matches], maxVersion, Stopwatch.GetElapsedTime(start).TotalMilliseconds));
    }

    public async Task RecordOutcomeAsync(BrainId brain, DecisionOutcome outcome, CancellationToken ct = default)
        => _ = await RecordOutcomeWithReceiptAsync(brain, outcome, ct);

    public async Task<DecisionOutcomeResult> RecordOutcomeWithReceiptAsync(BrainId brain, DecisionOutcome outcome, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(outcome);
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        DecisionOutcomeResult result;
        DecisionGateBrainSnapshot? snapshot = null;
        lock (state.Sync)
        {
            var outcomes = state.GetOrCreateOutcomes(outcome.Domain);
            var dim = outcome.FeatureVector is { Length: > 0 } fv ? fv.Length : ResolveDim(state, outcome.Domain);
            var vec = outcome.FeatureVector is { Length: > 0 } f ? f : HashEmbed(outcome.ContextText, dim);
            outcomes.Add(new OutcomeRecord(outcome.Action, outcome.OutcomeScore, vec, _timeProvider.GetUtcNow()));
            var since = state.OutcomesSinceCompile.TryGetValue(outcome.Domain, out var c) ? c + 1 : 1;
            state.OutcomesSinceCompile[outcome.Domain] = since;
            if (since >= AutoRecompileThreshold)
            {
                var head = CompileHeadCore(state, outcome.Domain);
                result = new DecisionOutcomeResult(outcome.Domain, state.GateVersion, 0, true, head.HeadId, head.ReaderRevision);
            }
            else
            {
                result = new DecisionOutcomeResult(outcome.Domain, state.GateVersion, since, false, null, state.GateVersion);
            }

            if (_snapshotStore is { IsEnabled: true }) { snapshot = CaptureSnapshot(state); }
        }

        await PersistSnapshotAsync(brain, snapshot, ct).ConfigureAwait(false);
        return result;
    }

    public async Task<CompiledDecisionHeadDto> CompileHeadAsync(BrainId brain, string domain, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(domain);
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        CompiledDecisionHeadDto head;
        DecisionGateBrainSnapshot? snapshot = null;
        lock (state.Sync)
        {
            head = CompileHeadCore(state, domain);
            if (_snapshotStore is { IsEnabled: true }) { snapshot = CaptureSnapshot(state); }
        }

        await PersistSnapshotAsync(brain, snapshot, ct).ConfigureAwait(false);
        return head;
    }

    public Task<CompiledDecisionHeadDto[]> ReadHeadsAsync(BrainId brain, CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        lock (state.Sync) { return Task.FromResult(state.Heads.Values.Select(static e => e.Head).ToArray()); }
    }

    public async Task MountSkillHeadAsync(BrainId brain, string skillId, CompiledDecisionHeadDto head, float[]? prototypeVectors = null, string[]? prototypeActions = null, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ArgumentNullException.ThrowIfNull(head);
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        DecisionGateBrainSnapshot? snapshot = null;
        lock (state.Sync)
        {
            var tagged = head with { OwnerSkillId = skillId };
            state.Heads[tagged.Domain] = new HeadEntry(tagged, [], []);
            if (prototypeVectors is { Length: > 0 } && prototypeActions is { Length: > 0 } && tagged.Dimensions > 0)
            {
                var outcomes = state.GetOrCreateOutcomes(tagged.Domain);
                var count = Math.Min(prototypeActions.Length, prototypeVectors.Length / tagged.Dimensions);
                for (var i = 0; i < count; i++) { outcomes.Add(new OutcomeRecord(prototypeActions[i], 1.0, prototypeVectors.AsSpan(i * tagged.Dimensions, tagged.Dimensions).ToArray(), _timeProvider.GetUtcNow())); }
            }

            if (_snapshotStore is { IsEnabled: true }) { snapshot = CaptureSnapshot(state); }
        }

        await PersistSnapshotAsync(brain, snapshot, ct).ConfigureAwait(false);
    }

    public async Task RemoveSkillHeadAsync(BrainId brain, string skillId, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        DecisionGateBrainSnapshot? snapshot = null;
        lock (state.Sync)
        {
            foreach (var d in state.Heads.Where(kv => string.Equals(kv.Value.Head.OwnerSkillId, skillId, StringComparison.Ordinal)).Select(kv => kv.Key).ToArray()) { state.Heads.Remove(d); }
            state.InhibitedSkills.Remove(skillId);
            if (_snapshotStore is { IsEnabled: true }) { snapshot = CaptureSnapshot(state); }
        }

        await PersistSnapshotAsync(brain, snapshot, ct).ConfigureAwait(false);
    }

    public async Task InhibitSkillHeadAsync(BrainId brain, string skillId, bool inhibited, CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(skillId);
        ct.ThrowIfCancellationRequested();
        var state = GetState(brain);
        DecisionGateBrainSnapshot? snapshot = null;
        lock (state.Sync)
        {
            if (inhibited) { state.InhibitedSkills.Add(skillId); } else { state.InhibitedSkills.Remove(skillId); }
            if (_snapshotStore is { IsEnabled: true }) { snapshot = CaptureSnapshot(state); }
        }

        await PersistSnapshotAsync(brain, snapshot, ct).ConfigureAwait(false);
    }

    private static DecisionGateResult EvaluateEntry(
        HeadEntry entry, string contextText, string[] candidateActions, float[]? featureVector, long start)
    {
        var head = entry.Head;
        if (head.Actions.Length == 0 || head.Dimensions <= 0) { return Abstain(start); }
        var x = featureVector is { Length: > 0 } fv && fv.Length == head.Dimensions ? fv : HashEmbed(contextText, head.Dimensions);
        var bestScore = float.NegativeInfinity;
        string? bestAction = null;
        for (var i = 0; i < head.Actions.Length; i++)
        {
            var action = head.Actions[i];
            if (candidateActions.Length > 0 && Array.IndexOf(candidateActions, action) < 0) { continue; }
            var score = ScoreAction(head, i, x);
            if (score > bestScore) { bestScore = score; bestAction = action; }
        }

        if (bestAction is null) { return Abstain(start); }
        var elapsed = Stopwatch.GetElapsedTime(start).TotalMilliseconds;
        var calibrated = entry.CalScores.Length >= 4;
        var interval = calibrated ? VennAbersCalibrator.Calibrate(entry.CalScores, entry.CalLabels, bestScore) : default;
        var pBest = calibrated ? interval.Midpoint : 1.0 / (1.0 + Math.Exp(-bestScore));
        return (calibrated && interval.Width >= MaxVennIntervalWidth) || pBest < head.AbstentionThreshold
            ? new DecisionGateResult(true, null, pBest, "abstain", elapsed, calibrated)
            : new DecisionGateResult(false, bestAction, pBest, head.HeadKind, elapsed, calibrated);
    }

    private static float ScoreAction(CompiledDecisionHeadDto head, int actionIndex, ReadOnlySpan<float> x)
    {
        var w = head.Weights.AsSpan(actionIndex * head.Dimensions, head.Dimensions);
        var beta = actionIndex < head.Biases.Length ? head.Biases[actionIndex] : 0f;
        var r = TensorPrimitives.CosineSimilarity(x, w);
        var d = TensorPrimitives.Dot(x, w) / MathF.Max(head.Temperature, 1e-4f);
        return beta + 0.40f * r + 0.40f * d + 0.20f * MathF.Tanh(beta + d);
    }

    private static CompiledDecisionHeadDto CompileHeadCore(BrainGateState state, string domain)
    {
        var outcomes = state.GetOrCreateOutcomes(domain);
        var actions = outcomes.Select(static o => o.Action).Distinct(StringComparer.Ordinal).ToArray();
        var dim = outcomes.Count > 0 ? outcomes[0].Vector.Length : DefaultDim;
        var weights = new float[actions.Length * dim];
        var biases = new float[actions.Length];
        for (var i = 0; i < actions.Length; i++)
        {
            var wSlice = weights.AsSpan(i * dim, dim);
            int pos = 0, total = 0;
            foreach (var o in outcomes)
            {
                if (!string.Equals(o.Action, actions[i], StringComparison.Ordinal)) { continue; }
                total++;
                var sign = o.Score > 0 ? 1f : -1f;
                if (o.Score > 0) { pos++; }
                for (var k = 0; k < dim; k++) { wSlice[k] += sign * o.Vector[k]; }
            }

            var norm = TensorPrimitives.Norm(wSlice);
            if (norm > 1e-6f) { TensorPrimitives.Divide(wSlice, norm, wSlice); }
            biases[i] = total > 0 ? (float)((2.0 * pos / total) - 1.0) * 0.25f : 0f;
        }

        state.GateVersion++;
        state.OutcomesSinceCompile[domain] = 0;
        var sha = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(weights.AsSpan())));
        var draft = new CompiledDecisionHeadDto(
            $"head:{domain}:v{state.GateVersion}", domain, "venn-system1", "canonical-384",
            state.GateVersion, "procrustes-v1", dim, actions, weights, biases, 1.0f, 0.55f, 0.0, false, sha);
        var (calScores, calLabels, ece) = BuildCalibration(draft, outcomes);
        var finalHead = draft with { ReportEce = ece, IsCalibrated = calScores.Length >= 4 };
        state.Heads[domain] = new HeadEntry(finalHead, calScores, calLabels);
        return finalHead;
    }

    private static (double[] Scores, double[] Labels, double Ece) BuildCalibration(CompiledDecisionHeadDto head, List<OutcomeRecord> outcomes)
    {
        if (outcomes.Count == 0 || head.Actions.Length == 0) { return ([], [], 0.0); }
        var scores = new double[outcomes.Count];
        var labels = new double[outcomes.Count];
        for (var i = 0; i < outcomes.Count; i++)
        {
            var idx = Array.IndexOf(head.Actions, outcomes[i].Action);
            scores[i] = idx >= 0 ? ScoreAction(head, idx, outcomes[i].Vector) : 0.0;
            labels[i] = outcomes[i].Score > 0 ? 1.0 : 0.0;
        }

        return (scores, labels, VennAbersCalibrator.ComputeEce(VennAbersCalibrator.FitIsotonic(scores, labels), labels));
    }

    private static float[] HashEmbed(string text, int dim)
    {
        var vec = new float[dim];
        uint h = 2166136261u;
        foreach (var ch in text) { h = (h ^ ch) * 16777619u; vec[h % (uint)dim] += (h & 1u) == 0 ? 1f : -1f; }
        var norm = TensorPrimitives.Norm(vec);
        if (norm > 1e-6f) { TensorPrimitives.Divide(vec, norm, vec); }
        return vec;
    }

    private static DecisionGateResult Abstain(long start) => new(true, null, 0d, "abstain", Stopwatch.GetElapsedTime(start).TotalMilliseconds, false);
    private static bool IsInhibited(BrainGateState state, CompiledDecisionHeadDto head) => head.OwnerSkillId is not null && state.InhibitedSkills.Contains(head.OwnerSkillId);
    private static int ResolveDim(BrainGateState state, string domain) => state.Heads.TryGetValue(domain, out var e) && e.Head.Dimensions > 0 ? e.Head.Dimensions : DefaultDim;
    private sealed record OutcomeRecord(string Action, double Score, float[] Vector, DateTimeOffset RecordedAt);
    private sealed record HeadEntry(CompiledDecisionHeadDto Head, double[] CalScores, double[] CalLabels);
    private sealed class BrainGateState
    {
        public readonly object Sync = new();
        public readonly Dictionary<string, HeadEntry> Heads = new(StringComparer.Ordinal);
        public readonly Dictionary<string, List<OutcomeRecord>> Outcomes = new(StringComparer.Ordinal);
        public readonly Dictionary<string, int> OutcomesSinceCompile = new(StringComparer.Ordinal);
        public readonly HashSet<string> InhibitedSkills = new(StringComparer.Ordinal);
        public int GateVersion;
        public List<OutcomeRecord> GetOrCreateOutcomes(string domain) => Outcomes.TryGetValue(domain, out var l) ? l : (Outcomes[domain] = []);
    }
}
