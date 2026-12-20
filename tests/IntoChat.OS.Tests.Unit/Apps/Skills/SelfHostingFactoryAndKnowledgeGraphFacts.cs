using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Skills;
using IntoChat.OS.Modules.AI.Decisions;
using IntoChat.OS.Modules.AI.Perception;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Apps.Skills;

public sealed class SelfHostingFactoryAndKnowledgeGraphFacts
{
    private static readonly BrainId OwnerBrain = new("owner-selfhost");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void AllFourSelfHostingFactoryScriptsCompileWithValidCapabilities()
    {
        var bundle = SelfHostingFactorySkill.Bundle;
        Assert.Equal(4, bundle.Scripts.Length);
        Assert.Contains("ai.decision-gate", bundle.Manifest.RequiredEntityContracts);
        Assert.Contains("ai.training-gym", bundle.Manifest.RequiredEntityContracts);
        Assert.Equal(5, bundle.Manifest.ZettelCount);

        foreach (var script in bundle.Scripts)
        {
            var compiled = AppPackageCompiler.Shared.CompileBehaviorScript(script.ScriptId, script.Source);
            Assert.True(compiled.Succeeded, $"'{script.ScriptId}' failed Roslyn compilation: {string.Join("; ", compiled.Errors)}");
            Assert.True(compiled.Capabilities.IsValid, $"'{script.ScriptId}' invalid capabilities: {string.Join("; ", compiled.Capabilities.ValidationErrors)}");
        }
    }

