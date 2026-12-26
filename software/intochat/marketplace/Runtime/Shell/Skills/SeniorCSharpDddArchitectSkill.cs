using IntoChat.Sdk.Sandbox.Marketplace;
using IntoChat.Sdk.AI.Knowledge;
using IntoChat.Sdk.AI.Resonance;

namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class SeniorCSharpDddArchitectSkill
{
    public const string SkillId = "intochat/senior-csharp-ddd-architect";
    public const string ArchitectureDomain = "swe.architecture-gate";

    private static readonly Lazy<SoftwareSkillPackage> Cached = new(Build);

    public static SoftwareSkillPackage Bundle => Cached.Value;

    private static SoftwareSkillPackage Build()
    {
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Senior C# DDD Architect",
            "System architecture, bounded-context decomposition, contract-first wave planning (architecture-plan-gate + mslearn-preflight), and parallel OrchestratedSlot delegation.",
            "git-branch",
            "Engineering",
            ["entity.docs.official", "entity.vcs"],
            BuildZettels(),
            BuildScripts(),
            BuildFeatures(),
            0.92,
            0.44,
            0.88));
    }

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:architect-bounded-context-decomposition", "Decompose multi-module features along bounded-context boundaries with zero file overlap, frozen contract ABIs (*Contracts.cs), and explicit RelateDB dependency edges before parallel delegation.", KnotModality.StablePattern, "skill:intochat/senior-csharp-ddd-architect", ["knot:ddd", "knot:bounded-context", "knot:contracts", "knot:owned-paths", "head:swe.architecture-gate"], 1.26f),
        new("zettel:architect-contract-first-wave-planning", "Freeze public interfaces, [GenerateSerializer] records, and OrleansAotResponses registrations at wave start before parallel OrchestratedSlot workers implement consumers.", KnotModality.StablePattern, "skill:intochat/senior-csharp-ddd-architect", ["knot:contract-first", "knot:orleans", "knot:aot", "knot:orchestrated-slot"], 1.24f),
        new("zettel:architect-mslearn-preflight", "Execute mslearn-preflight via IDocumentationEntity whenever .NET 11, Orleans, Aspire, or Flutter APIs are touched so designs rest on verified official documentation.", KnotModality.StablePattern, "skill:intochat/senior-csharp-ddd-architect", ["entity:docs", "knot:mslearn", "knot:preflight", "knot:dotnet11"], 1.22f),
        new("zettel:architect-parallel-slot-delegation", "Delegate disjoint implementation waves across parallel DevBoxPlacementKind.OrchestratedSlot compartments with isolated CoW worktrees and deterministic Roslyn/test verification gates.", KnotModality.StablePattern, "skill:intochat/senior-csharp-ddd-architect", ["entity:vcs", "knot:orchestrated-slot", "knot:parallel", "knot:devbox"], 1.20f),
    ];

    private static SoftwareBehaviorScript[] BuildScripts() =>
    [
        new("architect/plan-gate", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "architect/plan-gate",
            ArchitectureDomain,
            ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"],
            "\"architect-plan-required\"",
            "skill:intochat/senior-csharp-ddd-architect",
            "skill:senior-csharp-ddd-architect",
            "Senior C# DDD Architect gate",
            ExtraUsings: "using IntoChat.Modules.Workspace.Entities;",
            Preamble: "_ = await Brain.Get<ISourceControlEntity>().ListChangedFilesAsync(\"/work\", ct);",
            ExtraTiedKnotExpr: "\"entity:vcs\""))),
    ];

    private static SoftwareFeatureFile[] BuildFeatures() =>
    [
        new("senior-csharp-ddd-architect.feature", """
            Feature: Senior C# DDD Architect Wave and Plan Gate
              Enforces contract-first bounded-context decomposition, official docs preflight,
              and disjoint OrchestratedSlot parallel delegation.

              Scenario: Route single-file fix vs multi-context refactor vs parallel wave
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];
}
