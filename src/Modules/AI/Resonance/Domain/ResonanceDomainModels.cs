using System.Text.Json;
using DigitalBrain.Graph;
using IntoChat.OS.Sandbox.Wire;

namespace IntoChat.OS.Modules.AI.Resonance;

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

public sealed record CognitiveEpisodeTrace(
    string EpisodeId,
    string Utterance,
    string ReplyText,
    IReadOnlyList<(string ToolName, string ArgumentsJson, string ResultJson)> ToolCalls,
    IReadOnlyList<string> ActiveKnotIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

public sealed record ConsciousnessDagCommit(
    string CommitCid,
    string? ParentCommitCid,
    long Tick,
    long TimestampUnixMs,
    int KnotCount,
    int EdgeCount,
    int PromotedRulesCount,
    string[] ShardCids);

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

public sealed record MindReadSummary(
    int PendingDeltaEdgeCount,
    string[] PromotedRuleIds,
    int NodeCount,
    int TotalEdgeCount);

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
