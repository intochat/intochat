using DigitalBrain.Graph;
using DigitalBrain.State;

namespace IntoChat.OS.Modules.AI.Resonance.Domain;

internal static class BrainMindConsolidationEngine
{
    public static async ValueTask<SleepConsolidationReport> RunSleepConsolidationAsync(
        BrainMindAggregate mind,
        int minClusterEpisodes,
        Func<IReadOnlyList<CognitiveEpisodeTrace>, CancellationToken, Task<string?>>? optionalTeacherSynthesizer,
        IReadOnlyList<RuleExpression>? externalCandidateRules,
        CancellationToken ct = default)
    {
        _ = minClusterEpisodes;
        _ = optionalTeacherSynthesizer;
        await mind.EnsureHydratedAsync(ct);

        var prunedEdges = mind.Arena.CompactCsr(materializeDecay: true);
        await mind.Repository.CompactSlabIfSupportedAsync(mind.Brain, ct);

        var (promotedCount, rejectedCount) = await VerifyAndPromoteRulesAsync(mind, externalCandidateRules, ct);
        var promotedAbstractions = await ConsolidateToLongTermGraphAsync(mind, minPromotionCohesion: 0.35f, ct);
        var parentCid = mind.Arena.LastMerkleCommitCid;
        var csrBytes = mind.Arena.ExportCsrBinary(parentCid);
        var commit = await mind.Repository.CommitMerkleSnapshotAsync(
            mind.Brain, mind.BrainKey, csrBytes, parentCid, mind.Arena.CurrentTick, mind.Arena.NodeCount, mind.Arena.TotalEdgeCount, promotedCount, ct);

        mind.CommitsByCid[commit.CommitCid] = commit;
        mind.Arena.LastMerkleCommitCid = commit.CommitCid;
        await mind.Repository.SaveCsrSnapshotAsync(mind.Brain, mind.Arena, ct);

        return new SleepConsolidationReport(prunedEdges, promotedAbstractions, promotedCount, rejectedCount, commit.CommitCid);
    }

    public static async ValueTask<int> ConsolidateToLongTermGraphAsync(
        BrainMindAggregate mind,
        float minPromotionCohesion,
        CancellationToken ct)
    {
        var nodes = new List<GraphNodeRecord>();
        var edges = new List<GraphEdgeRecord>();
        var promotedCount = 0;
        var nowMs = mind.Clock.GetUtcNow().ToUnixTimeMilliseconds();

        foreach (var pattern in mind.Arena.ConsolidatedPatterns.ToArray())
        {
            if (pattern.InternalCohesion < minPromotionCohesion || pattern.HierarchyLevel != 0) { continue; }
            var promotedId = mind.Arena.PromotePatternToHigherLevel(pattern);
            nodes.Add(new GraphNodeRecord(
                promotedId,
                ["Abstraction"],
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["patternId"] = pattern.PatternId,
                    ["level"] = pattern.HierarchyLevel + 1,
                    ["cohesion"] = (double)pattern.InternalCohesion,
                }));
            promotedCount++;
        }

        foreach (var (from, to, weight, coAct) in mind.Arena.SnapshotEdges(maxEdges: 65536))
        {
            if (MathF.Abs(weight) < 0.05f) { continue; }
            edges.Add(new GraphEdgeRecord(
                from, to, weight < 0f ? "INHIBITS" : "RESONATES_WITH", weight, nowMs,
                new Dictionary<string, object?>(StringComparer.Ordinal) { ["coActivations"] = coAct }));
        }

        await mind.Repository.UpsertLongTermGraphAsync(mind.Brain, nodes, edges, ct);
        return promotedCount;
    }

    public static async ValueTask<bool> RollbackCommitAsync(
        BrainMindAggregate mind,
        string commitCid,
        CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(commitCid) || !mind.CommitsByCid.TryGetValue(commitCid, out var commit))
        {
            return false;
        }

        var rawCsr = await mind.Repository.TryAssembleMerkleCommitBytesAsync(commit, ct);
        if (rawCsr is null) { return false; }

        mind.Arena.HydrateFromCsrBinary(rawCsr);
        mind.Arena.LastMerkleCommitCid = commitCid;
        await mind.Repository.SaveCsrSnapshotAsync(mind.Brain, mind.Arena, ct);
        return true;
    }

    public static async ValueTask<int> ImportSkillBundleAsync(
        BrainMindAggregate mind,
        PromotedSkillMeshBundle bundle,
        CancellationToken ct)
    {
        await mind.EnsureHydratedAsync(ct);
        var imported = 0;
        foreach (var item in bundle.Rules)
        {
            var (valid, sha, _) = await mind.RuleEvaluator.ValidateAndCompileAsync(item.Rule, ct);
            if (!valid)
            {
                mind.MarkRejectedPoisonedRule();
                continue;
            }

            mind.Arena.RegisterRuleNode(item.Rule with { CompiledSha256 = sha }, item.KnotAnchors);
            imported++;
        }

        if (imported > 0)
        {
            await mind.Repository.SaveCsrSnapshotAsync(mind.Brain, mind.Arena, ct);
        }

        return imported;
    }

    private static async ValueTask<(int Promoted, int Rejected)> VerifyAndPromoteRulesAsync(
        BrainMindAggregate mind,
        IReadOnlyList<RuleExpression>? externalCandidateRules,
        CancellationToken ct)
    {
        if (externalCandidateRules is null) { return (0, 0); }
        var promotedCount = 0;
        var rejectedCount = 0;
        foreach (var candidate in externalCandidateRules)
        {
            var (valid, sha, _) = await mind.RuleEvaluator.ValidateAndCompileAsync(candidate, ct);
            var probe = valid && !string.IsNullOrEmpty(sha)
                ? await mind.RuleEvaluator.EvaluateRuleInJailAsync(candidate, "unrelated neutral baseline probe", new Dictionary<string, float>(StringComparer.Ordinal), timeoutMs: 50, ct: ct)
                : null;

            if (probe is { Succeeded: true, Abstained: true } && !string.IsNullOrEmpty(sha))
            {
                var promoted = candidate with { CompiledSha256 = sha, VerificationScore = 1.0f };
                mind.Arena.RegisterRuleNode(promoted, mind.Arena.ConsolidatedPatterns.FirstOrDefault()?.KnotIds ?? ["knot:root"]);
                promotedCount++;
            }
            else
            {
                mind.MarkRejectedPoisonedRule();
                rejectedCount++;
            }
        }

        return (promotedCount, rejectedCount);
    }
}
