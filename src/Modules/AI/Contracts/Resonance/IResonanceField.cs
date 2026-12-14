using System.ComponentModel;
using DigitalBrain.Contracts;
using DigitalBrain.Graph;

namespace IntoChat.OS.Modules.AI.Resonance;

[GenerateSerializer, Alias("gi.field.tool-call")]
public sealed record ResonancePlannedTool([property: Id(0)] string ToolName, [property: Id(1)] string ArgumentsJson)
{
    public ResonancePlannedTool() : this("", "{}") { }
}

[GenerateSerializer, Alias("gi.field.gate-outcome")]
public sealed record ResonanceFieldGateOutcome(
    [property: Id(0)] bool HitFastPath,
    [property: Id(1)] string? WinningRuleId,
    [property: Id(2)] string? GroundedReplyText,
    [property: Id(3)] ResonancePlannedTool[] PlannedCalls,
    [property: Id(4)] string? ResonantTopologyBlock,
    [property: Id(5)] string[]? PreferredToolHints,
    [property: Id(6)] double ElapsedMilliseconds)
{
    public ResonanceFieldGateOutcome() : this(false, null, null, [], null, null, 0) { }
}

/// <summary>
/// Universal domain-agnostic observation emitted by any organ (<c>IDevBox</c>, <c>ISkill</c>, <c>IConversation</c>,
/// or an external sensor) to tie a primary content-addressed Knot to co-activated Knots via a <see cref="ContextKnot"/> ray.
/// </summary>
[GenerateSerializer, Alias("gi.field.knot-observation")]
public sealed record KnotObservation(
    [property: Id(0)] string PrimaryKnotId,
    [property: Id(1)] KnotModality Modality,
    [property: Id(2)] string? ContentCasSha256,
    [property: Id(3)] string EnvironmentAnchor,
    [property: Id(4)] string[] TiedKnotIds,
    [property: Id(5)] float[]? Embedding = null,
    [property: Id(6)] float OutcomeScore = 1.0f,
    [property: Id(7)] string? Summary = null)
{
    public KnotObservation() : this("", KnotModality.Text, null, "default", [], null, 1.0f, null) { }
}

/// <summary>
/// Non-destructive <c>-1.0f</c> inhibitory signal retiring superseded, deleted, or failed Knots without erasing DAG history.
/// </summary>
[GenerateSerializer, Alias("gi.field.knot-inhibition")]
public sealed record KnotInhibition(
    [property: Id(0)] string TriggerKnotId,
    [property: Id(1)] string[] RetiredKnotIds,
    [property: Id(2)] float Weight = -1.0f,
    [property: Id(3)] string? Reason = null)
{
    public KnotInhibition() : this("", [], -1.0f, null) { }
}

[GenerateSerializer, Alias("gi.dojo.readiness")]
public sealed record GiReadinessSnapshot(
    [property: Id(0)] string BrainId,
    [property: Id(1)] int NodeCount,
    [property: Id(2)] int EdgeCount,
    [property: Id(3)] int ConsolidatedPatternCount,
    [property: Id(4)] int PromotedRuleCount,
    [property: Id(5)] int RejectedPoisonedRuleCount,
    [property: Id(6)] int ActivePlaybookCount,
    [property: Id(7)] long System1FastPathHits,
    [property: Id(8)] long System2TeacherEscalations,
    [property: Id(9)] double System1OffloadPercent,
    [property: Id(10)] double LastFastPathLatencyMs,
    [property: Id(11)] string? HeadMerkleCommitCid,
    [property: Id(12)] string[] PromotedRuleIds,
    [property: Id(13)] string[] PlaybookIds)
{
    public GiReadinessSnapshot() : this("", 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, null, [], []) { }
}

[GenerateSerializer, Alias("gi.field.ingestion-outcome")]
public sealed record GiSourceIngestionOutcome(
    [property: Id(0)] string? WorkId,
    [property: Id(1)] int IndexedFiles,
    [property: Id(2)] int DistilledZettels,
    [property: Id(3)] int PromotedRules,
    [property: Id(4)] string? CommitCid,
    [property: Id(5)] string Summary)
{
    public GiSourceIngestionOutcome() : this(null, 0, 0, 0, null, "") { }
}

