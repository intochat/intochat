using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Behaviors;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance;

/// <summary>
/// Live topology &amp; cognitive telemetry delta frame emitted every &gt;=150 ms to <c>WholeBrainGraphService</c> / <c>ui/lib/src/brain_viz</c>.
/// </summary>
public sealed record ResonanceVizDelta(
    string BrainId,
    long Tick,
    double ActiveRatio,
    double FractalDimension,
    IReadOnlyList<(string KnotId, float Activation, int HierarchyLevel)> ActiveKnots,
    IReadOnlyList<(string FromId, string ToId, float Weight, int CoActivations)> UpdatedSynapses,
    IReadOnlyList<StablePattern> ActivePatterns,
    long TimestampUnixMs,
    double System1OffloadRatio = 0.0,
    int PromotedRuleCount = 0);

/// <summary>Single recorded System-2 teacher episode used for Hebbian co-activation and counterfactual Sleep rule synthesis.</summary>
public sealed record CognitiveEpisodeTrace(
    string EpisodeId,
    string Utterance,
    string ReplyText,
    IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> ToolCalls,
    IReadOnlyList<string> ActiveKnotIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

/// <summary>Immutable Content-Addressed Merkle DAG commit ("Git for consciousness") checkpointed during Sleep Consolidation.</summary>
public sealed record ConsciousnessDagCommit(
    string CommitCid,
    string? ParentCommitCid,
    long Tick,
    long TimestampUnixMs,
    int KnotCount,
    int EdgeCount,
    int PromotedRulesCount,
    string[] ShardCids);

/// <summary>Rolling live diagnostic scorecard for Jarvis System-1 vs. System-2 cognitive performance.</summary>
public sealed record JarvisReadinessScorecard(
    string BrainId,
    long CurrentTick,
    int KnotCount,
    int EdgeCount,
    int ConsolidatedPatternCount,
    int PromotedRuleCount,
    int RejectedPoisonedRuleCount,
    long System1FastPathHits,
    long System2TeacherEscalations,
    double System1OffloadPercent,
    double FractalDimension,
    double LastFastPathLatencyMs,
    string? HeadMerkleCommitCid,
    double BytesPerEpisodeCompressionRatio);

/// <summary>Outcome of evaluating the System-1 Decision Gate <c>G(W)</c> on an incoming turn.</summary>
public sealed record SystemOneGateDecision(
    bool HitFastPath,
    string? WinningPatternId,
    string? WinningRuleId,
    float PatternCohesion,
    float RunnerUpMargin,
    float NetInhibition,
    string? GroundedReplyText,
    IReadOnlyList<PlannedRuleCapabilityWire> PlannedCalls,
    double ElapsedMilliseconds,
    ResonanceWaveResult Wave,
    string? ResonantTopologyBlock = null,
    string[]? PreferredToolHints = null);

/// <summary>
/// Universal domain-agnostic atomic Zettel-Knot descriptor stored in Graph B &amp; vector slab
/// (<c>Level 1</c> distilled assertion, mechanism, or skill summary in STE-100 phrasing).
/// </summary>
public sealed record ZettelKnotRecord(
    string KnotId,
    string Summary,
    KnotModality Modality,
    string? ContentCasSha256,
    string EnvironmentAnchor,
    string[] TiedKnotIds,
    float QualityScore = 1.0f);

public sealed record SleepConsolidationReport(
    int PrunedSynapses,
    int PromotedAbstractions,
    int PromotedExecutableRules,
    int RejectedCandidateRules,
    string? CommitCid);

public sealed record PortableRuleDescriptor(
    RuleExpression Rule,
    string[] KnotAnchors);

public sealed record PromotedSkillMeshBundle(
    string SourceBrainId,
    long ExportedAtUnixMs,
    PortableRuleDescriptor[] Rules);

internal sealed record PersistedToolCallWire(
    string ToolName,
    string ArgumentsJson,
    string ResultJson);

internal sealed record PersistedEpisodeJournalWire(
    string EpisodeId,
    string Utterance,
    string ReplyText,
    PersistedToolCallWire[] ToolCalls,
    string[] ActiveKnotIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

internal sealed record PersistedOverrideTriggerWire(
    string OverrideId,
    string[] TriggerKnots,
    string[] InhibitedRules,
    string RawText,
    long TimestampUnixMs);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, IncludeFields = true)]
[JsonSerializable(typeof(ConsciousnessDagCommit))]
[JsonSerializable(typeof(ZettelKnotRecord))]
[JsonSerializable(typeof(ZettelKnotRecord[]))]
[JsonSerializable(typeof(PersistedToolCallWire))]
[JsonSerializable(typeof(PersistedEpisodeJournalWire))]
[JsonSerializable(typeof(PersistedOverrideTriggerWire))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
[JsonSerializable(typeof(ResonanceVizDelta))]
[JsonSerializable(typeof(JarvisReadinessScorecard))]
[JsonSerializable(typeof(SystemOneGateDecision))]
[JsonSerializable(typeof(SleepConsolidationReport))]
[JsonSerializable(typeof(PromotedSkillMeshBundle))]
[JsonSerializable(typeof(PlannedRuleCapabilityWire))]
[JsonSerializable(typeof(KnotObservation))]
[JsonSerializable(typeof(KnotInhibition))]
[JsonSerializable(typeof(SkillSnapshot))]
[JsonSerializable(typeof(GiSourceIngestionOutcome))]
[JsonSerializable(typeof(BrainMindVizDeltaWire))]
[JsonSerializable(typeof(BrainMindGateOutcomeWire))]
[JsonSerializable(typeof(BrainMindResonanceRequest))]
[JsonSerializable(typeof(BrainMindGateRequest))]
[JsonSerializable(typeof(BrainMindIngestRequest))]
[JsonSerializable(typeof(BrainMindXRayRequest))]
[JsonSerializable(typeof(GiProjectXRayOutcome))]
[JsonSerializable(typeof(BrainMindEpisodeWire))]
[JsonSerializable(typeof(ResonanceWaveResult))]
internal sealed partial class ResonanceCheckpointJsonContext : JsonSerializerContext;

