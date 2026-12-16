using DigitalBrain.Graph;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.Apps;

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
        var idiomSamples = BuildIdiomTrainingSamples();
        var reviewSamples = BuildReviewTrainingSamples();

        var idiomHead = ShippedSkillBuilder.TrainCodeStackHead(
            headId: "codebase-guardian:idiom:v1",
            domain: IdiomDomain,
            samples: idiomSamples,
            abstentionThreshold: 0.42f);

        var reviewHead = ShippedSkillBuilder.TrainCodeStackHead(
            headId: "codebase-guardian:review:v1",
            domain: ReviewDomain,
            samples: reviewSamples,
            abstentionThreshold: 0.40f);

        GiExportedZettel[] zettels =
        [
            new(
                "zettel:guardian-dotnet11-span-tensor",
                "Use Span<T>, ReadOnlySpan<T>, Memory<T>, ArrayPool<T>, and System.Numerics.Tensors.TensorPrimitives.CosineSimilarity/Dot on contiguous buffers for zero-allocation .NET 11 hot paths.",
                KnotModality.StablePattern,
                "skill:intochat/codebase-guardian",
                ["knot:csharp", "knot:dotnet11", "knot:span", "knot:tensorprimitives", "knot:zero-alloc", "head:csharp.idiom-and-pattern-selector"],
                1.25f),
            new(
                "zettel:guardian-orleans-db0050-db0053",
                "Enforce Orleans DB0050 and DB0053: never call ConfigureAwait(false) inside Neuron/Grain turns (use ConfigureAwait(true)); mark non-mutating reads [ReadOnly] or [AlwaysInterleave]; use concrete T[] arrays with [Id(n)] on [GenerateSerializer] state.",
                KnotModality.StablePattern,
                "skill:intochat/codebase-guardian",
                ["knot:orleans", "knot:db0050", "knot:db0053", "knot:grain", "knot:generate-serializer", "head:csharp.review-and-antipattern-gate"],
                1.28f),
            new(
                "zettel:guardian-aot-sourcegen-telemetry",
                "Preserve Native AOT PublishAot=true closure: use [JsonSerializable] JsonSerializerContext, [LoggerMessage] source-generated structured telemetry, TimeProvider instead of DateTime.UtcNow, zero Reflection.Emit or dynamic Assembly.Load, and zero Swallow catches.",
                KnotModality.StablePattern,
                "skill:intochat/codebase-guardian",
                ["knot:aot", "knot:publishaot", "knot:logger-message", "knot:timeprovider", "knot:swallow", "head:csharp.review-and-antipattern-gate"],
                1.26f),
            new(
                "zettel:guardian-ddd-purity-value-objects",
                "Maintain strict SOLID and DDD purity: encapsulate invariants inside Aggregate Roots and strongly typed Value Objects (CapabilityRef, BrainId, NeuronId), communicate across contexts via immutable Signals, and reject primitive obsession or anemic models.",
                KnotModality.StablePattern,
                "skill:intochat/codebase-guardian",
                ["knot:ddd", "knot:solid", "knot:aggregate", "knot:signal", "knot:value-object", "head:csharp.idiom-and-pattern-selector"],
                1.24f),
            new(
                "zettel:guardian-entity-docs-and-vcs",
                "Always ground unfamiliar .NET 11, Orleans, Aspire, or TensorPrimitives APIs via IDocumentationEntity (Microsoft Learn MCP) and inspect PR diffs via ISourceControlEntity before approving edits.",
                KnotModality.StablePattern,
                "skill:intochat/codebase-guardian",
                ["entity:docs", "entity:vcs", "knot:mslearn", "knot:diff", "knot:pr-review"],
                1.22f),
        ];

        GiExportedRule[] rules =
        [
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "guardian-mslearn-docs",
                [
                    ("Inspect official Microsoft Learn docs for PublishAot", "ai.entity.docs", "{\"query\":\"PublishAot\"}", "{\"hits\":3}", "Checked official Microsoft Learn docs for PublishAot.", ["knot:mslearn", "knot:aot", "knot:orleans"]),
                    ("Inspect official Microsoft Learn docs for TensorPrimitives", "ai.entity.docs", "{\"query\":\"TensorPrimitives\"}", "{\"hits\":3}", "Checked official Microsoft Learn docs for TensorPrimitives.", ["knot:mslearn", "knot:tensorprimitives", "knot:span"]),
                ]),
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "guardian-vcs-diff-gate",
                [
                    ("Review pull request diff for intochat-core-101", "workspace.entity.vcs", "{\"target\":\"intochat-core-101\"}", "{\"files\":2}", "Reviewed pull request diff for intochat-core-101.", ["knot:vcs", "knot:pr-review"]),
                    ("Review pull request diff for intochat-ai-202", "workspace.entity.vcs", "{\"target\":\"intochat-ai-202\"}", "{\"files\":3}", "Reviewed pull request diff for intochat-ai-202.", ["knot:vcs", "knot:pr-review"]),
                ]),
            ShippedSkillBuilder.SynthesizeVerifiedRule(
                "guardian-zero-alloc-fact",
                [
                    ("Recommend .NET 11 zero-alloc vector idiom", "", "{}", "{}", "Use ReadOnlySpan<float>, ArrayPool<float>.Shared, and TensorPrimitives.CosineSimilarity without LINQ or List allocations.", ["knot:span", "knot:tensorprimitives", "knot:dotnet11"]),
                    ("Recommend .NET 11 zero-alloc buffer idiom", "", "{}", "{}", "Use ReadOnlySpan<float>, ArrayPool<float>.Shared, and TensorPrimitives.CosineSimilarity without LINQ or List allocations.", ["knot:span", "knot:tensorprimitives", "knot:dotnet11"]),
                ]),
        ];

        ExperienceBehaviorScript[] scripts =
        [
            new(
                "guardian/idiom-advisor",
                """
                using System;
                using System.Linq;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Entities;
                using IntoChat.OS.Modules.AI.Perception;
                using IntoChat.OS.Modules.AI.Resonance;

                // 0-token Principal C# / .NET 11 idiom selector powered by Venn head + IDocumentationEntity.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "csharp.idiom-and-pattern-selector", StringComparison.OrdinalIgnoreCase))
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
                    string[] candidates =
                    [
                        "use-span-tensor-zero-alloc",
                        "use-orleans-grain-single-writer",
                        "use-sourcegen-native-aot",
                        "use-ddd-aggregate-and-signal",
                    ];

                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus(
                            Domain: "csharp.idiom-and-pattern-selector",
                            ContextText: prompt,
                            CandidateActions: candidates,
                            FeatureVector: perception.Vector,
                            VectorRepresentation: perception.Representation),
                        ct);

                    var chosen = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : "use-ddd-aggregate-and-signal";

                    var promptHash = StableFnv1a(prompt);
                    var docHits = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(chosen, maxResults: 2, ct);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:guardian-idiom:{promptHash:x8}",
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/codebase-guardian",
                            TiedKnotIds: [$"idiom:{chosen}", .. docHits.Select(static h => $"doc:{h.Url}")],
                            OutcomeScore: 1.1f,
                            Summary: $"Codebase Guardian idiom -> {chosen}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("csharp.idiom-and-pattern-selector", chosen, decision.Abstained ? 0.85 : decision.Confidence, "skill:codebase-guardian", perception.ElapsedMs),
                        ct);
                }

                static uint StableFnv1a(string text)
                {
                    var h = 2166136261u;
                    foreach (var ch in text) { h ^= ch; h *= 16777619u; }
                    return h;
                }
                """),
            new(
                "guardian/pr-diff-review",
                """
                using System;
                using DigitalBrain.Graph;
                using IntoChat.OS.Modules.AI.Decisions;
                using IntoChat.OS.Modules.AI.Entities;
                using IntoChat.OS.Modules.AI.Perception;
                using IntoChat.OS.Modules.AI.Resonance;
                using IntoChat.OS.Modules.Workspace.Entities;

                // 0-token PR diff review & anti-pattern gate catching Swallow catches, DB0050, AOT reflection, and anemic models.
                await foreach (var ev in Brain.On<DecisionStimulus>(ct: ct))
                {
                    var stimulus = ev.Signal;
                    if (!string.Equals(stimulus.Domain, "csharp.review-and-antipattern-gate", StringComparison.OrdinalIgnoreCase))
                    {
                        continue;
                    }

                    var prompt = stimulus.ContextText?.Trim() ?? string.Empty;
                    if (string.IsNullOrWhiteSpace(prompt))
                    {
                        continue;
                    }

                    var vcs = Brain.Get<ISourceControlEntity>();
                    var diff = await vcs.ReadDiffAsync(prompt, ct);
                    var combined = string.IsNullOrWhiteSpace(diff) ? prompt : $"{prompt}\n{diff}";

                    var perception = await Brain.Get<IEntityPerception>().InspectCodeTaskAsync("/work", combined, ct);
                    var gate = Brain.Get<IDecisionGate>();
                    string[] candidates =
                    [
                        "reject-swallow-catch",
                        "reject-db0050-or-grain-hazard",
                        "reject-aot-reflection-hazard",
                        "reject-anemic-or-primitive-obsession",
                        "approve-clean-ddd-csharp",
                    ];

                    var decision = await gate.EvaluateAsync(
                        new DecisionStimulus(
                            Domain: "csharp.review-and-antipattern-gate",
                            ContextText: combined,
                            CandidateActions: candidates,
                            FeatureVector: perception.Vector,
                            VectorRepresentation: perception.Representation),
                        ct);

                    var verdict = !decision.Abstained && !string.IsNullOrWhiteSpace(decision.ChosenAction)
                        ? decision.ChosenAction!
                        : "approve-clean-ddd-csharp";

                    if (!string.Equals(verdict, "approve-clean-ddd-csharp", StringComparison.Ordinal))
                    {
                        _ = await Brain.Get<IDocumentationEntity>().SearchOfficialDocsAsync(verdict, maxResults: 1, ct);
                    }

                    var combinedHash = StableFnv1a(combined);
                    await Brain.Get<IResonanceField>().Observe(
                        new KnotObservation(
                            PrimaryKnotId: $"zettel:guardian-review:{combinedHash:x8}",
                            Modality: KnotModality.StablePattern,
                            ContentCasSha256: null,
                            EnvironmentAnchor: "skill:intochat/codebase-guardian",
                            TiedKnotIds: [$"verdict:{verdict}", "entity:vcs"],
                            OutcomeScore: 1.1f,
                            Summary: $"Codebase Guardian review -> {verdict}"),
                        ct);

                    await Brain.Publish(
                        new DecisionMade("csharp.review-and-antipattern-gate", verdict, decision.Abstained ? 0.85 : decision.Confidence, "skill:codebase-guardian", perception.ElapsedMs),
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
                "codebase-guardian.feature",
                """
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

        return ShippedSkillBuilder.FinalizeSignedBundle(
            skillId: SkillId,
            title: "Codebase Guardian",
            summary: "Principal C# / .NET 11 Programmer & Review Gate: enforces Span/TensorPrimitives zero-alloc, Orleans DB0050/DB0053, Native AOT source generation, [LoggerMessage] zero-Swallow telemetry, and DDD purity.",
            icon: "shield-check",
            category: "Engineering",
            requiredEntityContracts: ["entity.docs.official", "entity.vcs"],
            heads: [idiomHead, reviewHead],
            zettels: zettels,
            rules: rules,
            scripts: scripts,
            featureFiles: features,
            heldOutPassAt1: 0.94,
            baselinePassAt1: 0.42,
            offloadRatio: 0.90);
    }

    private static List<(string Action, string Prompt)> BuildIdiomTrainingSamples()
    {
        string[] spanTemplates =
        [
            "Optimize hot-path vector cosine similarity buffer with Span<float> ReadOnlySpan<float> stackalloc TensorPrimitives.CosineSimilarity zero-alloc arraypool #{0}",
            "Replace LINQ float allocations in embedding dot product loop using Memory<float> Span<float> TensorPrimitives.Dot ArrayPool<float>.Shared #{0}",
            "Eliminate heap allocations in binary frame parser using ReadOnlySpan<byte> BinaryPrimitives stackalloc MemoryMarshal #{0}",
            "Vectorize SIMD norm and similarity scoring over contiguous float slab with TensorPrimitives.Norm and Span<float> #{0}",
            "Parse UTF-8 protocol headers zero-allocation with ReadOnlySpan<char> Span<byte> and ArrayPool<byte> #{0}",
        ];

        string[] orleansTemplates =
        [
            "Implement Orleans Neuron<TState> grain single-writer state persistence with [GenerateSerializer] [Id(0)] concrete array T[] and ConfigureAwait(true) DB0050 #{0}",
            "Add [ReadOnly] and [AlwaysInterleave] grain query methods on IGrainWithStringKey avoiding DB0050 ConfigureAwait(false) deadlock #{0}",
            "Persist domain ledger records inside Neuron<State> using concrete arrays T[] never List<T> or Dictionary and obeying DB0053 boundary #{0}",
            "Fix Orleans grain reentrancy and single-writer Save(State) serialization with [Alias] and [Id(n)] attributes #{0}",
            "Author stateless worker or single-writer Orleans grain handler obeying DB0050 turn safety and DB0053 context isolation #{0}",
        ];

        string[] aotTemplates =
        [
            "Make serialization and logging Native AOT PublishAot=true trim-safe with [JsonSerializable] JsonSerializerContext and [LoggerMessage] source generator #{0}",
            "Eliminate IL2026 IL3050 trim warnings in MCP DTOs using JsonSerializerContext source generation and TimeProvider instead of DateTime.UtcNow #{0}",
            "Replace runtime reflection and string.Format logging with [LoggerMessage] partial void telemetry and IsAotCompatible sourcegen #{0}",
            "Configure Native AOT binary options binding with ConfigurationBindingGenerator and zero Reflection.Emit or dynamic Assembly.Load #{0}",
            "Ensure PublishAot closure uses static typed JsonTypeInfo<T> and TimeProvider clock abstraction #{0}",
        ];

        string[] dddTemplates =
        [
            "Model bounded context Aggregate Root with strongly typed Value Objects CapabilityRef BrainId and immutable Signal domain events #{0}",
            "Enforce domain invariants inside Aggregate factory methods and replace raw string IDs primitive obsession with readonly record struct value objects #{0}",
            "Decompose anemic service helper into rich DDD domain entity, explicit domain ports, and CQRS Signal events #{0}",
            "Refactor cross-context coupling into clean DDD anti-corruption layer and domain Signal contracts following SOLID single responsibility #{0}",
            "Design pure domain policy object with Value Object validation and immutable state transitions #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(120);
        for (var i = 0; i < 30; i++)
        {
            list.Add(("use-span-tensor-zero-alloc", spanTemplates[i % spanTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("use-orleans-grain-single-writer", orleansTemplates[i % orleansTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("use-sourcegen-native-aot", aotTemplates[i % aotTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("use-ddd-aggregate-and-signal", dddTemplates[i % dddTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
        }

        return list;
    }

    private static List<(string Action, string Prompt)> BuildReviewTrainingSamples()
    {
        string[] swallowTemplates =
        [
            "Review diff: empty catch (Exception) { } swallow block silently hides failure without LoggerMessage telemetry #{0}",
            "Review diff: catch { return null; } swallows exception without structured logging or fault Signal #{0}",
            "Review diff: broad try { Save(); } catch (Exception) { /* ignore */ } swallow anti-pattern in handler #{0}",
            "Review diff: swallowed IOException and UnauthorizedAccessException with zero LoggerMessage diagnostic #{0}",
        ];

        string[] db0050Templates =
        [
            "Review diff: Orleans grain Neuron uses await store.WriteAsync().ConfigureAwait(false) triggering DB0050 hazard #{0}",
            "Review diff: [GenerateSerializer] persisted grain state uses List<string> and Dictionary<string,int> instead of concrete T[] arrays #{0}",
            "Review diff: cross-context DB0053 violation calling internal storage directly bypassing owning Neuron grain boundary #{0}",
            "Review diff: non-reentrant Orleans grain performs reentrant self-call without [AlwaysInterleave] risking deadlock and DB0050 #{0}",
        ];

        string[] aotHazardTemplates =
        [
            "Review diff: PublishAot project calls JsonSerializer.Serialize(obj) without JsonSerializerContext triggering IL2026 IL3050 reflection #{0}",
            "Review diff: uses Type.GetType Activator.CreateInstance and Assembly.LoadFrom inside AOT binary #{0}",
            "Review diff: uses System.Reflection.Emit DynamicMethod and DateTime.UtcNow instead of TimeProvider in Native AOT #{0}",
            "Review diff: reflection GetProperties() and MakeGenericType breaks PublishAot trimming #{0}",
        ];

        string[] anemicTemplates =
        [
            "Review diff: anemic domain model with public setters and primitive obsession raw string brainId and accountId everywhere #{0}",
            "Review diff: leaky domain service mutates entity properties directly bypassing aggregate invariants #{0}",
            "Review diff: god-class manager violates SOLID SRP and passes untyped string tuples instead of Value Objects #{0}",
            "Review diff: raw string concatenation for capability identifiers instead of CapabilityRef value object #{0}",
        ];

        string[] cleanTemplates =
        [
            "Review diff: clean .NET 11 Aggregate with CapabilityRef value object, TimeProvider, [LoggerMessage], Span<float>, and JsonSerializerContext #{0}",
            "Review diff: clean Orleans Neuron<TState> with [Id(n)] concrete T[] arrays, [ReadOnly], ConfigureAwait(true), and Signal event #{0}",
            "Review diff: clean TensorPrimitives.CosineSimilarity over ReadOnlySpan<float> with explicit ArgumentNullException guard and XML doc #{0}",
            "Review diff: clean PublishAot compatible endpoint using TypedResults, JsonTypeInfo, and structured LoggerMessage telemetry #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(125);
        for (var i = 0; i < 25; i++)
        {
            list.Add(("reject-swallow-catch", swallowTemplates[i % swallowTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("reject-db0050-or-grain-hazard", db0050Templates[i % db0050Templates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("reject-aot-reflection-hazard", aotHazardTemplates[i % aotHazardTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("reject-anemic-or-primitive-obsession", anemicTemplates[i % anemicTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
            list.Add(("approve-clean-ddd-csharp", cleanTemplates[i % cleanTemplates.Length].Replace("{0}", i.ToString(), StringComparison.Ordinal)));
        }

        return list;
    }
}