    [Fact]
    public async Task PortableKnowledgeGraph_RoundTripsWhatWeightsAndHowThroughResonanceField()
    {
        var box = new StrongBox<TestOS>();
        var services = new ServiceCollection()
            .AddSingleton<IntoChat.OS.Modules.AI.Memory.IMemoryEmbedder>(new IntoChat.OS.Modules.AI.Memory.HybridMemoryEmbedder())
            .AddSingleton<ISimulatedScriptRunner>(new SimulationScriptRunner())
            .AddSingleton(TimeProvider.System)
            .AddSingleton(_ => box.Value!.Edge)
            .AddSingleton(_ => box.Value!.Proxies)
            .BuildServiceProvider();

        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = OwnerBrain;
            o.Services = services;
        })
        .Register<BrainMindNeuron>()
        .Register<ResonanceFieldNeuron>()
        .Register<BehaviorHostNeuron>();
        box.Value = os;

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var field = os.Brain.Get<IResonanceField>();

        var sampleScript = """
            using DigitalBrain;
            using IntoChat.OS.Modules.AI.Memory;
            await foreach (var ev in Brain.On<WorkChanged>(ct: ct)) { _ = Brain.Get<IWork>(); }
            """;

        var pkg = new PortableKnowledgeGraph(
            PackId: "into.swe.intochat-core",
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: "IntoChat Core SWE Pack",
            Domain: "swe",
            ExportedAtUnixMs: 1_760_000_000_000L,
            SharedNeurons: [new SharedNeuronBinding("ai.work", "IntoChat.OS.Modules.AI.Memory.IWork", "default", ["*"])],
            Zettels: [new GiExportedZettel("zettel:swe-core-law", "Keep neurons <= 250 LOC and orchestrate cross-domain flows in C# ISkill scripts.", KnotModality.StablePattern, "pack:into.swe.intochat-core", ["knot:swe", "knot:ddd"], 1.25f)],
            Synapses:
            [
                new WeightedKnowledgeSynapse("knot:swe", "tool:codegraph_explore", 0.92f, "excitatory", 5),
                new WeightedKnowledgeSynapse("ctx:swe:hydrogen", "model:hydrogen", -1.0f, "inhibitory", 1, "Forbidden by R4"),
            ],
            Recipes: [new CombinatorialRecipe("swe:codegraph-first", "engineering-task", ["roslyn.codegraph", "ai.entity.docs"], ["call:codegraph_explore", "call:mslearn"], 0.95f)],
            Rules: [],
            Scripts: [new PortableKnowledgeScript("swe/test-hook", sampleScript, EmbeddedScriptReader.ComputeSha256(sampleScript), ["work.changed"], ["IntoChat.OS.Modules.AI.Memory.IWork"])],
            FeatureSpecs: []);

        var imported = await field.ImportKnowledgeGraph(pkg, mountScripts: true, Ct);
        Assert.True(imported >= 4);

        var exported = await field.ExportKnowledgeGraph("into.swe.intochat-core", domainPrefix: "swe", minQualityScore: 0.8f, Ct);
        Assert.Equal("into.swe.intochat-core", exported.PackId);
        Assert.Contains(exported.Zettels, static z => z.KnotId == "zettel:swe-core-law");
        Assert.Contains(exported.Synapses, static s => s.FromKnotId == "knot:swe" && s.ToKnotId == "tool:codegraph_explore" && s.Weight > 0f);
        Assert.Contains(exported.Synapses, static s => s.FromKnotId == "ctx:swe:hydrogen" && s.Weight < 0f);
        Assert.Contains(exported.Scripts, static s => s.ScriptId == "swe/test-hook");
        Assert.NotEmpty(exported.Recipes);
    }

    [Fact]
    public async Task PortableKnowledgeGraph_TransfersCompiledDecisionHeadsToColdBrainWithZeroFoilFalsePositives()
    {
        const string domain = "intochat/codebase-guardian";
        await using var source = CreateTransferTestOS(new BrainId("source-kg"));
        using var srcOwner = source.Edge.Enter(TestCallers.Stand(source.Edge.Person("owner", "owner", new BrainId("source-kg")), Standing.Owner));
        await TrainGuardianHeadAsync(source.Brain.Get<IDecisionGate>(), domain);
        var exported = await source.Brain.Get<IResonanceField>().ExportKnowledgeGraph("into.guardian.v2", domainPrefix: domain, minQualityScore: 0.5f, Ct);
        Assert.NotNull(exported.DecisionHeads);
        Assert.Contains(exported.DecisionHeads, static h => h.Domain == domain && h.WeightsSha256.Length == 64);

        await using var target = CreateTransferTestOS(new BrainId("target-kg"));
        using var dstOwner = target.Edge.Enter(TestCallers.Stand(target.Edge.Person("owner", "owner", new BrainId("target-kg")), Standing.Owner));
        _ = await target.Brain.Get<IResonanceField>().ImportKnowledgeGraph(exported, mountScripts: true, Ct);

        var gym = target.Brain.Get<ITrainingGym>();
        var heldOut = await gym.EvaluateHeldOut(1, CreateHeldOutEpisodes(domain), Ct);
        Assert.True(heldOut.HeldOutPassAt1 >= 0.90, $"Expected HeldOutPassAt1 >= 0.90, got {heldOut.HeldOutPassAt1:F2}");

        var gate = target.Brain.Get<IDecisionGate>();
        string[] foils = ["Write a haiku about cherry blossoms in spring", "Recommend a 20-minute pasta dinner recipe"];
        foreach (var foil in foils)
        {
            var res = await gate.EvaluateAsync(new DecisionStimulus(domain, foil, ["audit.roslyn", "audit.arch"]), Ct);
            Assert.True(res.Abstained, $"Foil '{foil}' should abstain, got '{res.ChosenAction}'");
        }
    }

    private static TestOS CreateTransferTestOS(BrainId brainId)
    {
        var box = new StrongBox<TestOS>();
        var services = new ServiceCollection()
            .AddSingleton<ISimulatedScriptRunner>(new SimulationScriptRunner())
            .AddSingleton(TimeProvider.System)
            .AddSingleton(_ => box.Value!.Edge)
            .AddSingleton(_ => box.Value!.Proxies)
            .BuildServiceProvider();
        var os = TestOS.Local(o => { o.DefaultBrain = brainId; o.Services = services; })
            .Register<BrainMindNeuron>()
            .Register<ResonanceFieldNeuron>()
            .Register<BehaviorHostNeuron>()
            .Register<DecisionGateNeuron>()
            .Register<TrainingGymNeuron>()
            .Register<EntityPerceptionNeuron>();
        box.Value = os;
        return os;
    }

    private static async Task TrainGuardianHeadAsync(IDecisionGate gate, string domain)
    {
        string[] roslynPrompts = [
            "Run Roslyn analyzer check on C# grain file for DB0060 comments",
            "Audit C# neuron class for DB0050 ConfigureAwait violation",
            "Inspect C# source file for DB0061 line count and Roslyn diagnostics",
            "Check C# method length DB0062 with Roslyn analyzer"
        ];
        string[] archPrompts = [
            "Verify Orleans contracts assembly dependency boundaries in csproj",
            "Audit architecture test suite for illegal cross-module csproj reference",
            "Check Contracts assembly parity and ForwardedTypes.txt architecture rules",
            "Validate DDD module isolation in architecture unit tests"
        ];
        for (var round = 0; round < 3; round++)
        {
            for (var i = 0; i < 4; i++)
            {
                await gate.RecordOutcomeAsync(new DecisionOutcome(domain, roslynPrompts[i], "audit.roslyn", 1.0), Ct);
                await gate.RecordOutcomeAsync(new DecisionOutcome(domain, archPrompts[i], "audit.arch", 1.0), Ct);
            }
        }
        var head = await gate.CompileHeadAsync(domain, Ct);
        Assert.Equal(64, head.WeightsSha256.Length);
    }

    private static CurriculumEpisode[] CreateHeldOutEpisodes(string domain)
    {
        var spec1 = "{\"expectedAction\":\"audit.roslyn\",\"candidateActions\":[\"audit.roslyn\",\"audit.arch\"]}";
        var spec2 = "{\"expectedAction\":\"audit.arch\",\"candidateActions\":[\"audit.roslyn\",\"audit.arch\"]}";
        return
        [
            new CurriculumEpisode("ep-h1", domain, CurriculumSplit.HeldOutReport, "Run Roslyn analyzer check on C# grain file for DB0060", spec1, "intochat"),
            new CurriculumEpisode("ep-h2", domain, CurriculumSplit.HeldOutReport, "Verify Orleans contracts assembly dependency boundaries in csproj", spec2, "intochat")
        ];
    }
}