/// <summary>
/// Per-brain Orleans Resonance Field Neuron (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>):
/// encapsulates one brain's contiguous <c>Graph B</c> <see cref="DigitalBrain.Graph.ResonanceArena"/>,
/// Tier-0 reflex gate, universal <see cref="KnotObservation"/> / <see cref="KnotInhibition"/> ingestion,
/// <see cref="IWork"/>-tracked source ingestion, and counterfactual Sleep consolidation.
/// </summary>
[NeuronAlias("ai.resonance"), DefaultNeuronType("ai.resonance"), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain Knot-GI Resonance Field hosting Graph B wave propagation, Tier-0 zero-token skills, universal Knot observations/inhibitions, source ingestion, and counterfactual Sleep consolidation.")]
public interface IResonanceField
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Evaluate the Graph B System-1 Gate and resonant Knot topology for an utterance.")]
    Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default);

    [Description("Ingest any directory or repository into Graph B as content-addressed Knots, structural ties, and STE-100 Zettel-Knots (tracked via IWork).")]
    Task<GiSourceIngestionOutcome> IngestSource(string rootPath, string? focusTopic = null, int maxFiles = 256, bool useTeacherModel = true, CancellationToken ct = default);

    [Description("Run Counterfactual 32-Foil Sleep Consolidation on this brain's Resonance Field and seal checkpoints.")]
    Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default);

    [ReadOnlyCall, Description("Read live Graph B readiness metrics, promoted rule IDs, and active Knot counts for this brain.")]
    Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default);

    [Description("Synchronize all mounted C# reactive skills (ISkill + Gherkin .feature specs) on this brain into Graph B as resonant skill Knots.")]
    Task<int> SyncMountedSkills(CancellationToken ct = default);

    [Description("Synthesize, verify on TestOS via Gherkin .feature BDD scenarios, hot-mount (or stage), and wire a new live C# reactive skill into Graph B from a natural-language specification.")]
    Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default);

    [Description("Record a universal atomic Knot observation (Zettel-Knot + tied Knots + optional CAS SHA-256 and embedding) into Graph B.")]
    Task<string> Observe(KnotObservation observation, CancellationToken ct = default);

    [Description("Attach non-destructive -1.0f inhibitory edges from a trigger Knot to retired, deleted, or failed Knots.")]
    Task<int> Inhibit(KnotInhibition inhibition, CancellationToken ct = default);

    [ReadOnlyCall, Description("Single-hop pre-turn Expertise evaluation: runs Graph B wave propagation, checks Tier-0 System-1 reflexes, pre-hydrates woken [Ref Previews], and returns PreferredTools.")]
    Task<ExpertiseTurnPack> PrepareTurn(
        string utterance,
        string conversationKey = "conversations/main",
        string modality = "chat",
        string[]? extraCasSeeds = null,
        CancellationToken ct = default);

    [Description("Record a settled System-2 turn trace (utterance, reply, and tool calls) into Graph B through the single-writer ResonanceFieldNeuron grain.")]
    Task RecordEpisode(
        string runId,
        string utterance,
        string replyText,
        ResonanceEpisodeToolCall[] toolCalls,
        string modality = "chat",
        string conversationKey = "conversations/main",
        CancellationToken ct = default);

    [Description("Fast <5s zero-token architectural skeleton X-Ray of any software project (manifests, docs, contracts, recent git commits) plus non-blocking IWork background Teacher Zettel distillation.")]
    Task<GiProjectXRayOutcome> StartProjectXRay(
        string rootPath,
        string? projectGoal = null,
        int maxFiles = 512,
        bool queueTeacherDistillation = true,
        CancellationToken ct = default);

    [ReadOnlyCall, Description("Export generalized STE-100 Zettel-Knots and counterfactual-verified RuleExpressions from this brain (stripped of private transcripts and local paths) for packaging into a portable ExperienceBundle.")]
    Task<GiExportedExpertisePack> ExportExperienceExpertise(
        string? domainPrefix = null,
        float minQualityScore = 1.0f,
        CancellationToken ct = default);

    [Description("Import an exported GiExportedExpertisePack (Zettel-Knots and counterfactual-verified RuleExpressions) into this brain's Resonance Field.")]
    Task<int> ImportExperienceExpertise(
        GiExportedExpertisePack pack,
        string? experienceAnchor = null,
        CancellationToken ct = default);
}

