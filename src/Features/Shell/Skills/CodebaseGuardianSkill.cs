using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;

namespace IntoChat.OS.Apps.Skills;

internal static class CodebaseGuardianSkill
{
    public const string SkillId = "intochat/codebase-guardian";
    public const string IdiomDomain = "csharp.idiom-and-pattern-selector";
    public const string ReviewDomain = "csharp.review-and-antipattern-gate";

    private static readonly Lazy<SkillBundle> Cached = new(Build);

    public static SkillBundle Bundle => Cached.Value;

    private static SkillBundle Build()
    {
        var idiomHead = ShippedSkillBuilder.TrainCodeStackHead("codebase-guardian:idiom:v1", IdiomDomain, CodebaseGuardianSamples.BuildIdiomSamples(), 0.42f);
        var reviewHead = ShippedSkillBuilder.TrainCodeStackHead("codebase-guardian:review:v1", ReviewDomain, CodebaseGuardianSamples.BuildReviewSamples(), 0.40f);
        return ShippedSkillBuilder.CreateDecisionSkill(new DecisionSkillSpec(
            SkillId,
            "Codebase Guardian",
            "Principal C# / .NET 11 Programmer & Review Gate: enforces Span/TensorPrimitives zero-alloc, Orleans DB0050/DB0053, Native AOT source generation, [LoggerMessage] zero-Swallow telemetry, and DDD purity.",
            "shield-check",
            "Engineering",
            ["entity.docs.official", "entity.vcs"],
            [idiomHead, reviewHead],
            BuildZettels(),
            BuildScripts(),
            BuildFeatures(),
            0.94,
            0.42,
            0.90));
    }

    private static GiExportedZettel[] BuildZettels() =>
    [
        new("zettel:guardian-dotnet11-span-tensor", "Use Span<T>, ReadOnlySpan<T>, Memory<T>, ArrayPool<T>, and System.Numerics.Tensors.TensorPrimitives.CosineSimilarity/Dot on contiguous buffers for zero-allocation .NET 11 hot paths.", KnotModality.StablePattern, "skill:intochat/codebase-guardian", ["knot:csharp", "knot:dotnet11", "knot:span", "knot:tensorprimitives", "knot:zero-alloc", "head:csharp.idiom-and-pattern-selector"], 1.25f),
        new("zettel:guardian-orleans-db0050-db0053", "Enforce Orleans DB0050 and DB0053: never call ConfigureAwait(false) inside Neuron/Grain turns (use ConfigureAwait(true)); mark non-mutating reads [ReadOnly] or [AlwaysInterleave]; use concrete T[] arrays with [Id(n)] on [GenerateSerializer] state.", KnotModality.StablePattern, "skill:intochat/codebase-guardian", ["knot:orleans", "knot:db0050", "knot:db0053", "knot:grain", "knot:generate-serializer", "head:csharp.review-and-antipattern-gate"], 1.28f),
        new("zettel:guardian-aot-sourcegen-telemetry", "Preserve Native AOT PublishAot=true closure: use [JsonSerializable] JsonSerializerContext, [LoggerMessage] source-generated structured telemetry, TimeProvider instead of DateTime.UtcNow, zero Reflection.Emit or dynamic Assembly.Load, and zero Swallow catches.", KnotModality.StablePattern, "skill:intochat/codebase-guardian", ["knot:aot", "knot:publishaot", "knot:logger-message", "knot:timeprovider", "knot:swallow", "head:csharp.review-and-antipattern-gate"], 1.26f),
        new("zettel:guardian-ddd-purity-value-objects", "Maintain strict SOLID and DDD purity: encapsulate invariants inside Aggregate Roots and strongly typed Value Objects (CapabilityRef, BrainId, NeuronId), communicate across contexts via immutable Signals, and reject primitive obsession or anemic models.", KnotModality.StablePattern, "skill:intochat/codebase-guardian", ["knot:ddd", "knot:solid", "knot:aggregate", "knot:signal", "knot:value-object", "head:csharp.idiom-and-pattern-selector"], 1.24f),
        new("zettel:guardian-entity-docs-and-vcs", "Always ground unfamiliar .NET 11, Orleans, Aspire, or TensorPrimitives APIs via IDocumentationEntity (Microsoft Learn MCP) and inspect PR diffs via ISourceControlEntity before approving edits.", KnotModality.StablePattern, "skill:intochat/codebase-guardian", ["entity:docs", "entity:vcs", "knot:mslearn", "knot:diff", "knot:pr-review"], 1.22f),
    ];

    private static ExperienceBehaviorScript[] BuildScripts() =>
    [
        new("guardian/idiom-advisor", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "guardian/idiom-advisor",
            IdiomDomain,
            ["use-span-tensor-zero-alloc", "use-orleans-grain-single-writer", "use-sourcegen-native-aot", "use-ddd-aggregate-and-signal"],
            "\"use-ddd-aggregate-and-signal\"",
            "skill:intochat/codebase-guardian",
            "skill:codebase-guardian",
            "Codebase Guardian idiom",
            ExtraUsings: "using System.Linq;\nusing IntoChat.OS.Modules.AI.Entities;\nusing IntoChat.OS.Modules.AI.Perception;",
            Preamble: "var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync(\"/work\", contextText, ct);\nstimulus = stimulus with { FeatureVector = perception.Vector, VectorRepresentation = perception.Representation };",
            ExtraTiedKnotExpr: "\"entity:docs\""))),
        new("guardian/pr-diff-review", DecisionGateBehaviorTemplate.Render(new DecisionGateScriptSpec(
            "guardian/pr-diff-review",
            ReviewDomain,
            ["reject-swallow-catch", "reject-db0050-or-grain-hazard", "reject-aot-reflection-hazard", "reject-anemic-or-primitive-obsession", "approve-clean-ddd-csharp"],
            "\"approve-clean-ddd-csharp\"",
            "skill:intochat/codebase-guardian",
            "skill:codebase-guardian",
            "Codebase Guardian review",
            ExtraUsings: "using IntoChat.OS.Modules.AI.Entities;\nusing IntoChat.OS.Modules.AI.Perception;\nusing IntoChat.OS.Modules.Workspace.Entities;",
            Preamble: "var diff = await Brain.Get<ISourceControlEntity>().ReadDiffAsync(contextText, ct);\ncontextText = string.IsNullOrWhiteSpace(diff) ? contextText : $\"{contextText}\\n{diff}\";\nvar perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync(\"/work\", contextText, ct);\nstimulus = stimulus with { FeatureVector = perception.Vector, VectorRepresentation = perception.Representation };",
            ExtraTiedKnotExpr: "\"entity:vcs\""))),
    ];

    private static ExperienceFeatureFile[] BuildFeatures() =>
    [
        new("codebase-guardian.feature", """
            Feature: Codebase Guardian Principal C# and .NET 11 Review Gate
              Dogfood GI mini-graph enforcing zero-alloc Span idioms, Orleans DB0050/DB0053 safety,
              Native AOT source generation, [LoggerMessage] telemetry, and DDD aggregate purity.

              Scenario: Select modern .NET 11 Span and TensorPrimitives idiom
                Then script is valid
                And script subscribes to "DecisionStimulus"

              Scenario: Reject planted Swallow catch, DB0050 ConfigureAwait(false), and AOT reflection hazards
                Then script is valid
                And script subscribes to "DecisionStimulus"
            """),
    ];
}
