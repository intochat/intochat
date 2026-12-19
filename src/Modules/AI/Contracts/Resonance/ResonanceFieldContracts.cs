using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance;

[GenerateSerializer, Alias("gi.field.tool-call")]
public sealed record ResonancePlannedTool([property: Id(0)] string ToolName, [property: Id(1)] string ArgumentsJson) { public ResonancePlannedTool() : this("", "{}") { } }

[GenerateSerializer, Alias("gi.field.gate-outcome")]
public sealed record ResonanceFieldGateOutcome(
    [property: Id(0)] bool HitFastPath, [property: Id(1)] string? WinningRuleId, [property: Id(2)] string? GroundedReplyText,
    [property: Id(3)] ResonancePlannedTool[] PlannedCalls, [property: Id(4)] string? ResonantTopologyBlock,
    [property: Id(5)] string[]? PreferredToolHints, [property: Id(6)] double ElapsedMilliseconds)
{ public ResonanceFieldGateOutcome() : this(false, null, null, [], null, null, 0) { } }

[GenerateSerializer, Alias("gi.field.knot-observation")]
public sealed record KnotObservation(
    [property: Id(0)] string PrimaryKnotId, [property: Id(1)] KnotModality Modality, [property: Id(2)] string? ContentCasSha256,
    [property: Id(3)] string EnvironmentAnchor, [property: Id(4)] string[] TiedKnotIds, [property: Id(5)] float[]? Embedding = null,
    [property: Id(6)] float OutcomeScore = 1.0f, [property: Id(7)] string? Summary = null)
{ public KnotObservation() : this("", KnotModality.Text, null, "default", [], null, 1.0f, null) { } }

[GenerateSerializer, Alias("gi.field.knot-inhibition")]
public sealed record KnotInhibition(
    [property: Id(0)] string TriggerKnotId, [property: Id(1)] string[] RetiredKnotIds,
    [property: Id(2)] float Weight = -1.0f, [property: Id(3)] string? Reason = null)
{ public KnotInhibition() : this("", [], -1.0f, null) { } }

[GenerateSerializer, Alias("gi.dojo.readiness")]
public sealed record GiReadinessSnapshot(
    [property: Id(0)] string BrainId, [property: Id(1)] int NodeCount, [property: Id(2)] int EdgeCount,
    [property: Id(3)] int ConsolidatedPatternCount, [property: Id(4)] int PromotedRuleCount, [property: Id(5)] int RejectedPoisonedRuleCount,
    [property: Id(6)] int ActivePlaybookCount, [property: Id(7)] long System1FastPathHits, [property: Id(8)] long System2TeacherEscalations,
    [property: Id(9)] double System1OffloadPercent, [property: Id(10)] double LastFastPathLatencyMs, [property: Id(11)] string? HeadMerkleCommitCid,
    [property: Id(12)] string[] PromotedRuleIds, [property: Id(13)] string[] PlaybookIds)
{ public GiReadinessSnapshot() : this("", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, [], []) { } }

[GenerateSerializer, Alias("gi.field.ingestion-outcome")]
public sealed record GiSourceIngestionOutcome(
    [property: Id(0)] string? WorkId, [property: Id(1)] int IndexedFiles, [property: Id(2)] int DistilledZettels,
    [property: Id(3)] int PromotedRules, [property: Id(4)] string? CommitCid, [property: Id(5)] string Summary)
{ public GiSourceIngestionOutcome() : this(null, 0, 0, 0, null, "") { } }

[GenerateSerializer, Alias("gi.field.turn-pack")]
public sealed record ExpertiseTurnPack(
    [property: Id(0)] bool HitSystemOne, [property: Id(1)] string? WinningRuleId, [property: Id(2)] string? GroundedReplyText,
    [property: Id(3)] ResonancePlannedTool[] PlannedCalls, [property: Id(4)] string? ExpertiseInstructionsBlock,
    [property: Id(5)] string[] PreferredTools, [property: Id(6)] double ElapsedMilliseconds)
{ public ExpertiseTurnPack() : this(false, null, null, [], null, [], 0) { } }

[GenerateSerializer, Alias("gi.field.episode-tool-call")]
public sealed record ResonanceEpisodeToolCall([property: Id(0)] string ToolName, [property: Id(1)] string ArgumentsJson, [property: Id(2)] string ResultJson)
{ public ResonanceEpisodeToolCall() : this("", "{}", "{}") { } }

[GenerateSerializer, Alias("gi.field.project-xray-outcome")]
public sealed record GiProjectXRayOutcome(
    [property: Id(0)] string WorkId, [property: Id(1)] string ProjectKnotId, [property: Id(2)] string[] DetectedStacks,
    [property: Id(3)] string[] TopModules, [property: Id(4)] int SkeletonFilesIndexed, [property: Id(5)] bool BackgroundDistillationQueued,
    [property: Id(6)] string SkeletonSummary)
{ public GiProjectXRayOutcome() : this("", "", [], [], 0, false, "") { } }

[GenerateSerializer, Alias("gi.field.exported-zettel")]
public sealed record GiExportedZettel(
    [property: Id(0)] string KnotId, [property: Id(1)] string Summary, [property: Id(2)] KnotModality Modality,
    [property: Id(3)] string EnvironmentAnchor, [property: Id(4)] string[] TiedKnotIds, [property: Id(5)] float QualityScore = 1.0f)
{ public GiExportedZettel() : this("", "", KnotModality.StablePattern, "experience", [], 1.0f) { } }

[GenerateSerializer, Alias("gi.field.rule-binding")]
public sealed record GiExportedRuleBinding([property: Id(0)] string Key, [property: Id(1)] string Value) { public GiExportedRuleBinding() : this("", "") { } }

[GenerateSerializer, Alias("gi.field.exported-rule")]
public sealed record GiExportedRule(
    [property: Id(0)] string RuleId, [property: Id(1)] string CSharpExpressionSource, [property: Id(2)] int SupportCount,
    [property: Id(3)] GiExportedRuleBinding[] ContextBindings, [property: Id(4)] float VerificationScore,
    [property: Id(5)] int HierarchyLevel, [property: Id(6)] string[] KnotAnchors)
{ public GiExportedRule() : this("", "", 0, [], 1.0f, 1, []) { } }

[GenerateSerializer, Alias("gi.field.exported-expertise-pack")]
public sealed record GiExportedExpertisePack(
    [property: Id(0)] string SourceTag, [property: Id(1)] long ExportedAtUnixMs, [property: Id(2)] GiExportedZettel[] Zettels, [property: Id(3)] GiExportedRule[] Rules)
{ public GiExportedExpertisePack() : this("", 0, [], []) { } }

[GenerateSerializer, Alias("gi.field.skill-synthesis-outcome")]
public sealed record ResonanceSkillSynthesisOutcome(
    [property: Id(0)] string SkillId, [property: Id(1)] bool Synthesized, [property: Id(2)] bool Compiled, [property: Id(3)] bool Verified,
    [property: Id(4)] bool Mounted, [property: Id(5)] int Version, [property: Id(6)] string? KnotId, [property: Id(7)] string Summary, [property: Id(8)] string[] Diagnostics)
{ public ResonanceSkillSynthesisOutcome() : this("", false, false, false, false, 0, null, "", []) { } }
