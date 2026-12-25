namespace IntoChat.Graph;

public enum VerificationRewardSource : byte
{
    BuildTestOracle = 0,
    PassengerDiagnostics = 1,
    SkillVerifierBdd = 2,
    ToolExecutionGate = 3,
    OtlpZeroError = 4,
    OwnerFeedback = 5,
    UngatedLlmSelfPraise = 6,
}

public readonly record struct VerificationReward(
    float Value,
    VerificationRewardSource Source,
    string? Reason = null,
    string? DeadEndRouteId = null)
{
    public bool IsTrustedSource => Source != VerificationRewardSource.UngatedLlmSelfPraise;
}

public readonly record struct EligibilityTrace(
    string FromKnotId,
    string ToKnotId,
    float SourceActivation,
    float TargetActivation,
    int HopDistance);

public readonly record struct ThreeFactorUpdateResult(
    bool Applied,
    int UpdatedEdges,
    int CounterfactualInhibitionsWritten,
    float TotalWeightDelta,
    string? RejectionReason = null);

public static class ThreeFactorPlasticity
{
    public const float DefaultLearningRate = 0.25f;
    public const float DefaultHopDiscount = 0.85f;
    public const float HardVetoThreshold = -0.15f;

    public static ThreeFactorUpdateResult ApplyVerificationOutcome(
        ResonanceArena arena,
        IReadOnlyList<EligibilityTrace> traces,
        VerificationReward reward,
        IReadOnlyList<string>? anchorKnotIds = null,
        float learningRate = DefaultLearningRate,
        float hopDiscount = DefaultHopDiscount)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(traces);

        if (!reward.IsTrustedSource)
        {
            return new ThreeFactorUpdateResult(
                Applied: false,
                UpdatedEdges: 0,
                CounterfactualInhibitionsWritten: 0,
                TotalWeightDelta: 0f,
                RejectionReason: "UngatedLlmSelfPraise is rejected by 3-factor verification gate.");
        }

        var clampedReward = Math.Clamp(reward.Value, -1f, 1f);
        if (clampedReward <= -0.5f && !string.IsNullOrWhiteSpace(reward.DeadEndRouteId))
        {
            return WriteCounterfactualDeadEnds(arena, traces, anchorKnotIds, reward.DeadEndRouteId);
        }

        return ApplyEligibilityUpdates(arena, traces, clampedReward, learningRate, hopDiscount);
    }

    public static bool IsHardVetoed(
        ResonanceArena arena,
        IReadOnlyList<string> cueKnotIds,
        string candidateRouteId)
    {
        ArgumentNullException.ThrowIfNull(arena);
        ArgumentNullException.ThrowIfNull(cueKnotIds);
        if (string.IsNullOrWhiteSpace(candidateRouteId)) { return false; }

        for (var i = 0; i < cueKnotIds.Count; i++)
        {
            var cueId = cueKnotIds[i];
            if (string.IsNullOrWhiteSpace(cueId)) { continue; }
            if (arena.GetEdgeWeight(cueId, candidateRouteId) <= HardVetoThreshold)
            {
                return true;
            }
        }

        return false;
    }

    private static ThreeFactorUpdateResult WriteCounterfactualDeadEnds(
        ResonanceArena arena,
        IReadOnlyList<EligibilityTrace> traces,
        IReadOnlyList<string>? anchorKnotIds,
        string deadEndRouteId)
    {
        var routeIdx = arena.EnsureKnot(deadEndRouteId, KnotKind.Rule);
        var sources = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < traces.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(traces[i].FromKnotId)) { sources.Add(traces[i].FromKnotId); }
        }

        if (anchorKnotIds is not null)
        {
            for (var i = 0; i < anchorKnotIds.Count; i++)
            {
                if (!string.IsNullOrWhiteSpace(anchorKnotIds[i])) { sources.Add(anchorKnotIds[i]); }
            }
        }

        var inhibitions = 0;
        var totalDelta = 0f;
        var minWeight = arena.Parameters.MinInhibitoryWeight;
        foreach (var sourceId in sources)
        {
            var u = arena.EnsureKnot(sourceId);
            if (u == routeIdx) { continue; }
            var prev = HebbianPlasticity.GetEdgeWeightByIndex(arena, u, routeIdx);
            HebbianPlasticity.UpsertDirectedEdge(arena, u, routeIdx, minWeight);
            totalDelta += minWeight - prev;
            inhibitions++;
        }

        return new ThreeFactorUpdateResult(true, inhibitions, inhibitions, totalDelta);
    }

    private static ThreeFactorUpdateResult ApplyEligibilityUpdates(
        ResonanceArena arena,
        IReadOnlyList<EligibilityTrace> traces,
        float clampedReward,
        float learningRate,
        float hopDiscount)
    {
        var lr = Math.Clamp(learningRate, 0.01f, 1.0f);
        var gamma = Math.Clamp(hopDiscount, 0.1f, 1.0f);
        var touchedRows = new HashSet<int>();
        var updated = 0;
        var totalDelta = 0f;

        for (var i = 0; i < traces.Count; i++)
        {
            var trace = traces[i];
            if (string.IsNullOrWhiteSpace(trace.FromKnotId) || string.IsNullOrWhiteSpace(trace.ToKnotId)) { continue; }

            var u = arena.EnsureKnot(trace.FromKnotId);
            var v = arena.EnsureKnot(trace.ToKnotId);
            if (u == v) { continue; }

            var eligibility = Math.Clamp(trace.SourceActivation, 0f, 1f)
                * Math.Clamp(trace.TargetActivation, 0f, 1f)
                * MathF.Pow(gamma, Math.Max(0, trace.HopDistance));
            if (eligibility <= 1e-5f) { continue; }

            var prev = HebbianPlasticity.GetEdgeWeightByIndex(arena, u, v);
            var next = Math.Clamp(
                prev + (lr * clampedReward * eligibility),
                arena.Parameters.MinInhibitoryWeight,
                arena.Parameters.MaxEdgeWeight);
            HebbianPlasticity.UpsertDirectedEdge(arena, u, v, next);
            touchedRows.Add(u);
            totalDelta += next - prev;
            updated++;
        }

        foreach (var row in touchedRows)
        {
            HebbianPlasticity.EnforceRowExcitatoryBudget(arena, row);
        }

        return new ThreeFactorUpdateResult(true, updated, 0, totalDelta);
    }
}
