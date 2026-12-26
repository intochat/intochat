using IntoChat.Sdk.AI.Agents;
using IntoChat.Sdk.AI.Audio;
using IntoChat.Sdk.AI.Models;
using System.Text.Json.Serialization;

namespace IntoChat.Sdk.AI.Knowledge;

[GenerateSerializer, Alias("gi.scorecard.metrics")]
public sealed record GiScorecardMetrics(
    [property: Id(0)] double M1TaskAccuracy,
    [property: Id(1)] double M2AbstentionCalibration,
    [property: Id(2)] double M3FalsePositiveReflexRate,
    [property: Id(3)] double M4System1OffloadRate,
    [property: Id(4)] double M5FastPathLatencyP99Seconds,
    [property: Id(5)] double M6MultiHopRecallF1,
    [property: Id(6)] double M7NegativeInhibitionRecall,
    [property: Id(7)] int M8KnotCount,
    [property: Id(8)] int M9EdgeCount,
    [property: Id(9)] int M10PromotedRuleCount)
{
    public GiScorecardMetrics() : this(0, 0, 0, 0, 0, 0, 0, 0, 0, 0) { }
}

[GenerateSerializer, Alias("gi.scorecard.epoch")]
public sealed record GiEpochRecord(
    [property: Id(0)] string EpochId,
    [property: Id(1)] DateTimeOffset TimestampUtc,
    [property: Id(2)] double CompositeGiIqScore,
    [property: Id(3)] GiScorecardMetrics Metrics)
{
    public GiEpochRecord() : this("", default, 0, new GiScorecardMetrics()) { }
}

[GenerateSerializer, Alias("gi.scorecard.snapshot")]
public sealed record GiScorecardSnapshot(
    [property: Id(0)] string BrainId,
    [property: Id(1)] string EpochId,
    [property: Id(2)] DateTimeOffset TimestampUtc,
    [property: Id(3)] double CompositeGiIqScore,
    [property: Id(4), JsonPropertyName("score")] int Score,
    [property: Id(5), JsonPropertyName("knotCount")] int KnotCount,
    [property: Id(6)] int EdgeCount,
    [property: Id(7)] int PromotedRuleCount,
    [property: Id(8)] GiScorecardMetrics Metrics,
    [property: Id(9)] GiEpochRecord[] History,
    [property: Id(10)] string[]? InstalledKnowledgePacks = null)
{
    public GiScorecardSnapshot()
        : this("", "E_0", default, 0, 0, 0, 0, 0, new GiScorecardMetrics(), [], []) { }
}

public static class GiScorecardFormula
{
    public static double ComputeCompositeIq(GiScorecardMetrics metrics)
    {
        ArgumentNullException.ThrowIfNull(metrics);
        var m1 = Math.Clamp(metrics.M1TaskAccuracy, 0.0, 1.0);
        var m2 = Math.Clamp(metrics.M2AbstentionCalibration, 0.0, 1.0);
        var m3 = Math.Clamp(metrics.M3FalsePositiveReflexRate, 0.0, 1.0);
        var m4 = Math.Clamp(metrics.M4System1OffloadRate, 0.0, 1.0);
        var m5Penalty = Math.Min(1.0, 10.0 * Math.Max(0.0, metrics.M5FastPathLatencyP99Seconds));
        var m6 = Math.Clamp(metrics.M6MultiHopRecallF1, 0.0, 1.0);

        var raw = 100.0 * (
            (0.30 * m1) +
            (0.20 * m2) +
            (0.15 * (1.0 - m3)) +
            (0.15 * m4) +
            (0.10 * (1.0 - m5Penalty)) +
            (0.10 * m6));
        return Math.Clamp(raw, 0.0, 100.0);
    }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
    WriteIndented = true)]
[JsonSerializable(typeof(GiScorecardSnapshot))]
[JsonSerializable(typeof(GiScorecardMetrics))]
[JsonSerializable(typeof(GiEpochRecord))]
[JsonSerializable(typeof(IntoChat.Sdk.AI.Knowledge.PortableKnowledgeGraph))]
public sealed partial class GiScorecardJsonContext : JsonSerializerContext;
