using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal static class SeniorCSharpDddArchitectSkill
{
    public const string SkillId = "intochat/senior-csharp-ddd-architect";
    public const string ArchitectureDomain = "swe.architecture-gate";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var head = ShippedSkillBuilder.TrainCodeStackHead("senior-csharp-ddd-architect:plan-gate:v1", ArchitectureDomain, BuildTrainingSamples(), 0.62f);
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Senior C# DDD Architect",
            "System architecture, bounded-context decomposition, contract-first wave planning (architecture-plan-gate + mslearn-preflight), and parallel OrchestratedSlot delegation.",
            "git-branch",
            "Engineering",
            ["entity.docs.official", "entity.vcs"],
            [head],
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

    private static ExperienceBehaviorScript[] BuildScripts() =>
    [
        new("architect/plan-gate", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "architect/plan-gate",
            ArchitectureDomain,
            ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"],
            "(perception.EstimatedFileFanOut <= 2 ? \"instant-edit\" : \"architect-plan-required\")",
            "skill:intochat/senior-csharp-ddd-architect",
            "skill:senior-csharp-ddd-architect",
            "Senior C# DDD Architect gate",
            ExtraUsings: "using IntoChat.OS.Modules.AI.Entities;\nusing IntoChat.OS.Modules.AI.Perception;\nusing IntoChat.OS.Modules.Workspace.Entities;",
            Preamble: "var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync(\"/work\", contextText, ct);\nstimulus = stimulus with { FeatureVector = perception.Vector, VectorRepresentation = perception.Representation };\nif ((perception.DetectedSdks?.Length ?? 0) > 0) { _ = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(string.Join(\" \", perception.DetectedSdks!), 2, ct); }\n_ = await Brain.Get<ISourceControlEntity>().ListChangedFilesAsync(\"/work\", ct);",
            ExtraTiedKnotExpr: "\"entity:vcs\""))),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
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

    private static List<(string Action, string Prompt)> BuildTrainingSamples()
    {
        string[] instant = ["Fix single file typo in XML summary comment on one file #{0}", "Update single file constant value in one file without changing contracts #{0}", "Rename private local variable inside one single file method #{0}", "Adjust formatting whitespace in a single file #{0}"];
        string[] plan = ["Refactor Orleans grain contracts across multiple modules with PublishAot and bounded context decomposition #{0}", "Migrate Identity and Workspace modules to new Signal contracts and freeze ContractSurface.json #{0}", "Design new bounded context aggregate root, repository port, and Aspire hosting across solution #{0}", "Upgrade .NET 11 SDK adapters across multiple projects requiring architecture-plan-gate and mslearn-preflight #{0}"];
        string[] parallel = ["Fan out 4 disjoint owned-path implementation stories across parallel OrchestratedSlot DevBox compartments #{0}", "Execute multi-wave swarm topology across parallel worker compartments with zero file overlap #{0}", "Run concurrent benchmark and test suites across 4 isolated DevContainer OrchestratedSlot workers #{0}", "Delegate independent module milestones to parallel OrchestratedSlot lanes after contract freeze #{0}"];
        string[] nonEng = ["Who are you? #{0}", "Hello, how are you doing today? #{0}", "Good morning Ino, what is the weather like? #{0}", "Can you remind me to call Mom at 5pm? #{0}", "Tell me a quick joke or fun fact #{0}", "What meetings do I have on my calendar today? #{0}", "Summarize my last voice call with Alex #{0}", "Thanks, that sounds great! #{0}", "Build a calculator #{0}", "Build a Vibe Calculator and open it #{0}", "Create a vibe calculator and open it #{0}", "Make a timer widget #{0}", "Create a habit tracker dashboard screen #{0}", "Open a quick unit converter app #{0}"];

        var list = new List<(string Action, string Prompt)>(128);
        for (var i = 0; i < 32; i++)
        {
            list.Add(("instant-edit", string.Format(instant[i % instant.Length], i)));
            list.Add(("architect-plan-required", string.Format(plan[i % plan.Length], i)));
            list.Add(("parallel-orchestrated-slots", string.Format(parallel[i % parallel.Length], i)));
            list.Add(("not-engineering", string.Format(nonEng[i % nonEng.Length], i)));
        }

        return list;
    }
}
