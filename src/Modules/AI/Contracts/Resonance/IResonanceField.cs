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

/// <summary>
/// Per-brain Orleans Resonance Field Neuron (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>):
/// encapsulates one brain's contiguous <c>Graph B</c> <see cref="DigitalBrain.Graph.ResonanceArena"/>,
/// Tier-0 reflex gate, universal <see cref="KnotObservation"/> / <see cref="KnotInhibition"/> ingestion,
/// and counterfactual Sleep consolidation under Orleans's single-threaded grain turn guarantee.
/// </summary>
[NeuronAlias("ai.resonance"), DefaultNeuronType("ai.resonance"), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain Knot-GI Resonance Field hosting Graph B wave propagation, Tier-0 zero-token skills, universal Knot observations/inhibitions, and counterfactual Sleep consolidation.")]
public interface IResonanceField
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Evaluate the Graph B System-1 Gate and resonant Knot topology for an utterance.")]
    Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default);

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
