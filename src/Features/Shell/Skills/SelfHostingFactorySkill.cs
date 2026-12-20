using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

/// <summary>
/// 5-Stage `IWork`-gated Self-Hosting Engineering Factory (`into.swe.self-hosting-factory`):
/// 1. `swe/research-and-architect` (`ICodeGraph` + `IResonanceField` + `IDocumentationEntity` -> 4 chained `IWork` stages)
/// 2. `swe/slot-implementer` (`IInoWorkbench.PrepareWorktree` + `Gemini Neon (Low)` implementation)
/// 3. `guardian/pre-merge-gate` (`<= 250 LOC` C#, `<= 350 LOC` Dart, `0` `[DllImport]`, `0` `hydrogen`, Roslyn diagnostics; `-1.0f` inhibition on failure)
/// 4. `verifier/aspire-e2e-gate` (`IAspire.Resources` + `IAspire.TelemetrySnapshot` zero OTLP error spans/logs -> `+1.0f` Hebbian reward)
/// </summary>
public static class SelfHostingFactorySkill
{
    public const string SkillId = "intochat/self-hosting-factory";
    public const string ResearchScriptId = "swe/research-and-architect";
    public const string ImplementerScriptId = "swe/slot-implementer";
    public const string GuardianScriptId = "guardian/pre-merge-gate";
    public const string VerifierScriptId = "verifier/aspire-e2e-gate";

    private static readonly Lazy<SkillBundle> Cached = new(Build);
    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build() => ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
        SkillId,
        "Self-Hosting Engineering Factory",
        "5-Stage IWork-orchestrated self-hosting pipeline on Gemini Neon (Low): Codegraph + Microsoft Learn research, isolated slot implementation, deterministic Guardian diff review, and Aspire OTLP zero-error verification.",
        "cpu",
        "Engineering",
        ["ai.work", "ai.resonance", "ai.entity.docs", "roslyn.codegraph", "ino.workbench", "aspire"],
        [],
        BuildZettels(),
        SelfHostingFactoryScripts.BuildAll(),
        BuildFeatures(),
        0.96,
        0.48,
        0.92));

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:swe-stage1-research-codegraph-mslearn", "Start every engineering epic by querying IResonanceField (past lessons & -1.0f inhibitions), ICodeGraph (symbol/caller impact), and IDocumentationEntity (Microsoft Learn MCP) before creating 4 dependency-chained IWork stages.", KnotModality.StablePattern, "skill:intochat/self-hosting-factory", ["knot:codegraph", "knot:mslearn", "knot:iwork", "contract:roslyn.codegraph", "contract:ai.entity.docs"], 1.28f),
        new("zettel:swe-stage2-isolated-slot-gemini-neon-low", "Execute code edits strictly inside an isolated IInoWorkbench worktree/devcontainer slot pinned to Gemini Neon (Low) (gemini-4-neon-low), never touching the primary checkout.", KnotModality.StablePattern, "skill:intochat/self-hosting-factory", ["knot:workbench", "knot:devcontainer", "knot:gemini-neon-low", "contract:ino.workbench"], 1.26f),
        new("zettel:swe-stage3-guardian-pre-merge-gate", "Block any slot diff with C# > 250 LOC, Dart > 350 LOC, [DllImport], forbidden hydrogen model IDs, or Roslyn compiler errors, recording a -1.0f inhibitory edge in Graph B so @Ino never repeats the mistake.", KnotModality.StablePattern, "skill:intochat/self-hosting-factory", ["knot:guardian", "knot:pre-merge", "knot:inhibition", "contract:ai.resonance"], 1.30f),
        new("zettel:swe-stage4-aspire-otlp-zero-error-gate", "Verify runtime changes via IAspire.Resources() and IAspire.TelemetrySnapshot() (asserting ErrorLogCount == 0 && ErrorSpanCount == 0) before unlocking merge and recording +1.0f Hebbian reinforcement.", KnotModality.StablePattern, "skill:intochat/self-hosting-factory", ["knot:aspire", "knot:otlp", "knot:telemetry-gate", "contract:aspire"], 1.30f),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("swe/self-hosting-factory.feature", """
            Feature: 5-Stage IWork & Aspire OTLP Self-Hosting Engineering Factory
              Enforces Codegraph + Microsoft Learn grounding, isolated worktree edits on Gemini Neon (Low),
              deterministic Guardian code review, and live Aspire OTLP zero-error verification before merge.

              Scenario: Self-hosting factory scripts compile and subscribe to ExperienceRequestRouted and WorkChanged
                Then script is valid
            """),
    ];
}
