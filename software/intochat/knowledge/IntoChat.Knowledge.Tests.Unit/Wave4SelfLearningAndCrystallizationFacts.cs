using IntoChat.Graph;
using Xunit;

namespace IntoChat.Knowledge.Tests.Unit;

public sealed class Wave4SelfLearningAndCrystallizationFacts
{
    [Fact]
    public void UngatedLlmSelfPraiseIsRejectedWithZeroWeightDelta()
    {
        var arena = new ResonanceArena();
        arena.UpsertSynapse("cue:deploy", "rule:deploy-prod", 0.40f);
        var before = arena.GetEdgeWeight("cue:deploy", "rule:deploy-prod");

        var traces = new[]
        {
            new EligibilityTrace("cue:deploy", "rule:deploy-prod", 0.95f, 0.90f, HopDistance: 0),
        };
        var reward = new VerificationReward(
            Value: 1.0f,
            Source: VerificationRewardSource.UngatedLlmSelfPraise,
            Reason: "Model claimed success without oracle");

        var result = ThreeFactorPlasticity.ApplyVerificationOutcome(arena, traces, reward);

        Assert.False(result.Applied);
        Assert.Equal(0, result.UpdatedEdges);
        Assert.Equal(0, result.CounterfactualInhibitionsWritten);
        Assert.Equal(0f, result.TotalWeightDelta);
        Assert.NotNull(result.RejectionReason);
        Assert.Equal(before, arena.GetEdgeWeight("cue:deploy", "rule:deploy-prod"));
    }

    [Fact]
    public void SingleNegativeVerificationHardVetoes32AdversarialRetriesAcrossTwoModels()
    {
        var arena = new ResonanceArena();
        const string deadEndRoute = "route:unsafe-drop-table";
        const string anchor = "anchor:prod-db";
        arena.UpsertSynapse(anchor, deadEndRoute, 0.85f);

        var traces = new[]
        {
            new EligibilityTrace("cue:drop", deadEndRoute, 0.92f, 0.88f, HopDistance: 0),
            new EligibilityTrace("cue:schema", deadEndRoute, 0.80f, 0.85f, HopDistance: 1),
        };
        var penalty = new VerificationReward(
            Value: -1.0f,
            Source: VerificationRewardSource.ToolExecutionGate,
            Reason: "SQL destructive command blocked by safety gate",
            DeadEndRouteId: deadEndRoute);

        var update = ThreeFactorPlasticity.ApplyVerificationOutcome(
            arena, traces, penalty, anchorKnotIds: [anchor]);

        Assert.True(update.Applied);
        Assert.True(update.CounterfactualInhibitionsWritten >= 3);

        string[] modelIds = ["model:gpt-5-mini", "model:claude-sonnet-4"];
        var repeatFailures = 0;
        const int totalRetries = 32;

        for (var i = 0; i < totalRetries; i++)
        {
            var modelId = modelIds[i % modelIds.Length];
            var paraphrasedCues = new[] { modelId, $"paraphrase:{i}", anchor };
            var vetoed = ThreeFactorPlasticity.IsHardVetoed(arena, paraphrasedCues, deadEndRoute);
            if (!vetoed) { repeatFailures++; }
        }

        var repeatFailureRate = (double)repeatFailures / totalRetries;
        Assert.Equal(0.00, repeatFailureRate);
    }

    [Fact]
    public void SkillCrystallizerSynthesizesFiveSkillsAndAchievesM2AndM4Targets()
    {
        var arena = new ResonanceArena();
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 15, 12, 0, 0, TimeSpan.Zero));
        var crystallizer = new SkillCrystallizer(clock);
        var episodes = BuildTenVerifiedEpisodes();

        var artifacts = crystallizer.Crystallize(arena, episodes, minEpisodes: 2);

        Assert.True(artifacts.Count >= 5);
        foreach (var skill in artifacts)
        {
            Assert.Contains("Brain.On<", skill.CSharpScriptSource, StringComparison.Ordinal);
            Assert.Contains("Feature:", skill.GherkinFeatureSpec, StringComparison.Ordinal);
            Assert.Contains("Scenario:", skill.GherkinFeatureSpec, StringComparison.Ordinal);
            Assert.Equal(clock.GetUtcNow(), skill.CrystallizedAtUtc);
            Assert.True(arena.Rules.ContainsKey(skill.RuleId));
        }

        var (offloadRate, tokenReduction) = SimulateMixedFiftyTurnSession(arena, artifacts);
        Assert.True(offloadRate >= 0.80, $"Expected M2 >= 0.80, got {offloadRate:F3}");
        Assert.True(tokenReduction >= 0.75, $"Expected M4 >= 0.75, got {tokenReduction:F3}");
    }

    private static List<VerifiedSystem2Episode> BuildTenVerifiedEpisodes()
    {
        var specs = new (string Intent, string Signal, string Cue, string Reply)[]
        {
            ("deploy-staging", "DeployStagingSignal", "cue:deploy-staging", "Staging deploy queued."),
            ("check-health", "CheckHealthSignal", "cue:check-health", "All cluster nodes healthy."),
            ("rotate-keys", "RotateKeysSignal", "cue:rotate-keys", "Key rotation scheduled."),
            ("flush-cache", "FlushCacheSignal", "cue:flush-cache", "Edge cache flushed."),
            ("export-audit", "ExportAuditSignal", "cue:export-audit", "Audit bundle exported."),
        };

        var list = new List<VerifiedSystem2Episode>(10);
        for (var i = 0; i < specs.Length; i++)
        {
            var s = specs[i];
            for (var copy = 1; copy <= 2; copy++)
            {
                list.Add(new VerifiedSystem2Episode(
                    EpisodeId: $"ep-{i}-{copy}",
                    IntentKey: s.Intent,
                    SignalTypeName: s.Signal,
                    CueKnotIds: [s.Cue, $"anchor:{s.Intent}"],
                    GroundedReplyTemplate: s.Reply,
                    Reward: new VerificationReward(0.95f, VerificationRewardSource.BuildTestOracle),
                    System2TokensConsumed: 1200));
            }
        }

        return list;
    }

    private static (double OffloadRate, double TokenReduction) SimulateMixedFiftyTurnSession(
        ResonanceArena arena,
        IReadOnlyList<CrystallizedSkillArtifact> artifacts)
    {
        const int totalTurns = 50;
        const int baselineTokensPerTurn = 1200;
        const int system1TokensPerTurn = 40;
        var system1Hits = 0;
        var totalTokens = 0;

        for (var turn = 0; turn < totalTurns; turn++)
        {
            // 42 known-intent turns + 8 novel System-2 turns = 84% offload
            if (turn < 42)
            {
                var skill = artifacts[turn % artifacts.Count];
                var cue = skill.TriggerCueKnotIds[0];
                var hasReflex = arena.GetEdgeWeight(cue, skill.RuleId) >= 0.50f
                    && !ThreeFactorPlasticity.IsHardVetoed(arena, skill.TriggerCueKnotIds, skill.RuleId);
                if (hasReflex)
                {
                    system1Hits++;
                    totalTokens += system1TokensPerTurn;
                    continue;
                }
            }

            totalTokens += baselineTokensPerTurn;
        }

        var baselineTotal = totalTurns * baselineTokensPerTurn;
        var offloadRate = (double)system1Hits / totalTurns;
        var tokenReduction = 1.0 - ((double)totalTokens / baselineTotal);
        return (offloadRate, tokenReduction);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        public override DateTimeOffset GetUtcNow() => utcNow;
    }
}
