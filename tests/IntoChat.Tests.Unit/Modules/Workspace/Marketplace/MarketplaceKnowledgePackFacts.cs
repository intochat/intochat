using DigitalBrain;
using IntoChat.Capabilities.Mesh;
using IntoChat.Graph;
using IntoChat.Testing;
using IntoChat.Apps.Marketplace;
using IntoChat.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.Tests.Unit.Modules.Workspace.Marketplace;

public sealed class MarketplaceKnowledgePackFacts
{
    private static readonly NeuronId MarketplaceId = new(new BrainId("system"), "apps.marketplace", "main");

    [Fact]
    public async Task MarketplaceGrain_RoundTripsKnowledgePacks_EnforcesAuth_AndRanksByTrust()
    {
        var services = new ServiceCollection()
            .AddSingleton(new FeatureCatalog([typeof(IntoChat.Modules.Apps.WorkspaceModule).Assembly]))
            .BuildServiceProvider();
        await using var os = TestHost.Local(o => o.Services = services).RegisterCatalog();
        using var __ = services;
        var marketplace = os.Get<IMarketplace>(MarketplaceId);
        var cidA = new string('a', 64);
        var cidB = new string('b', 64);
        var packA = CreateSamplePack(cidA, "alice", "Orleans AOT Pack", "1.0.0", new string('1', 64), 150, 420, [1, 2, 3, 4]);
        var packB = CreateSamplePack(cidB, "bob", "Aspire Telemetry Pack", "1.1.0", new string('2', 64), 80, 190, [5, 6, 7, 8]);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => marketplace.UpsertKnowledgePack(packA));

        using (os.Edge.Enter(os.Edge.Person("alice", "acct-alice", new BrainId("alice"))))
        {
            await marketplace.UpsertKnowledgePack(packA);
            await marketplace.UpsertKnowledgePack(packB);
            var list = await marketplace.ListKnowledgePacks();
            Assert.Equal(2, list.Length);
            Assert.Equal("Orleans AOT Pack", (await marketplace.ReadKnowledgePack(cidA))!.Name);

            var ranked = MarketplaceApp.RankKnowledgePacksByTrust(list, [new TrustEdge(0, 1, 1.0)], [], new HashSet<int>(), [0.2, 0.8]);
            Assert.Equal(cidA, ranked[0].Pack.PackCid.Value);
            Assert.Equal(cidB, ranked[1].Pack.PackCid.Value);
            Assert.True(ranked[0].TrustScore > ranked[1].TrustScore);
        }
    }

    private static KnowledgePackManifest CreateSamplePack(
        string cid, string author, string name, string version, string csrCid, int chunks, long bytes, byte[] sig)
        => new(new ShardCid(cid), new BrainId(author), name, version, new ShardCid(csrCid), chunks, bytes, DateTimeOffset.UtcNow, sig);
}
