using System.Numerics.Tensors;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using IntoChat.Graph;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Decisions;
using IntoChat.Modules.AI.Resonance;

namespace IntoChat.Knowledge.Packs;

public static partial class FlagshipKnowledgePackCatalog
{
    public const string ZettelkastenPackId = "intochat/kp-zettelkasten-epistemic-memory";
    public const string DotNetAotPackId = "intochat/kp-dotnet11-native-aot-systems";
    public const string OrleansPackId = "intochat/kp-orleans-distributed-actors";
    public const string DigitalBrainPackId = "intochat/kp-digitalbrain-dgi-physics";
    public const string CleanArchPackId = "intochat/kp-clean-architecture-ddd-refactoring";

    private const int HeadDim = 64;

    private static readonly PackSpec[] Specs =
    [
        new(ZettelkastenPackId, "Zettelkasten Epistemic Memory", "knowledge.zettelkasten", "ai.resonance-field", "IResonanceField",
            "zettel:atomic-note", "Each zettel stores one atomic claim with an explicit anchor.",
            "zettel:bidirectional-link", "Connect atomic zettels through typed excitatory and inhibitory synapses.",
            "zettel:anti-blob-dump", "Reject monolithic transcript dumps that mix private episodes with permanent notes.",
            "recipe:zettelkasten-capture", "distill atomic knowledge zettel with epistemic provenance",
            "rule:zettelkasten-atomicity", "ctx.HasAnchor && ctx.ClaimCount == 1 && !ctx.ContainsPii",
            "script:zettelkasten-guard", "Brain.On<KnotObservation>(o => o.KnotId.StartsWith(\"zettel:\", StringComparison.Ordinal));",
            "Feature: Zettelkasten Epistemic Atomicity\n  Scenario: Preserve atomic claim with inhibitory anti-blob guard\n    Given an incoming knowledge observation\n    When the note contains one atomic claim\n    Then bind excitatory synapse and inhibit monolithic dumps",
            "kp.zettelkasten", "action:bind-atomic-zettel", 0.018),

        new(DotNetAotPackId, ".NET 11 Native AOT Systems", "eng.dotnet-aot", "ai.decision-gate", "IDecisionGate",
            "aot:source-gen-json", "Use JsonSerializerContext source generation for all AOT serialization.",
            "aot:zero-reflection-di", "Register concrete services statically without runtime reflection scanning.",
            "aot:anti-dynamic-emit", "Reject Reflection.Emit and IL2xxx suppressions in Native AOT assemblies.",
            "recipe:aot-json-context", "configure net11 native aot source generated json serializer context",
            "rule:aot-zero-trim-warnings", "ctx.IsAotCompatible && ctx.TrimWarnings == 0 && !ctx.UsesReflectionEmit",
            "script:aot-audit", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.dotnet-aot\");",
            "Feature: Native AOT Trim and Reflection Hygiene\n  Scenario: Enforce source-generated serialization\n    Given a .NET 11 Native AOT assembly\n    When JSON serialization is required\n    Then bind JsonSerializerContext and inhibit dynamic reflection",
            "kp.dotnet-aot", "action:enforce-aot-sourcegen", 0.015),

        new(OrleansPackId, "Orleans Distributed Actors", "eng.orleans", "ai.knowledge-graph", "IKnowledgeGraph",
            "orleans:grain-single-threaded", "Each Orleans grain executes one turn at a time with turnkey activation.",
            "orleans:persistent-state", "Persist durable aggregate state via IPersistentState without blocking locks.",
            "orleans:anti-configure-await-false", "Reject ConfigureAwait(false) inside Orleans grains to preserve task scheduler affinity.",
            "recipe:orleans-actor-design", "design stateful orleans grain aggregate without grain suffix or configureawait false",
            "rule:orleans-scheduler-affinity", "ctx.IsGrain && !ctx.UsesConfigureAwaitFalse && !ctx.HasGrainSuffix",
            "script:orleans-guard", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.orleans\");",
            "Feature: Orleans Actor Scheduler Affinity\n  Scenario: Protect grain turn execution\n    Given a stateful domain aggregate grain\n    When awaiting asynchronous storage calls\n    Then preserve Orleans scheduler context and inhibit ConfigureAwait(false)",
            "kp.orleans", "action:preserve-grain-scheduler", 0.021),

        new(DigitalBrainPackId, "DigitalBrain DGI Physics", "eng.digitalbrain", "ai.resonance-field", "IResonanceField",
            "dgi:wave-propagation", "Propagate activation energy across sparse CSR synapses with bounded decay.",
            "dgi:venn-abers-abstention", "Calibrate System-1 decisions with Venn-Abers intervals and abstain on uncertainty.",
            "dgi:anti-uncalibrated-fire", "Reject uncalibrated fast-path firing when counterfactual foil confidence is low.",
            "recipe:dgi-resonance-gate", "propagate digitalbrain resonance wave through calibrated venn abers decision gate",
            "rule:dgi-calibration-bound", "ctx.ReportEce <= 0.03 && ctx.AbstainsOnCounterfactual",
            "script:dgi-gate", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.digitalbrain\");",
            "Feature: DigitalBrain Calibrated Fast-Path Gate\n  Scenario: Abstain on out-of-distribution counterfactuals\n    Given a calibrated Rank16BilinearAwr decision head\n    When an unrelated counterfactual foil arrives\n    Then abstain with zero false positives",
            "kp.digitalbrain", "action:propagate-calibrated-wave", 0.014),

        new(CleanArchPackId, "Clean Architecture & DDD Refactoring", "eng.clean-arch", "ai.decision-gate", "IDecisionGate",
            "ddd:pure-contracts", "Keep contract assemblies pure with zero implementation or infrastructure references.",
            "ddd:zero-trash-slice", "Migrate all callers and delete superseded abstractions in the same atomic slice.",
            "ddd:anti-leaky-shim", "Reject dead compatibility shims and cross-layer infrastructure leaks.",
            "recipe:ddd-atomic-refactor", "extract pure contracts and delete superseded shims in one atomic slice",
            "rule:ddd-zero-trash", "ctx.ContractsArePure && ctx.DeadShimsDeleted && ctx.AllCallersMigrated",
            "script:ddd-ratchet", "Brain.On<DecisionStimulus>(s => s.Domain == \"kp.clean-arch\");",
            "Feature: Clean Architecture Zero-Trash Refactoring\n  Scenario: Enforce pure contracts and atomic cleanup\n    Given a bounded-context refactoring slice\n    When introducing a new contract\n    Then migrate all callers and delete obsolete shims immediately",
            "kp.clean-arch", "action:enforce-zero-trash-slice", 0.019),
    ];

