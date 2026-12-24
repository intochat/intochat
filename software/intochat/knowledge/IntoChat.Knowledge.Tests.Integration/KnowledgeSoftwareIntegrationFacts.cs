using DigitalBrain;
using IntoChat.Graph;
using IntoChat.Knowledge;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace IntoChat.Knowledge.Tests.Integration;

public sealed class KnowledgeSoftwareIntegrationFacts
{
    [Fact]
    public async Task KnowledgeSoftwareBootsInOrleansTestClusterAndRoundTripsKnowledgeGraph()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var harness = await SoftwareTestHarness<KnowledgeSoftware>.StartAsync(
            SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: ct);

        Assert.Equal(SoftwareRuntimeMode.OrleansTestCluster, harness.Mode);
        Assert.Equal(new BrainId("owner"), harness.Brain.Id);

        var services = new ServiceCollection();
        KnowledgeSoftware.ConfigureServices(services, new ConfigurationBuilder().Build());
        using var provider = services.BuildServiceProvider();

        var arenaHost = provider.GetRequiredService<KnowledgeArenaHost>();
        var csrStore = provider.GetRequiredService<IGraphBCsrStore>();

        await arenaHost.ObserveAsync(
            harness.Brain.Id,
            new KnotObservation(
                PrimaryKnotId: "cluster:zettel:1",
                Modality: KnotModality.Text,
                ContentCasSha256: null,
                EnvironmentAnchor: "integration",
                TiedKnotIds: ["orleans", "graphb"],
                Summary: "Verified Graph B in OrleansTestCluster."),
            ct);

        var consolidated = await arenaHost.ConsolidateAsync(harness.Brain.Id, ct);
        Assert.Equal("owner", consolidated.BrainId);
        Assert.True(consolidated.NodeCount >= 3);
        Assert.NotNull(await csrStore.TryLoadSnapshotAsync(harness.Brain.Id, ct));

        var pack = await arenaHost.ExportPackAsync(harness.Brain.Id, "cluster-pack", ct: ct);
        Assert.Equal("cluster-pack", pack.PackId);
        Assert.NotEmpty(pack.Zettels);
    }
}