[GenerateSerializer, Alias("gi.field.turn-pack")]
public sealed record ExpertiseTurnPack(
    [property: Id(0)] bool HitSystemOne,
    [property: Id(1)] string? WinningRuleId,
    [property: Id(2)] string? GroundedReplyText,
    [property: Id(3)] ResonancePlannedTool[] PlannedCalls,
    [property: Id(4)] string? ExpertiseInstructionsBlock,
    [property: Id(5)] string[] PreferredTools,
    [property: Id(6)] double ElapsedMilliseconds)
{
    public ExpertiseTurnPack() : this(false, null, null, [], null, [], 0) { }
}

[GenerateSerializer, Alias("gi.field.episode-tool-call")]
public sealed record ResonanceEpisodeToolCall(
    [property: Id(0)] string ToolName,
    [property: Id(1)] string ArgumentsJson,
    [property: Id(2)] string ResultJson)
{
    public ResonanceEpisodeToolCall() : this("", "{}", "{}") { }
}

[GenerateSerializer, Alias("gi.field.project-xray-outcome")]
public sealed record GiProjectXRayOutcome(
    [property: Id(0)] string WorkId,
    [property: Id(1)] string ProjectKnotId,
    [property: Id(2)] string[] DetectedStacks,
    [property: Id(3)] string[] TopModules,
    [property: Id(4)] int SkeletonFilesIndexed,
    [property: Id(5)] bool BackgroundDistillationQueued,
    [property: Id(6)] string SkeletonSummary)
{
    public GiProjectXRayOutcome() : this("", "", [], [], 0, false, "") { }
}

[GenerateSerializer, Alias("gi.field.exported-zettel")]
public sealed record GiExportedZettel(
    [property: Id(0)] string KnotId,
    [property: Id(1)] string Summary,
    [property: Id(2)] KnotModality Modality,
    [property: Id(3)] string EnvironmentAnchor,
    [property: Id(4)] string[] TiedKnotIds,
    [property: Id(5)] float QualityScore = 1.0f)
{
    public GiExportedZettel() : this("", "", KnotModality.StablePattern, "experience", [], 1.0f) { }
}

[GenerateSerializer, Alias("gi.field.rule-binding")]
public sealed record GiExportedRuleBinding(
    [property: Id(0)] string Key,
    [property: Id(1)] string Value)
{
    public GiExportedRuleBinding() : this("", "") { }
}

[GenerateSerializer, Alias("gi.field.exported-rule")]
public sealed record GiExportedRule(
    [property: Id(0)] string RuleId,
    [property: Id(1)] string CSharpExpressionSource,
    [property: Id(2)] int SupportCount,
    [property: Id(3)] GiExportedRuleBinding[] ContextBindings,
    [property: Id(4)] float VerificationScore,
    [property: Id(5)] int HierarchyLevel,
    [property: Id(6)] string[] KnotAnchors)
{
    public GiExportedRule() : this("", "", 0, [], 1.0f, 1, []) { }
}

[GenerateSerializer, Alias("gi.field.exported-expertise-pack")]
public sealed record GiExportedExpertisePack(
    [property: Id(0)] string SourceTag,
    [property: Id(1)] long ExportedAtUnixMs,
    [property: Id(2)] GiExportedZettel[] Zettels,
    [property: Id(3)] GiExportedRule[] Rules)
{
    public GiExportedExpertisePack() : this("", 0, [], []) { }
}

[GenerateSerializer, Alias("gi.field.skill-synthesis-outcome")]
public sealed record ResonanceSkillSynthesisOutcome(
    [property: Id(0)] string SkillId,
    [property: Id(1)] bool Synthesized,
    [property: Id(2)] bool Compiled,
    [property: Id(3)] bool Verified,
    [property: Id(4)] bool Mounted,
    [property: Id(5)] int Version,
    [property: Id(6)] string? KnotId,
    [property: Id(7)] string Summary,
    [property: Id(8)] string[] Diagnostics)
{
    public ResonanceSkillSynthesisOutcome() : this("", false, false, false, false, 0, null, "", []) { }
}
