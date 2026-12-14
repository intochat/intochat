using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain.Graph;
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
    IReadOnlyList<(string NodeId, float Activation, int HierarchyLevel)> ActiveNodes,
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
    IReadOnlyList<string> ActiveConceptIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

/// <summary>Immutable Content-Addressed Merkle DAG commit ("Git for consciousness") checkpointed during Sleep Consolidation.</summary>
public sealed record ConsciousnessDagCommit(
    string CommitCid,
    string? ParentCommitCid,
    long Tick,
    long TimestampUnixMs,
    int NodeCount,
    int EdgeCount,
    int PromotedRulesCount,
    string[] ShardCids);

/// <summary>Rolling live diagnostic scorecard for Jarvis System-1 vs. System-2 cognitive performance.</summary>
public sealed record JarvisReadinessScorecard(
    string BrainId,
    long CurrentTick,
    int NodeCount,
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
    string? ResonantPlaybookBlock = null,
    string[]? PreferredToolHints = null);

/// <summary>
/// Learned or seeded high-cohesion engineering/design playbook stored in Graph B &amp; vector slab
/// so creative multi-step turns inject exact architectural laws, target files, and ordered tool recipes in &lt; 10 ms on Turn 1.
/// </summary>
public sealed record EngineeringPlaybook(
    string PlaybookId,
    string Title,
    string[] TriggerConcepts,
    string[] OrderedToolRecipe,
    string[] TargetFilesAndArtifacts,
    string[] StandingConstraints,
    float QualityScore = 1.0f);

public sealed record SleepConsolidationReport(
    int PrunedSynapses,
    int PromotedAbstractions,
    int PromotedExecutableRules,
    int RejectedCandidateRules,
    string? CommitCid);

public sealed record PortableRuleDescriptor(
    RuleExpression Rule,
    string[] ConceptAnchors);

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
    string[] ActiveConceptIds,
    float[] CanonicalEmbedding,
    long TimestampUnixMs);

internal sealed record PersistedOverrideTriggerWire(
    string OverrideId,
    string[] TriggerConcepts,
    string[] InhibitedRules,
    string RawText,
    long TimestampUnixMs);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(ConsciousnessDagCommit))]
[JsonSerializable(typeof(EngineeringPlaybook))]
[JsonSerializable(typeof(EngineeringPlaybook[]))]
[JsonSerializable(typeof(PersistedToolCallWire))]
[JsonSerializable(typeof(PersistedEpisodeJournalWire))]
[JsonSerializable(typeof(PersistedOverrideTriggerWire))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(Dictionary<string, string>))]
[JsonSerializable(typeof(Dictionary<string, JsonElement>))]
internal sealed partial class ResonanceCheckpointJsonContext : JsonSerializerContext;
