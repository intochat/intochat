using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using DigitalBrain.Graph;
using IntoChat.Mesh.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBDecentralizedFacts
{
    [Fact]
    public void ComputeEigenTrust_ConvergesPositiveTrustTowardsEndorsedPeer()
    {
        TrustEdge[] positive =
        [
            new(0, 1, 1.0),
            new(1, 2, 1.0),
            new(2, 1, 1.0),
            new(0, 2, 0.2),
        ];
        double[] preTrust = [1.0, 0.0, 0.0];

        var scores = TrustGraphRanking.ComputeEigenTrust(3, positive, [], new HashSet<int>(), preTrust);

        Assert.Equal(3, scores.Length);
        Assert.InRange(scores.Sum(), 0.9999, 1.0001);
        Assert.True(scores[1] > scores[2]);
        Assert.True(scores[1] > scores[0]);
    }

    [Fact]
    public void ComputeEigenTrust_PenalizesTargetWithNegativeDistrustEdges()
    {
        TrustEdge[] positive =
        [
            new(0, 1, 1.0),
            new(0, 2, 1.0),
            new(1, 2, 1.0),
            new(2, 1, 1.0),
        ];
        TrustEdge[] negative = [new(0, 2, 1.0), new(1, 2, 1.0)];
        double[] preTrust = [1.0, 0.0, 0.0];

        var baseline = TrustGraphRanking.ComputeEigenTrust(3, positive, [], new HashSet<int>(), preTrust);
        var penalized = TrustGraphRanking.ComputeEigenTrust(3, positive, negative, new HashSet<int>(), preTrust);

        Assert.True(penalized[2] < baseline[2]);
        Assert.True(penalized[1] > penalized[2]);
    }

    [Fact]
    public void ComputeEigenTrust_PreFiltersRevokedNodesAndTheirEdges()
    {
        TrustEdge[] positive =
        [
            new(0, 1, 1.0),
            new(1, 2, 1.0),
            new(0, 2, 0.25),
        ];
        double[] preTrust = [0.5, 0.5, 0.0];
        var revoked = new HashSet<int> { 1 };

        var scores = TrustGraphRanking.ComputeEigenTrust(3, positive, [], revoked, preTrust);

        Assert.Equal(0.0, scores[1]);
        Assert.True(scores[0] > 0.0);
        Assert.True(scores[2] > 0.0);
        Assert.InRange(scores.Sum(), 0.9999, 1.0001);
    }

    [Fact]
    public void ReciprocityLedger_RecordsIdempotentlyAndTracksBalances()
    {
        var ledger = new ReciprocityLedger(maxStorageDebtBytes: 1024, maxComputeDebtTokens: 500);
        var provider = new BrainId("provider-1");
        var consumer = new BrainId("consumer-1");
        var receipt = new WorkReceipt(
            "rcpt-001",
            provider,
            "dev-p",
            consumer,
            "dev-c",
            ReciprocityResourceKind.StorageBytes,
            400,
            DateTimeOffset.UtcNow);

        Assert.True(ledger.RecordWorkReceipt(receipt));
        Assert.False(ledger.RecordWorkReceipt(receipt));
        Assert.Equal(1, ledger.RecordedReceiptCount);

        var providerBalance = ledger.GetBalance(provider, "dev-p");
        var consumerBalance = ledger.GetBalance(consumer, "dev-c");
        Assert.Equal(400, providerBalance.StorageCreditBytes);
        Assert.Equal(-400, consumerBalance.StorageCreditBytes);
    }

    [Fact]
    public void ReciprocityLedger_EnforcesStorageAndComputeDebtQuotas()
    {
        var ledger = new ReciprocityLedger(maxStorageDebtBytes: 1000, maxComputeDebtTokens: 200);
        var provider = new BrainId("provider-1");
        var consumer = new BrainId("consumer-1");
        var now = DateTimeOffset.UtcNow;

        _ = ledger.RecordWorkReceipt(new WorkReceipt(
            "rcpt-s1", provider, "dev-p", consumer, "dev-c", ReciprocityResourceKind.StorageBytes, 800, now));
        _ = ledger.RecordWorkReceipt(new WorkReceipt(
            "rcpt-c1", provider, "dev-p", consumer, "dev-c", ReciprocityResourceKind.ComputeTokens, 150, now));

        Assert.True(ledger.IsWithinDebtQuota(consumer, "dev-c", ReciprocityResourceKind.StorageBytes, 200));
        Assert.False(ledger.IsWithinDebtQuota(consumer, "dev-c", ReciprocityResourceKind.StorageBytes, 201));
        Assert.True(ledger.IsWithinDebtQuota(consumer, "dev-c", ReciprocityResourceKind.ComputeTokens, 50));
        Assert.False(ledger.IsWithinDebtQuota(consumer, "dev-c", ReciprocityResourceKind.ComputeTokens, 51));
    }

    [Fact]
    public void SplitKeyspaceKadRouter_EnforcesPublicSignedV1OnlyForPublicDht()
    {
        var router = new SplitKeyspaceKadRouter(CreateNodeId(0x01));
        var cid = ShardCid.Compute("public-knowledge-pack"u8);

        router.PublishPublicKnowledgePack(cid, ShardProtectionMode.PublicSignedV1, "https://peer-a.local");
        var providers = router.LookupPublicKnowledgePack(cid);

        _ = Assert.Single(providers);
        Assert.Equal("https://peer-a.local", providers[0]);
        _ = Assert.Throws<InvalidOperationException>(() =>
            router.PublishPublicKnowledgePack(cid, ShardProtectionMode.PersonalAeadV2, "https://peer-b.local"));
        _ = Assert.Throws<InvalidOperationException>(() =>
            router.PublishPublicKnowledgePack(cid, ShardProtectionMode.GroupSpaceAeadV1, "https://peer-b.local"));
    }

    [Fact]
    public void SplitKeyspaceKadRouter_IsolatesPrivateRendezvousAndRotatesEpochKeys()
    {
        var router = new SplitKeyspaceKadRouter(CreateNodeId(0x10));
        var sharedSecret = Enumerable.Repeat((byte)0x5A, 32).ToArray();
        var epoch1Key = SplitKeyspaceKadRouter.ComputePrivateRendezvousKey(sharedSecret, epochNumber: 1);
        var epoch2Key = SplitKeyspaceKadRouter.ComputePrivateRendezvousKey(sharedSecret, epochNumber: 2);

        Assert.Equal(32, epoch1Key.Length);
        Assert.Equal(32, epoch2Key.Length);
        Assert.False(epoch1Key.SequenceEqual(epoch2Key));

        router.AnnouncePrivateRendezvous(epoch1Key, "https://rendezvous-1.local");
        Assert.Equal(["https://rendezvous-1.local"], router.LookupPrivateRendezvous(epoch1Key));
        Assert.Empty(router.LookupPrivateRendezvous(epoch2Key));

        var publicPeer = new KadPeerContact(new BrainId("public-peer"), "pub", CreateNodeId(0x20), "https://pub.local", DateTimeOffset.UtcNow);
        var privatePeer = new KadPeerContact(new BrainId("private-peer"), "priv", CreateNodeId(0x30), "https://priv.local", DateTimeOffset.UtcNow);
        router.UpsertContact(KadKeyspace.PublicDht, publicPeer);
        router.UpsertContact(KadKeyspace.PrivateRendezvous, privatePeer);

        var closestPublic = router.FindClosestPeers(KadKeyspace.PublicDht, CreateNodeId(0x30), 5);
        var closestPrivate = router.FindClosestPeers(KadKeyspace.PrivateRendezvous, CreateNodeId(0x20), 5);
        _ = Assert.Single(closestPublic);
        Assert.Equal("pub", closestPublic[0].DeviceId);
        _ = Assert.Single(closestPrivate);
        Assert.Equal("priv", closestPrivate[0].DeviceId);
    }

    private static byte[] CreateNodeId(byte fill)
    {
        var id = new byte[32];
        Array.Fill(id, fill);
        return id;
    }
}
