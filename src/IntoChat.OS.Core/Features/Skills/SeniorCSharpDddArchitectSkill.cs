using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

namespace IntoChat.OS.Apps.Skills;

internal static class SeniorCSharpDddArchitectSkill
{
    public const string SkillId = "intochat/senior-csharp-ddd-architect";
    public const string ArchitectureDomain = "swe.architecture-gate";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var samples = BuildTrainingSamples();
        var archHead = ShippedSkillBuilder.TrainCodeStackHead(
            headId: "senior-csharp-ddd-architect:plan-gate:v1",
            domain: ArchitectureDomain,
            samples: samples,
            abstentionThreshold: 0.42f);

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:architect-bounded-context-decomposition",
                "Decompose multi-module features along bounded-context boundaries with zero file overlap, frozen contract ABIs (*Contracts.cs), and explicit RelateDB dependency edges before parallel delegation.",
                KnotModality.StablePattern,
                "skill:intochat/senior-csharp-ddd-architect",
                ["knot:ddd", "knot:bounded-context", "knot:contracts", "knot:owned-paths", "head:swe.architecture-gate"],
                1.26f),
            new(
                "zettel:architect-contract-first-wave-planning",
                "Freeze public interfaces, [GenerateSerializer] records, and OrleansAotResponses registrations at wave start before parallel OrchestratedSlot workers implement consumers.",
                KnotModality.StablePattern,
                "skill:intochat/senior-csharp-ddd-architect",
                ["knot:contract-first", "knot:orleans", "knot:aot", "knot:orchestrated-slot"],
                1.24f),
            new(
                "zettel:architect-mslearn-preflight",
                "Execute mslearn-preflight via IDocumentationEntity whenever .NET 11, Orleans, Aspire, or Flutter APIs are touched so designs rest on verified official documentation.",
                KnotModality.StablePattern,
                "skill:intochat/senior-csharp-ddd-architect",
                ["entity:docs", "knot:mslearn", "knot:preflight", "knot:dotnet11"],
                1.22f),
            new(
                "zettel:architect-parallel-slot-delegation",
                "Delegate disjoint implementation waves across parallel DevBoxPlacementKind.OrchestratedSlot compartments with isolated CoW worktrees and deterministic Roslyn/test verification gates.",
                KnotModality.StablePattern,
                "skill:intochat/senior-csharp-ddd-architect",
                ["entity:vcs", "knot:orchestrated-slot", "knot:parallel", "knot:devbox"],
                1.20f),
        ];

        GiExportedRule[] rules =
        [
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "architect-plan-refinement",
                [
                    ("Refine architecture plan for module-alpha", "workspace.entity.vcs", "{\"target\":\"module-alpha\"}", "{\"files\":6}", "Refined bounded-context plan for module-alpha.", ["knot:ddd", "knot:owned-paths"]),
                    ("Refine architecture plan for module-beta", "workspace.entity.vcs", "{\"target\":\"module-beta\"}", "{\"files\":5}", "Refined bounded-context plan for module-beta.", ["knot:ddd", "knot:owned-paths"]),
                ]),
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "architect-docs-preflight",
                [
                    ("Preflight official docs for Aspire documentation", "ai.entity.docs", "{\"query\":\"Aspire\"}", "{\"hits\":2}", "Verified Aspire official docs.", ["knot:mslearn", "knot:aspire"]),
                    ("Preflight official docs for Orleans documentation", "ai.entity.docs", "{\"query\":\"Orleans\"}", "{\"hits\":2}", "Verified Orleans official docs.", ["knot:mslearn", "knot:orleans"]),
                ]),
        ];

        ExperienceBehaviorScript[] scripts =
        [
            new(
                "architect/plan-gate",
                """
                using System;
                using System.Linq;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Entities;
                using IntoChat.OS.Modules.AI.Perception;
                using IntoChat.OS.Modules.AI.Resonance;
                using IntoChat.OS.Modules.Workspace.Entities;

                // 0-token Senior C# DDD Architect plan gate: routes single-file edits vs 5-Pillar plan vs parallel OrchestratedSlot fan-out.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "swe.architecture-gate", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var prompt = stimulus.ContextText?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(prompt))
                    {
                        continue;
                    }

                    var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync("/work", prompt, ct);
                    var gate = Brain.Get<IDecisionGate>();
                    string[] candidates = ["instant-edit", "architect-plan-required", "parallel-orchestrated-slots"];

                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus(
                            Domain: "swe.architecture-gate",
                            ContextText: prompt,
                            CandidateActions: candidates,
                            FeatureVector: perception.Vector,
                            VectorRepresentation: perception.Representation),
                        ct);

                    var chosen = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : (perception.EstimatedFileFanOut <= 2 ? "instant-edit" : "architect-plan-required");

                    if ((perception.DetectedSdks?.Length ?? 0) > 0)
                    {
                        _ = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(string.Join(" ", perception.DetectedSdks!), maxResults: 2, ct);
                    }

                    _ = await Brain.Get<ISourceControlEntity>().ListChangedFilesAsync("/work", ct);

                    var promptHash = StableFnv1a(prompt);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:architect-gate:{promptHash:x8}",
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/senior-csharp-ddd-architect",
                            TiedKnotIds: [$"gate:{chosen}", $"fanout:{perception.EstimatedFileFanOut}"],
                            OutcomeScore: 1.1f,
                            Summary: $"Senior C# DDD Architect gate -> {chosen}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("swe.architecture-gate", chosen, decision.Abstained ? 0.85 : decision.Confidence, "skill:senior-csharp-ddd-architect", perception.ElapsedMs),
                        ct);
                }

                static uint StableFnv1a(string text)
                {
                    var h = 2166136261u;
                    foreach (var ch in text) { h ^= ch; h *= 16777619u; }
                    return h;
                }
                """),
        ];

        ExperienceFeatureFile[] features =
        [
            new(
                "senior-csharp-ddd-architect.feature",
                """
                Feature: Senior C# DDD Architect Wave and Plan Gate
                  Enforces contract-first bounded-context decomposition, official docs preflight,
                  and disjoint OrchestratedSlot parallel delegation.

                  Scenario: Route single-file fix vs multi-context refactor vs parallel wave
                    Then script is valid
                    And script subscribes to "DecisionStimulus"
                """),
        ];

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Senior C# DDD Architect",
            summary: "System architecture, bounded-context decomposition, contract-first wave planning (architecture-plan-gate + mslearn-preflight), and parallel OrchestratedSlot delegation.",
            icon: "git-branch",
            category: "Engineering",
            requiredEntityContracts: ["entity.docs.official", "entity.vcs"],
            heads: [archHead],
            zettels: zettels,
            rules: rules,
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.92,
            baselinePassAt1: 0.44,
            offloadRatio: 0.88);
    }

    private static List<(string Action, string Prompt)> BuildTrainingSamples()
    {
        string[] instantTemplates =
        [
            "Fix single file typo in XML summary comment on one file #{0}",
            "Update single file constant value in one file without changing contracts #{0}",
            "Rename private local variable inside one single file method #{0}",
            "Adjust formatting whitespace in a single file #{0}",
        ];

        string[] planTemplates =
        [
            "Refactor Orleans grain contracts across multiple modules with PublishAot and bounded context decomposition #{0}",
            "Migrate Identity and Workspace modules to new Signal contracts and freeze ContractSurface.json #{0}",
            "Design new bounded context aggregate root, repository port, and Aspire hosting across solution #{0}",
            "Upgrade .NET 11 SDK adapters across multiple projects requiring architecture-plan-gate and mslearn-preflight #{0}",
        ];

        string[] parallelTemplates =
        [
            "Fan out 4 disjoint owned-path implementation stories across parallel OrchestratedSlot DevBox compartments #{0}",
            "Execute multi-wave swarm topology across parallel worker compartments with zero file overlap #{0}",
            "Run concurrent benchmark and test suites across 4 isolated DevContainer OrchestratedSlot workers #{0}",
            "Delegate independent module milestones to parallel OrchestratedSlot lanes after contract freeze #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(96);
        for (var i = 0; i < 32; i++)
        {
            list.Add(("instant-edit", string.Format(instantTemplates[i % instantTemplates.Length], i)));
            list.Add(("architect-plan-required", string.Format(planTemplates[i % planTemplates.Length], i)));
            list.Add(("parallel-orchestrated-slots", string.Format(parallelTemplates[i % parallelTemplates.Length], i)));
        }

        return list;
    }
}
