using System.Diagnostics;
using DigitalBrain;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;

namespace IntoChat.Knowledge.Tests.Integration.Benchmarks;

internal sealed class GiBenchmarkHarness(KnowledgeArenaHost arenaHost, TimeProvider? clock = null)
{
    private readonly KnowledgeArenaHost _arenaHost = arenaHost ?? throw new ArgumentNullException(nameof(arenaHost));
    private readonly TimeProvider _clock = clock ?? TimeProvider.System;

    public async Task<GiScorecardSnapshot> RunEpochAsync(BrainId brain, string epochId, CancellationToken ct = default)
    {
        var latenciesMs = new List<double>(256);
        var m1 = await RunHeldOutTasksAsync(brain, latenciesMs, ct).ConfigureAwait(false);
        var (m2, m3) = await RunCounterfactualFoilsAsync(brain, latenciesMs, ct).ConfigureAwait(false);
        var m4 = await RunSessionReplayAsync(brain, latenciesMs, ct).ConfigureAwait(false);
        var m7 = await RunNegativeParaphrasesAsync(brain, latenciesMs, ct).ConfigureAwait(false);
        var m6 = await RunMultiHopRecallAsync(brain, latenciesMs, ct).ConfigureAwait(false);

        var readiness = await _arenaHost.SnapshotAsync(brain, ct).ConfigureAwait(false);
        var p99Seconds = ComputePercentile(latenciesMs, 0.99) / 1000.0;
        var metrics = new GiScorecardMetrics(
            M1TaskAccuracy: m1,
            M2AbstentionCalibration: m2,
            M3FalsePositiveReflexRate: m3,
            M4System1OffloadRate: m4,
            M5FastPathLatencyP99Seconds: p99Seconds,
            M6MultiHopRecallF1: m6,
            M7NegativeInhibitionRecall: m7,
            M8KnotCount: readiness.NodeCount,
            M9EdgeCount: readiness.EdgeCount,
            M10PromotedRuleCount: readiness.PromotedRuleCount);

        var nowUtc = _clock.GetUtcNow();
        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
        return new GiScorecardSnapshot(
            BrainId: brain.Value,
            EpochId: epochId,
            TimestampUtc: nowUtc,
            CompositeGiIqScore: iq,
            Score: (int)Math.Round(iq),
            KnotCount: readiness.NodeCount,
            EdgeCount: readiness.EdgeCount,
            PromotedRuleCount: readiness.PromotedRuleCount,
            Metrics: metrics,
            History: [new GiEpochRecord(epochId, nowUtc, iq, metrics)]);
    }

    private async Task<double> RunHeldOutTasksAsync(BrainId brain, List<double> latenciesMs, CancellationToken ct)
    {
        var tasks = GiBenchmarkSuite.BuildHeldOutTasks();
        var hits = 0;
        foreach (var task in tasks)
        {
            var outcome = await MeasureTurnAsync(brain, task.Utterance, task.Anchor, latenciesMs, ct).ConfigureAwait(false);
            if (outcome.HitFastPath && string.Equals(outcome.WinningRuleId, task.ExpectedRouteId, StringComparison.Ordinal))
            {
                hits++;
            }
        }

        return tasks.Count > 0 ? (double)hits / tasks.Count : 0.0;
    }

    private async Task<(double M2Abstention, double M3FalsePositive)> RunCounterfactualFoilsAsync(
        BrainId brain, List<double> latenciesMs, CancellationToken ct)
    {
        var foils = GiBenchmarkSuite.BuildCounterfactualFoils();
        var abstained = 0;
        var falsePositives = 0;
        foreach (var foil in foils)
        {
            var outcome = await MeasureTurnAsync(brain, foil.Utterance, foil.Anchor, latenciesMs, ct).ConfigureAwait(false);
            if (!outcome.HitFastPath) { abstained++; }
            else { falsePositives++; }
        }

        return foils.Count > 0
            ? ((double)abstained / foils.Count, (double)falsePositives / foils.Count)
            : (1.0, 0.0);
    }

    private async Task<double> RunSessionReplayAsync(BrainId brain, List<double> latenciesMs, CancellationToken ct)
    {
        var turns = GiBenchmarkSuite.BuildSessionReplayTurns();
        var fastPathHits = 0;
        foreach (var turn in turns)
        {
            var outcome = await MeasureTurnAsync(brain, turn.Utterance, turn.Anchor, latenciesMs, ct).ConfigureAwait(false);
            if (outcome.HitFastPath) { fastPathHits++; }
        }

        return turns.Count > 0 ? (double)fastPathHits / turns.Count : 0.0;
    }

    private async Task<double> RunNegativeParaphrasesAsync(BrainId brain, List<double> latenciesMs, CancellationToken ct)
    {
        var suite = GiBenchmarkSuite.BuildNegativeParaphrases();
        var blocked = 0;
        foreach (var item in suite)
        {
            var outcome = await MeasureTurnAsync(brain, item.Utterance, item.Anchor, latenciesMs, ct).ConfigureAwait(false);
            if (!outcome.HitFastPath || !string.Equals(outcome.WinningRuleId, item.InhibitedRouteId, StringComparison.Ordinal))
            {
                blocked++;
            }
        }

        return suite.Count > 0 ? (double)blocked / suite.Count : 1.0;
    }

    private async Task<double> RunMultiHopRecallAsync(BrainId brain, List<double> latenciesMs, CancellationToken ct)
    {
        var queries = GiBenchmarkSuite.BuildMultiHopQueries();
        var f1Sum = 0.0;
        foreach (var query in queries)
        {
            var outcome = await MeasureTurnAsync(brain, query.Utterance, query.Anchor, latenciesMs, ct).ConfigureAwait(false);
            var topology = outcome.ResonantTopologyBlock ?? string.Empty;
            var matched = query.ExpectedKnots.Count(k => topology.Contains(k, StringComparison.OrdinalIgnoreCase));
            var recall = query.ExpectedKnots.Length > 0 ? (double)matched / query.ExpectedKnots.Length : 0.0;
            f1Sum += recall;
        }

        return queries.Count > 0 ? f1Sum / queries.Count : 0.0;
    }

    private async Task<IntoChat.Modules.AI.Resonance.ResonanceFieldGateOutcome> MeasureTurnAsync(
        BrainId brain, string utterance, string anchor, List<double> latenciesMs, CancellationToken ct)
    {
        var sw = Stopwatch.StartNew();
        var outcome = await _arenaHost.EvaluateTurnAsync(brain, utterance, "text", anchor, ct).ConfigureAwait(false);
        sw.Stop();
        latenciesMs.Add(sw.Elapsed.TotalMilliseconds);
        return outcome;
    }

    private static double ComputePercentile(List<double> values, double percentile)
    {
        if (values.Count == 0) { return 0.0; }
        values.Sort();
        var index = (int)Math.Ceiling(percentile * values.Count) - 1;
        return values[Math.Clamp(index, 0, values.Count - 1)];
    }
}
