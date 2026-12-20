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
        _ = optionalTeacherSynthesizer;
        await mind.EnsureHydratedAsync(ct);

        var prunedEdges = mind.Arena.CompactCsr(materializeDecay: true);
        await mind.Repository.CompactSlabIfSupportedAsync(mind.Brain, ct);

        var (promotedCount, rejectedCount) = await VerifyAndPromoteRulesAsync(mind, minClusterEpisodes, externalCandidateRules, ct);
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
                from, to, "RESONATES",
                new Dictionary<string, object?>(StringComparer.Ordinal)
                {
                    ["weight"] = (double)weight,
                    ["coActivations"] = coAct,
                    ["updatedAtMs"] = nowMs,
                }));
        }

        if (nodes.Count > 0 || edges.Count > 0)
        {
            await mind.Repository.UpsertLongTermGraphAsync(mind.Brain, nodes, edges, ct);
        }

        return promotedCount;
    }

    public static async ValueTask<bool> RollbackCommitAsync(
        BrainMindAggregate mind,
        string targetCommitCid,
        CancellationToken ct)
    {
        await mind.EnsureHydratedAsync(ct);
        if (string.IsNullOrWhiteSpace(targetCommitCid)) { return false; }

        var snapshot = await mind.Repository.LoadMerkleSnapshotAsync(mind.Brain, targetCommitCid, ct);
        if (snapshot is null) { return false; }

        mind.Arena.ImportCsrBinary(snapshot);
        mind.Arena.LastMerkleCommitCid = targetCommitCid;
        await mind.Repository.SaveCsrSnapshotAsync(mind.Brain, mind.Arena, ct);
        return true;
    }

    public static async ValueTask<int> ImportSkillBundleAsync(
        BrainMindAggregate mind,
        IReadOnlyList<RuleExpression> rules,
        CancellationToken ct)
    {
        await mind.EnsureHydratedAsync(ct);
        var imported = 0;
        foreach (var rule in rules)
        {
            var knots = rule.TriggerKnotIds ?? [];
            mind.Arena.RegisterRuleNode(rule, knots);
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
        int minClusterEpisodes,
        IReadOnlyList<RuleExpression>? externalCandidateRules,
        CancellationToken ct)
    {
        var promotedCount = 0;
        var rejectedCount = 0;
        var synthesized = EpisodeClusterRuleSynthesizer.SynthesizeCandidates(mind, Math.Max(2, minClusterEpisodes));
        foreach (var item in synthesized)
        {
            var promoted = await EpisodeClusterRuleSynthesizer.VerifyAgainst32FoilsAsync(mind, item.Candidate, item.SourceUtterances, ct);
            if (promoted is null)
            {
                rejectedCount++;
                continue;
            }

            mind.Arena.RegisterRuleNode(promoted, item.GovernedKnots);
            await mind.ObserveKnotAsync(
                new KnotObservation(
                    $"zettel:recipe:{promoted.RuleId}",
                    KnotModality.StablePattern,
                    null,
                    "consolidation",
                    [.. item.GovernedKnots],
                    null,
                    1.15f,
                    $"Promoted System-1 rule {promoted.RuleId}"),
                ct);
            promotedCount++;
        }

        if (externalCandidateRules is not null)
        {
            foreach (var rule in externalCandidateRules)
            {
                mind.Arena.RegisterRuleNode(rule, rule.TriggerKnotIds ?? []);
                promotedCount++;
            }
        }

        return (promotedCount, rejectedCount);
    }
}
