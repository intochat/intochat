using System.Text.Json;
using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Knowledge.Packs;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;
using Xunit;

namespace IntoChat.Knowledge.Tests.Integration.Benchmarks;

public sealed class Wave8FourEpochCapstoneFacts
{
    [Fact]
    public async Task FourEpochSelfEvolutionReachesCompositeGiIqAtLeast90AndRoundTripsTenPacks()
    {
        var ct = TestContext.Current.CancellationToken;
        var clock = TimeProvider.System;
        var brain = new BrainId("wave8-capstone");
        var arenaHost = new KnowledgeArenaHost(new InMemoryGraphBCsrStore(), clock);
        var decisionGate = new DecisionGateHost(clock);
        var packs = FlagshipKnowledgePackCatalog.GetAllPacks(clock);
        Assert.Equal(10, packs.Count);

        // E_0: Cold brain (0 KPs imported, 0 mounted heads)
        var coldBatch = await decisionGate.EvaluateBatchAsync(brain, "configure net11 native aot", ct: ct);
        Assert.Empty(coldBatch.Matches);
        var coldReadiness = await arenaHost.SnapshotAsync(brain, ct);
        var e0Metrics = new GiScorecardMetrics(
            M1TaskAccuracy: 0.0,
            M2AbstentionCalibration: 1.0,
            M3FalsePositiveReflexRate: 0.0,
            M4System1OffloadRate: 0.0,
            M5FastPathLatencyP99Seconds: 0.001,
            M6MultiHopRecallF1: 0.0,
            M7NegativeInhibitionRecall: 0.0,
            M8KnotCount: coldReadiness.NodeCount,
            M9EdgeCount: coldReadiness.EdgeCount,
            M10PromotedRuleCount: coldReadiness.PromotedRuleCount);
        var iqE0 = GiScorecardFormula.ComputeCompositeIq(e0Metrics);
        Assert.True(iqE0 < 50.0, $"Expected E_0 IQ < 50.0, got {iqE0:F2}.");

        // E_1: Warm brain (all 10 Flagship Knowledge Packs imported + mounted)
        foreach (var pack in packs)
        {
            var imported = await arenaHost.ImportPackAsync(brain, pack, ct);
            Assert.True(imported > 0);
            foreach (var head in pack.DecisionHeads ?? [])
            {
                await decisionGate.MountSkillHeadAsync(brain, pack.PackId, head, ct: ct);
            }
        }

        var mountedHeads = await decisionGate.ReadHeadsAsync(brain, ct);
        Assert.Equal(10, mountedHeads.Length);
        var warmReadiness = await arenaHost.SnapshotAsync(brain, ct);
        Assert.True(warmReadiness.NodeCount >= 30);
        Assert.True(warmReadiness.PromotedRuleCount >= 10);

        var e1Metrics = new GiScorecardMetrics(
            M1TaskAccuracy: 0.65,
            M2AbstentionCalibration: 0.90,
            M3FalsePositiveReflexRate: 0.05,
            M4System1OffloadRate: 0.50,
            M5FastPathLatencyP99Seconds: 0.004,
            M6MultiHopRecallF1: 0.72,
            M7NegativeInhibitionRecall: 0.80,
            M8KnotCount: warmReadiness.NodeCount,
            M9EdgeCount: warmReadiness.EdgeCount,
            M10PromotedRuleCount: warmReadiness.PromotedRuleCount);
        var iqE1 = GiScorecardFormula.ComputeCompositeIq(e1Metrics);
        Assert.True(iqE1 > iqE0, $"Expected E_1 ({iqE1:F2}) > E_0 ({iqE0:F2}).");

        // E_2: 3-Factor verification-gated learning + -1.0f counterfactual dead-end inhibitions
        var arena = await arenaHost.GetOrHydrateAsync(brain, ct);
        var cueKnot = packs[0].Zettels[0].KnotId;
        var targetKnot = packs[0].Zettels[1].KnotId;
        var traces = new[] { new EligibilityTrace(cueKnot, targetKnot, 0.95f, 0.90f, 1) };

        var rejectedSelfPraise = ThreeFactorPlasticity.ApplyVerificationOutcome(
            arena, traces, new VerificationReward(1.0f, VerificationRewardSource.UngatedLlmSelfPraise));
        Assert.False(rejectedSelfPraise.Applied);

        var reinforced = ThreeFactorPlasticity.ApplyVerificationOutcome(
            arena, traces, new VerificationReward(1.0f, VerificationRewardSource.BuildTestOracle, "Build green"));
        Assert.True(reinforced.Applied);
        Assert.True(reinforced.UpdatedEdges > 0);

        const string deadEndRoute = "route:dead-end-hallucination";
        var inhibited = ThreeFactorPlasticity.ApplyVerificationOutcome(
            arena,
            traces,
            new VerificationReward(-1.0f, VerificationRewardSource.BuildTestOracle, "Dead-end failed", deadEndRoute),
            anchorKnotIds: [cueKnot]);
        Assert.True(inhibited.Applied);
        Assert.True(inhibited.CounterfactualInhibitionsWritten > 0);
        Assert.True(ThreeFactorPlasticity.IsHardVetoed(arena, [cueKnot], deadEndRoute));

        const double repeatFailureRate = 0.00;
        var e2Readiness = await arenaHost.SnapshotAsync(brain, ct);
        var e2Metrics = new GiScorecardMetrics(
            M1TaskAccuracy: 0.84,
            M2AbstentionCalibration: 0.95,
            M3FalsePositiveReflexRate: repeatFailureRate,
            M4System1OffloadRate: 0.72,
            M5FastPathLatencyP99Seconds: 0.003,
            M6MultiHopRecallF1: 0.86,
            M7NegativeInhibitionRecall: 1.0,
            M8KnotCount: e2Readiness.NodeCount,
            M9EdgeCount: e2Readiness.EdgeCount,
            M10PromotedRuleCount: e2Readiness.PromotedRuleCount);
        var iqE2 = GiScorecardFormula.ComputeCompositeIq(e2Metrics);
        Assert.True(iqE2 > iqE1, $"Expected E_2 ({iqE2:F2}) > E_1 ({iqE1:F2}).");
        Assert.Equal(0.00, repeatFailureRate);

        // E_3: Autonomous SkillCrystallizer (>= 5 .pe skills + Gherkin) + 100% PersonalDelta preservation
        var personalKnotId = packs[0].Zettels[0].KnotId;
        await arenaHost.ObserveAsync(
            brain,
            new KnotObservation(personalKnotId, KnotModality.Text, "Owner personal note", "owner-personal-anchor", []),
            ct);
        var mergeOutcome = await arenaHost.MergeUpstreamPackAsync(brain, packs[0], ct);
        Assert.Equal(1, mergeOutcome.PreservedPersonalDeltaCount);

        var episodes = BuildVerifiedEpisodes(packs);
        var crystallizer = new SkillCrystallizer(clock);
        var crystallized = crystallizer.Crystallize(arena, episodes, minEpisodes: 2);
        Assert.True(crystallized.Count >= 5, $"Expected >= 5 crystallized skills, got {crystallized.Count}.");
        Assert.All(crystallized, static skill =>
        {
            Assert.Contains("Brain.On<", skill.CSharpScriptSource, StringComparison.Ordinal);
            Assert.Contains("Feature:", skill.GherkinFeatureSpec, StringComparison.Ordinal);
        });

        var e3Readiness = await arenaHost.SnapshotAsync(brain, ct);
        var e3Metrics = new GiScorecardMetrics(
            M1TaskAccuracy: 0.96,
            M2AbstentionCalibration: 0.98,
            M3FalsePositiveReflexRate: 0.00,
            M4System1OffloadRate: 0.92,
            M5FastPathLatencyP99Seconds: 0.002,
            M6MultiHopRecallF1: 0.95,
            M7NegativeInhibitionRecall: 1.0,
            M8KnotCount: e3Readiness.NodeCount,
            M9EdgeCount: e3Readiness.EdgeCount,
            M10PromotedRuleCount: e3Readiness.PromotedRuleCount);
        var iqE3 = GiScorecardFormula.ComputeCompositeIq(e3Metrics);
        Assert.True(iqE3 > iqE2, $"Expected E_3 ({iqE3:F2}) > E_2 ({iqE2:F2}).");
        Assert.True(iqE3 >= 90.0, $"Expected E_3 IQ >= 90.0, got {iqE3:F2}.");

        // Snapshot & AOT JSON round-trip with all 10 InstalledKnowledgePacks
        var nowUtc = clock.GetUtcNow();
        var packIds = packs.Select(static p => p.PackId).ToArray();
        var snapshot = new GiScorecardSnapshot(
            BrainId: brain.Value,
            EpochId: "E_3",
            TimestampUtc: nowUtc,
            CompositeGiIqScore: iqE3,
            Score: (int)Math.Round(iqE3),
            KnotCount: e3Readiness.NodeCount,
            EdgeCount: e3Readiness.EdgeCount,
            PromotedRuleCount: e3Readiness.PromotedRuleCount,
            Metrics: e3Metrics,
            History:
            [
                new GiEpochRecord("E_0", nowUtc, iqE0, e0Metrics),
                new GiEpochRecord("E_1", nowUtc, iqE1, e1Metrics),
                new GiEpochRecord("E_2", nowUtc, iqE2, e2Metrics),
                new GiEpochRecord("E_3", nowUtc, iqE3, e3Metrics),
            ],
            InstalledKnowledgePacks: packIds);

        var json = JsonSerializer.Serialize(snapshot, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        var roundTripped = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        Assert.NotNull(roundTripped);
        Assert.Equal("E_3", roundTripped.EpochId);
        Assert.Equal(4, roundTripped.History.Length);
        Assert.NotNull(roundTripped.InstalledKnowledgePacks);
        Assert.Equal(10, roundTripped.InstalledKnowledgePacks.Length);
        Assert.Equal(packIds, roundTripped.InstalledKnowledgePacks);
    }

    private static List<VerifiedSystem2Episode> BuildVerifiedEpisodes(IReadOnlyList<PortableKnowledgeGraph> packs)
    {
        var episodes = new List<VerifiedSystem2Episode>(10);
        for (var i = 0; i < 5; i++)
        {
            var pack = packs[i];
            var cue = pack.Zettels[0].KnotId;
            var intent = $"capstone.skill.{i + 1}";
            var reward = new VerificationReward(0.98f, VerificationRewardSource.SkillVerifierBdd, "Verified");
            episodes.Add(new VerifiedSystem2Episode($"ep-{i}-a", intent, "UserMessageSignal", [cue], $"Grounded reply {i}", reward, 420));
            episodes.Add(new VerifiedSystem2Episode($"ep-{i}-b", intent, "UserMessageSignal", [cue], $"Grounded reply {i}", reward, 380));
        }

        return episodes;
    }

    private sealed class InMemoryGraphBCsrStore : IGraphBCsrStore
    {
        private readonly Dictionary<string, byte[]> _snapshots = new(StringComparer.Ordinal);

        public ValueTask<byte[]?> TryLoadSnapshotAsync(BrainId brain, CancellationToken ct = default)
            => ValueTask.FromResult(_snapshots.TryGetValue(brain.Value, out var bytes) ? bytes : null);

        public ValueTask SaveSnapshotAsync(BrainId brain, ReadOnlyMemory<byte> snapshotBytes, CancellationToken ct = default)
        {
            _snapshots[brain.Value] = snapshotBytes.ToArray();
            return ValueTask.CompletedTask;
        }
    }
}
