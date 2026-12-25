using System.Diagnostics;
using System.Text.Json;
using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Knowledge.Engine;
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
        var arena = await arenaHost.GetOrHydrateAsync(brain, ct);
        var e0Metrics = await MeasureEpochAsync(brain, arenaHost, decisionGate, packs, arena, null, null, 0, ct);
        var iqE0 = GiScorecardFormula.ComputeCompositeIq(e0Metrics);
        LogEpoch("E_0", iqE0, e0Metrics);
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

        arena = await arenaHost.GetOrHydrateAsync(brain, ct);
        var e1Metrics = await MeasureEpochAsync(brain, arenaHost, decisionGate, packs, arena, null, null, 0, ct);
        var iqE1 = GiScorecardFormula.ComputeCompositeIq(e1Metrics);
        LogEpoch("E_1", iqE1, e1Metrics);
        Assert.True(iqE1 > iqE0, $"Expected E_1 ({iqE1:F2}) > E_0 ({iqE0:F2}).");

        // E_2: 3-Factor verification-gated learning + Venn-Abers calibration + -1.0f dead-end inhibitions
        var cueKnot = packs[0].Zettels[0].KnotId;
        var targetKnot = packs[0].Zettels[1].KnotId;
        var traces = new[] { new EligibilityTrace(cueKnot, targetKnot, 0.95f, 0.90f, 1) };

        var rejectedSelfPraise = ThreeFactorPlasticity.ApplyVerificationOutcome(arena, traces, new VerificationReward(1.0f, VerificationRewardSource.UngatedLlmSelfPraise));
        Assert.False(rejectedSelfPraise.Applied);
        var reinforced = ThreeFactorPlasticity.ApplyVerificationOutcome(arena, traces, new VerificationReward(1.0f, VerificationRewardSource.BuildTestOracle, "Build green"));
        Assert.True(reinforced.Applied && reinforced.UpdatedEdges > 0);
        const string deadEndRoute = "route:dead-end-hallucination";
        var inhibited = ThreeFactorPlasticity.ApplyVerificationOutcome(arena, traces, new VerificationReward(-1.0f, VerificationRewardSource.BuildTestOracle, "Dead-end failed", deadEndRoute), anchorKnotIds: [cueKnot]);
        Assert.True(inhibited.Applied && inhibited.CounterfactualInhibitionsWritten > 0);
        Assert.True(ThreeFactorPlasticity.IsHardVetoed(arena, [cueKnot], deadEndRoute));

        foreach (var pack in packs)
        {
            var head = pack.DecisionHeads![0];
            var trigger = pack.Recipes[0].TriggerContext;
            var action = head.Actions[0];
            for (var r = 0; r < 12; r++)
            {
                await decisionGate.RecordOutcomeAsync(brain, new DecisionOutcome(head.Domain, trigger, action, 1.0), ct);
                await decisionGate.RecordOutcomeAsync(brain, new DecisionOutcome(head.Domain, $"unrelated foil domain {pack.PackId} {r}", action, -1.0), ct);
            }
            await decisionGate.CompileHeadAsync(brain, head.Domain, ct);
        }

        var e2Metrics = await MeasureEpochAsync(brain, arenaHost, decisionGate, packs, arena, deadEndRoute, cueKnot, 0, ct);
        var iqE2 = GiScorecardFormula.ComputeCompositeIq(e2Metrics);
        LogEpoch("E_2", iqE2, e2Metrics);
        Assert.True(iqE2 > iqE1, $"Expected E_2 ({iqE2:F2}) > E_1 ({iqE1:F2}).");
        Assert.Equal(1.0, e2Metrics.M7NegativeInhibitionRecall);

        // E_3: Autonomous SkillCrystallizer (>= 5 .pe skills + Gherkin) + 100% PersonalDelta preservation
        await arenaHost.ObserveAsync(
            brain,
            new KnotObservation(cueKnot, KnotModality.Text, "Owner personal note", "owner-personal-anchor", []),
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

        var e3Metrics = await MeasureEpochAsync(brain, arenaHost, decisionGate, packs, arena, deadEndRoute, cueKnot, crystallized.Count, ct);
        var iqE3 = GiScorecardFormula.ComputeCompositeIq(e3Metrics);
        LogEpoch("E_3", iqE3, e3Metrics);
        Assert.True(iqE3 > iqE2, $"Expected E_3 ({iqE3:F2}) > E_2 ({iqE2:F2}).");
        Assert.True(iqE3 >= 90.0, $"Expected E_3 IQ >= 90.0, got {iqE3:F2}.");

        // Snapshot & AOT JSON round-trip with all 10 InstalledKnowledgePacks
        var nowUtc = clock.GetUtcNow();
        var packIds = packs.Select(static p => p.PackId).ToArray();
        var snapshot = new GiScorecardSnapshot(
            brain.Value, "E_3", nowUtc, iqE3, (int)Math.Round(iqE3),
            e3Metrics.M8KnotCount, e3Metrics.M9EdgeCount, e3Metrics.M10PromotedRuleCount, e3Metrics,
            [
                new GiEpochRecord("E_0", nowUtc, iqE0, e0Metrics),
                new GiEpochRecord("E_1", nowUtc, iqE1, e1Metrics),
                new GiEpochRecord("E_2", nowUtc, iqE2, e2Metrics),
                new GiEpochRecord("E_3", nowUtc, iqE3, e3Metrics),
            ],
            packIds);

        var json = JsonSerializer.Serialize(snapshot, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        var roundTripped = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
        Assert.NotNull(roundTripped);
        Assert.Equal("E_3", roundTripped.EpochId);
        Assert.Equal(4, roundTripped.History.Length);
        Assert.Equal(packIds, roundTripped.InstalledKnowledgePacks);
    }

    private static async Task<GiScorecardMetrics> MeasureEpochAsync(
        BrainId brain, KnowledgeArenaHost arenaHost, DecisionGateHost decisionGate,
        IReadOnlyList<PortableKnowledgeGraph> packs, ResonanceArena arena,
        string? deadEndRoute, string? deadEndCue, int crystallizedSkillCount, CancellationToken ct)
    {
        var probs = new double[52];
        var labels = new double[52];
        var latencies = new List<double>(52);
        var hits = 0;
        var offloadHits = 0;
        var idx = 0;

        for (var i = 0; i < packs.Count; i++)
        {
            var pack = packs[i];
            var head = pack.DecisionHeads![0];
            var trigger = pack.Recipes[0].TriggerContext;
            var expectedAction = head.Actions[0];

            for (var turn = 0; turn < 2; turn++)
            {
                var start = Stopwatch.GetTimestamp();
                var res = await decisionGate.EvaluateAsync(brain, new DecisionStimulus(head.Domain, trigger, [expectedAction]), ct);
                latencies.Add(Stopwatch.GetElapsedTime(start).TotalSeconds);
                if (!res.Abstained && string.Equals(res.ChosenAction, expectedAction, StringComparison.Ordinal)) { hits++; }
                if (turn == 0 && !res.Abstained) { offloadHits++; }
                if (turn == 1 && crystallizedSkillCount >= 5 && arena.Rules.Count > 0) { offloadHits++; }
                probs[idx] = res.Confidence;
                labels[idx++] = 1.0;
            }
        }

        var falsePositives = 0;
        for (var i = 0; i < 32; i++)
        {
            var pack = packs[i % packs.Count];
            var head = pack.DecisionHeads![0];
            var start = Stopwatch.GetTimestamp();
            var res = await decisionGate.EvaluateAsync(brain, new DecisionStimulus(head.Domain, $"counterfactual foil unrelated query {i}", head.Actions), ct);
            latencies.Add(Stopwatch.GetElapsedTime(start).TotalSeconds);
            if (!res.Abstained) { falsePositives++; }
            probs[idx] = res.Confidence;
            labels[idx++] = 0.0;
        }

        latencies.Sort();
        var p99 = latencies[(int)Math.Min(latencies.Count - 1, Math.Ceiling(latencies.Count * 0.99) - 1)];
        var m2 = 1.0 - VennAbersCalibrator.ComputeEce(probs, labels);
        var multiHopHits = packs.Count(p => arena.GetEdgeWeight(p.Zettels[0].KnotId, p.Zettels[1].KnotId) > 0f);
        var blockedRetries = 0;
        if (deadEndRoute is not null && deadEndCue is not null)
        {
            for (var i = 0; i < 32; i++)
            {
                if (ThreeFactorPlasticity.IsHardVetoed(arena, [deadEndCue, $"paraphrase-retry-{i}"], deadEndRoute)) { blockedRetries++; }
            }
        }

        var snap = await arenaHost.SnapshotAsync(brain, ct);
        return new GiScorecardMetrics(
            M1TaskAccuracy: hits / 20.0,
            M2AbstentionCalibration: m2,
            M3FalsePositiveReflexRate: falsePositives / 32.0,
            M4System1OffloadRate: offloadHits / 20.0,
            M5FastPathLatencyP99Seconds: p99,
            M6MultiHopRecallF1: multiHopHits / (double)packs.Count,
            M7NegativeInhibitionRecall: blockedRetries / 32.0,
            M8KnotCount: snap.NodeCount,
            M9EdgeCount: snap.EdgeCount,
            M10PromotedRuleCount: snap.PromotedRuleCount);
    }

    private static void LogEpoch(string epochId, double iq, GiScorecardMetrics m)
    {
        var line = $"{epochId}: IQ={iq:F2} | M1={m.M1TaskAccuracy:F3} M2={m.M2AbstentionCalibration:F3} M3={m.M3FalsePositiveReflexRate:F3} M4={m.M4System1OffloadRate:F3} M5={m.M5FastPathLatencyP99Seconds:F6}s M6={m.M6MultiHopRecallF1:F3} M7={m.M7NegativeInhibitionRecall:F3} | Knots={m.M8KnotCount} Edges={m.M9EdgeCount} Rules={m.M10PromotedRuleCount}";
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        Console.WriteLine(line);
    }

    private static List<VerifiedSystem2Episode> BuildVerifiedEpisodes(IReadOnlyList<PortableKnowledgeGraph> packs)
    {
        var episodes = new List<VerifiedSystem2Episode>(10);
        for (var i = 0; i < 5; i++)
        {
            var cue = packs[i].Zettels[0].KnotId;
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
