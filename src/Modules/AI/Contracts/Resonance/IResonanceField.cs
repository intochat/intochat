using System.ComponentModel;
using DigitalBrain.Contracts;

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
    [property: Id(4)] string? ResonantPlaybookBlock,
    [property: Id(5)] string[]? PreferredToolHints,
    [property: Id(6)] double ElapsedMilliseconds)
{
    public ResonanceFieldGateOutcome() : this(false, null, null, [], null, null, 0) { }
}

/// <summary>
/// Per-brain Orleans Resonance Field Neuron (<c>[Neuron("ai.resonance")]</c>, <c>doc3 §3.1</c>):
/// encapsulates one brain's contiguous <c>Graph B</c> <see cref="DigitalBrain.Graph.ResonanceArena"/>,
/// Tier-0 reflex gate, Tier-1 resonant playbooks, and counterfactual Sleep consolidation under Orleans's
/// single-threaded grain turn guarantee.
/// </summary>
[NeuronAlias("ai.resonance"), DefaultNeuronType("ai.resonance"), DefaultNeuronKey(DefaultKey)]
[Description("Per-brain Node-GI Resonance Field hosting Graph B wave propagation, Tier-0 zero-token skills, resonant playbooks, and counterfactual Sleep consolidation.")]
public interface IResonanceField
{
    const string DefaultKey = "main";

    [ReadOnlyCall, Description("Evaluate the Graph B System-1 Gate and resonant engineering playbooks for an utterance.")]
    Task<ResonanceFieldGateOutcome> EvaluateTurn(string utterance, string modality = "chat", string anchor = "conversations/main", CancellationToken ct = default);

    [Description("Run Counterfactual 32-Foil Sleep Consolidation on this brain's Resonance Field and seal checkpoints.")]
    Task<GiReadinessSnapshot> Consolidate(int minClusterEpisodes = 2, CancellationToken ct = default);

    [ReadOnlyCall, Description("Read live Graph B readiness metrics, promoted rule IDs, and active playbooks for this brain.")]
    Task<GiReadinessSnapshot> Snapshot(CancellationToken ct = default);

    [Description("Synchronize all mounted C# reactive skills (ISkill + Gherkin .feature specs) on this brain into Graph B as resonant skill nodes and playbooks.")]
    Task<int> SyncMountedSkills(CancellationToken ct = default);

    [Description("Synthesize, verify on TestOS via Gherkin .feature BDD scenarios, hot-mount (or stage), and wire a new live C# reactive skill into Graph B from a natural-language engineering or personal-assistant specification.")]
    Task<ResonanceSkillSynthesisOutcome> SynthesizeAndMountReactiveSkill(string skillId, string goalSpecification, CancellationToken ct = default);

    [Description("Record a verified engineering/design playbook and optional System-2 episode trace into Graph B so all parallel worker lanes immediately resonate with the new architectural pattern.")]
    Task<string> DistillEngineeringLesson(
        string playbookId,
        string title,
        string[] triggerConcepts,
        string[] orderedToolRecipe,
        string[] targetFiles,
        string[] standingConstraints,
        string? episodeUtterance = null,
        string? episodeReplySummary = null,
        CancellationToken ct = default);
}

[GenerateSerializer, Alias("gi.field.skill-synthesis-outcome")]
public sealed record ResonanceSkillSynthesisOutcome(
    [property: Id(0)] string SkillId,
    [property: Id(1)] bool Synthesized,
    [property: Id(2)] bool Compiled,
    [property: Id(3)] bool Verified,
    [property: Id(4)] bool Mounted,
    [property: Id(5)] int Version,
    [property: Id(6)] string? PlaybookId,
    [property: Id(7)] string Summary,
    [property: Id(8)] string[] Diagnostics)
{
    public ResonanceSkillSynthesisOutcome() : this("", false, false, false, false, 0, null, "", []) { }
}
