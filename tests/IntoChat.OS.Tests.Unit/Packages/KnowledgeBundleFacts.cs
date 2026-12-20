using System.Runtime.CompilerServices;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Graph;
using DigitalBrain.Neurons;
using DigitalBrain.Runtime.Synapses;
using DigitalBrain.Scripting;
using DigitalBrain.Testing;
using IntoChat.OS.Modules.AI.Resonance;
using IntoChat.OS.Modules.AI.Resonance.Application;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Apps.Packages;
using IntoChat.OS.Modules.Apps.Scripts;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Packages;

public sealed class KnowledgeBundleFacts
{
    private static readonly BrainId OwnerBrain = new("owner-kb");
    private static CancellationToken Ct => TestContext.Current.CancellationToken;
    [Fact]
    public void Pack_blocks_vault_or_pii_tokens_fail_closed()
    {
        var service = new KnowledgeBundleService();
        var chunks = new[]
        {
            new KnowledgeBundleChunk("c1", "Credentials", "Never ship pinvault://secret/key in a bundle", ""),
        };

        var (succeeded, archiveBytes, _, error) = service.Pack("acme.docs", "1.0.0", "docs", chunks);
        Assert.False(succeeded);
        Assert.Null(archiveBytes);
        Assert.Contains("Vault/PII", error!, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Install_and_uninstall_purges_provenance_without_touching_user_memories()
    {
        var index = new KnowledgeBundleProvenanceIndex();
        index.AddItem("user:note-1", "My personal meeting notes", provenanceTag: null, isUserAuthored: true);

        var service = new KnowledgeBundleService(provenanceIndex: index);
        var chunks = new[]
        {
            new KnowledgeBundleChunk("c1", "Architecture", "IntoChat uses a four-plane settings model.", ""),
            new KnowledgeBundleChunk("c2", "Security", "Secrets stay in Plane 4 custody.", ""),
        };

        var (packed, archiveBytes, manifest, packError) = service.Pack("acme.arch-kb", "1.0.0", "arch", chunks);
        Assert.True(packed, packError);
        Assert.NotNull(archiveBytes);
        Assert.Equal("package:acme.arch-kb@1.0.0", manifest!.ProvenanceTag);

        var install = service.Install(archiveBytes!, "brain-1");
        Assert.True(install.Succeeded, install.Error);
        Assert.Equal(2, install.IngestedChunks);
        Assert.Equal(3, install.VfsPaths.Length);
        Assert.Equal(3, index.ListAll().Count);

        var uninstall = service.Uninstall("acme.arch-kb", "1.0.0");
        Assert.True(uninstall.Succeeded);
        Assert.Equal(2, uninstall.RemovedChunks);
        Assert.Equal(3, uninstall.RemovedVfsPaths);

        var remaining = index.ListAll();
        Assert.Single(remaining);
        Assert.Equal("user:note-1", remaining[0].ItemId);
        Assert.True(remaining[0].IsUserAuthored);
    }

    [Fact]
    public async Task KnowledgePackagerNeuron_installs_chunks_and_PortableKnowledgeGraph_into_ResonanceField_and_inhibits_on_uninstall()
    {
        var box = new StrongBox<TestOS>();
        var services = new ServiceCollection()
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
        .Register<BehaviorHostNeuron>()
        .Register<KnowledgePackagerNeuron>();
        box.Value = os;

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", OwnerBrain), Standing.Owner));
        var packager = os.Brain.Get<IKnowledgePackager>(new NeuronId(OwnerBrain, "apps.knowledge-packager", "main"));
        var field = os.Brain.Get<IResonanceField>();

        var overlay = new PortableKnowledgeGraph(
            PackId: "into.swe.kb-test",
            Version: PortableKnowledgeGraph.CurrentSchemaVersion,
            Title: "KB Test Graph",
            Domain: "swe",
            ExportedAtUnixMs: 1_760_000_000_000L,
            SharedNeurons: [],
            Zettels: [],
            Synapses: [new WeightedKnowledgeSynapse("knot:swe", "tool:codegraph_explore", 0.94f, "excitatory", 3, "Use Codegraph first")],
            Recipes: [new CombinatorialRecipe("swe:codegraph-kb", "swe", ["roslyn.codegraph"], ["call:codegraph_explore"], 0.95f)],
            Rules: [],
            Scripts: [],
            FeatureSpecs: []);

        var svc = new KnowledgeBundleService();
        var (packed, archiveBytes, _, err) = svc.Pack(
            "into.swe.kb-test",
            "1.0.0",
            "swe",
            [new KnowledgeBundleChunk("c1", "DDD Rule", "Keep neurons <= 250 LOC and orchestrate workflows in C# skills.", "", Tags: ["swe", "ddd"])],
            graphOverlay: overlay);
        Assert.True(packed, err);

        var installed = await packager.InstallBundle(archiveBytes!, Ct);
        Assert.True(installed.Succeeded, installed.Error);
        Assert.Equal(1, installed.IngestedChunks);

        var exported = await field.ExportKnowledgeGraph("into.swe.kb-test", domainPrefix: "swe", minQualityScore: 0.8f, Ct);
        Assert.Contains(exported.Zettels, static z => z.KnotId == "zettel:package:into.swe.kb-test@1.0.0:c1");
        Assert.Contains(exported.Synapses, static s => s.FromKnotId == "knot:swe" && s.ToKnotId == "tool:codegraph_explore");

        var uninstalled = await packager.UninstallBundle("into.swe.kb-test", "1.0.0", Ct);
        Assert.True(uninstalled.Succeeded);
        var postUninstall = await field.ExportKnowledgeGraph("into.swe.kb-test", domainPrefix: "into.swe.kb-test", minQualityScore: 0.8f, Ct);
        Assert.Contains(postUninstall.Synapses, static s => s.ToKnotId == "zettel:package:into.swe.kb-test@1.0.0:c1" && s.Weight < 0f);
    }
}