    private static PackSpec[] GetAllSpecs() => [.. Specs, .. SpecsSixToTen];

    public static IReadOnlyList<PortableKnowledgeGraph> GetAllPacks(TimeProvider? clock = null)
    {
        var specs = GetAllSpecs();
        var list = new PortableKnowledgeGraph[specs.Length];
        for (var i = 0; i < specs.Length; i++)
        {
            list[i] = BuildFromSpec(specs[i], clock);
        }

        return list;
    }

    public static PortableKnowledgeGraph BuildPack(string packId, TimeProvider? clock = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(packId);
        foreach (var spec in GetAllSpecs())
        {
            if (string.Equals(spec.PackId, packId.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                return BuildFromSpec(spec, clock);
            }
        }

        throw new KeyNotFoundException($"Unknown flagship knowledge pack '{packId}'.");
    }

    public static string SerializePack(PortableKnowledgeGraph pack)
    {
        ArgumentNullException.ThrowIfNull(pack);
        return JsonSerializer.Serialize(pack, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph);
    }

    public static PortableKnowledgeGraph DeserializePack(string json)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(json);
        return JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph)
            ?? throw new JsonException("Failed to deserialize PortableKnowledgeGraph.");
    }

    private static PortableKnowledgeGraph BuildFromSpec(PackSpec s, TimeProvider? clock)
    {
        var nowMs = (clock ?? TimeProvider.System).GetUtcNow().ToUnixTimeMilliseconds();
        var scriptSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s.ScriptSource)));
        var weights = HashEmbed(s.TriggerContext, HeadDim);
        var weightsSha = Convert.ToHexString(SHA256.HashData(MemoryMarshal.AsBytes(weights.AsSpan())));

        var head = new CompiledDecisionHeadDto(
            HeadId: $"head:{s.HeadDomain}:v1",
            Domain: s.HeadDomain,
            HeadKind: "Rank16BilinearAwr",
            VectorTagProfile: "canonical-64",
            ReaderRevision: 1,
            Representation: "hash-embed-64",
            Dimensions: HeadDim,
            Actions: [s.PrimaryAction],
            Weights: weights,
            Biases: [0.0f],
            Temperature: 0.5f,
            AbstentionThreshold: 0.75f,
            ReportEce: s.Ece,
            IsCalibrated: true,
            WeightsSha256: weightsSha)
        {
            OwnerSkillId = s.PackId,
        };

        return new PortableKnowledgeGraph(
            PackId: s.PackId,
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: s.Title,
            Domain: s.Domain,
            ExportedAtUnixMs: nowMs,
            SharedNeurons: [new SharedNeuronBinding(s.NeuronType, s.ContractType, "main", ["evaluate", "observe"])],
            Zettels:
            [
                new GiExportedZettel(s.Zettel1Id, s.Zettel1Text, KnotModality.Text, s.Domain, [s.Zettel2Id]),
                new GiExportedZettel(s.Zettel2Id, s.Zettel2Text, KnotModality.Text, s.Domain, [s.Zettel1Id]),
                new GiExportedZettel(s.AntiZettelId, s.AntiZettelText, KnotModality.Text, s.Domain, []),
            ],
            Synapses:
            [
                new WeightedKnowledgeSynapse(s.Zettel1Id, s.Zettel2Id, 0.92f, "excitatory", 5, "ASD-STE100 verified reinforcement"),
                new WeightedKnowledgeSynapse(s.Zettel1Id, s.AntiZettelId, -1.0f, "inhibitory", 5, "Hard inhibitory guardrail"),
            ],
            Recipes: [new CombinatorialRecipe(s.RecipeId, s.TriggerContext, [s.ContractType], [s.Zettel1Id, s.Zettel2Id], 0.96f, s.ScriptId)],
            Rules: [new GiExportedRule(s.RuleId, s.RuleExpr, 5, [], 0.98f, 1, [s.Zettel1Id, s.Zettel2Id])],
            Scripts: [new PortableKnowledgeScript(s.ScriptId, s.ScriptSource, scriptSha, [s.HeadDomain], [s.ContractType])],
            FeatureSpecs: [s.FeatureSpec],
            DecisionHeads: [head]);
    }

    private static float[] HashEmbed(string text, int dim)
    {
        var vec = new float[dim];
        var h = 2166136261u;
        foreach (var ch in text)
        {
            h = (h ^ ch) * 16777619u;
            vec[h % (uint)dim] += (h & 1u) == 0 ? 1f : -1f;
        }

        var norm = TensorPrimitives.Norm(vec);
        if (norm > 1e-6f) { TensorPrimitives.Divide(vec, norm, vec); }
        return vec;
    }

    private sealed record PackSpec(
        string PackId, string Title, string Domain, string NeuronType, string ContractType,
        string Zettel1Id, string Zettel1Text, string Zettel2Id, string Zettel2Text,
        string AntiZettelId, string AntiZettelText, string RecipeId, string TriggerContext,
        string RuleId, string RuleExpr, string ScriptId, string ScriptSource,
        string FeatureSpec, string HeadDomain, string PrimaryAction, double Ece);
}
