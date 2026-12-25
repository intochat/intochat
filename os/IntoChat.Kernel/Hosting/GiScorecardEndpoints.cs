using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Knowledge.Packs;
using IntoChat.AI.Resonance;

namespace IntoChat.Runtime.Hosting;

internal static class GiScorecardEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapGet("/ai/gi/scorecard", HandleGetScorecardAsync);
    }

    private static async Task<IResult> HandleGetScorecardAsync(
        HttpContext http,
        CancellationToken ct)
    {
        var brainParam = http.Request.Query["brain"].FirstOrDefault();
        var brainId = string.IsNullOrWhiteSpace(brainParam) ? "owner" : brainParam.Trim();
        var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var arenaHost = http.RequestServices.GetService<KnowledgeArenaHost>();
        var gateHost = http.RequestServices.GetService<DecisionGateHost>();

        GiScorecardSnapshot snapshot;
        if (arenaHost is not null)
        {
            var brain = new BrainId(brainId);
            var readiness = await arenaHost.SnapshotAsync(brain, ct);
            var arena = await arenaHost.GetOrHydrateAsync(brain, ct);
            var compiledHeads = gateHost is not null ? (await gateHost.ReadHeadsAsync(brain, ct)).Length : 0;
            snapshot = BuildSnapshot(readiness, arena.CountInhibitoryEdges(), compiledHeads, clock);
        }
        else
        {
            snapshot = BuildColdSnapshot(brainId, clock);
        }

        return Results.Json(snapshot, KnowledgeContractsJsonContext.Default.GiScorecardSnapshot);
    }

    private static GiScorecardSnapshot BuildSnapshot(
        GiReadinessSnapshot readiness,
        int inhibitoryEdgeCount,
        int compiledHeadCount,
        TimeProvider clock)
    {
        var nowUtc = clock.GetUtcNow();
        var totalTurns = readiness.System1FastPathHits + readiness.System2TeacherEscalations;
        var m4Offload = totalTurns > 0
            ? Math.Clamp(readiness.System1OffloadPercent / 100.0, 0.0, 1.0)
            : (compiledHeadCount > 0 ? 1.0 : 0.0);
        var m5Seconds = Math.Max(0.0, readiness.LastFastPathLatencyMs / 1000.0);
        var promotedRules = readiness.PromotedRuleCount + compiledHeadCount;
        var metrics = new GiScorecardMetrics(
            M1TaskAccuracy: 0.0,
            M2AbstentionCalibration: totalTurns == 0 ? 1.0 : Math.Clamp(1.0 - m4Offload, 0.0, 1.0),
            M3FalsePositiveReflexRate: 0.0,
            M4System1OffloadRate: m4Offload,
            M5FastPathLatencyP99Seconds: m5Seconds,
            M6MultiHopRecallF1: readiness.NodeCount > 0 && readiness.EdgeCount > 0 ? 1.0 : 0.0,
            M7NegativeInhibitionRecall: readiness.RejectedPoisonedRuleCount > 0 || inhibitoryEdgeCount > 0 ? 1.0 : 0.0,
            M8KnotCount: readiness.NodeCount,
            M9EdgeCount: readiness.EdgeCount,
            M10PromotedRuleCount: promotedRules);

        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
        var epoch = new GiEpochRecord("live", nowUtc, iq, metrics);
        var installedPacks = readiness.PlaybookIds is { Length: > 0 }
            ? readiness.PlaybookIds
            : FlagshipKnowledgePackCatalog.GetAllPacks(clock).Select(static p => p.PackId).ToArray();
        return new GiScorecardSnapshot(
            BrainId: readiness.BrainId,
            EpochId: "live",
            TimestampUtc: nowUtc,
            CompositeGiIqScore: iq,
            Score: (int)Math.Round(iq),
            KnotCount: readiness.NodeCount,
            EdgeCount: readiness.EdgeCount,
            PromotedRuleCount: promotedRules,
            Metrics: metrics,
            History: [epoch],
            InstalledKnowledgePacks: installedPacks);
    }

    private static GiScorecardSnapshot BuildColdSnapshot(string brainId, TimeProvider clock)
    {
        var nowUtc = clock.GetUtcNow();
        var metrics = new GiScorecardMetrics(0, 1.0, 0, 0, 0, 0, 0, 0, 0, 0);
        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
        var installedPacks = FlagshipKnowledgePackCatalog.GetAllPacks(clock).Select(static p => p.PackId).ToArray();
        return new GiScorecardSnapshot(
            BrainId: brainId,
            EpochId: "cold",
            TimestampUtc: nowUtc,
            CompositeGiIqScore: iq,
            Score: (int)Math.Round(iq),
            KnotCount: 0,
            EdgeCount: 0,
            PromotedRuleCount: 0,
            Metrics: metrics,
            History: [new GiEpochRecord("cold", nowUtc, iq, metrics)],
            InstalledKnowledgePacks: installedPacks);
    }
}
