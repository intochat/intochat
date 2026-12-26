using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Models;

namespace IntoChat.Runtime.Hosting;

internal static class GiScorecardEndpoints
{
    public static void Map(WebApplication app)
    {
        ArgumentNullException.ThrowIfNull(app);
        _ = app.MapGet("/ai/gi/scorecard", HandleGetScorecardAsync);
    }

    private static Task<IResult> HandleGetScorecardAsync(
        HttpContext http,
        CancellationToken ct)
    {
        var brainParam = http.Request.Query["brain"].FirstOrDefault();
        var brainId = string.IsNullOrWhiteSpace(brainParam) ? "owner" : brainParam.Trim();
        var clock = http.RequestServices.GetService<TimeProvider>() ?? TimeProvider.System;
        var snapshot = BuildColdSnapshot(brainId, clock);
        return Task.FromResult(Results.Json(snapshot, GiScorecardJsonContext.Default.GiScorecardSnapshot));
    }

    private static GiScorecardSnapshot BuildColdSnapshot(string brainId, TimeProvider clock)
    {
        var nowUtc = clock.GetUtcNow();
        var metrics = new GiScorecardMetrics(0, 1.0, 0, 0, 0, 0, 0, 0, 0, 0);
        var iq = GiScorecardFormula.ComputeCompositeIq(metrics);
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
            InstalledKnowledgePacks: []);
    }
}
