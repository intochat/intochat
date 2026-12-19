using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Graph;
using IntoChat.Mesh.Domain;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBWave4Facts
{
    [Fact]
    public void FeldmanVss_SplitsVerifiesReconstructsAndEnforces72hTimelockVeto()
    {
        var clock = new FixedTimeProvider(new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero));
        var vss = new FeldmanVssRecovery(clock);
        var secret = RandomNumberGenerator.GetBytes(32);

        var split = vss.SplitSecret(secret, thresholdM: 3, totalSharesN: 5);
        Assert.Equal(5, split.Shares.Length);
        Assert.Equal(6, split.SasCode.Length);
        Assert.All(split.Shares, share => Assert.True(FeldmanVssRecovery.VerifyShare(share, split.Commitments)));

        var reconstructed = FeldmanVssRecovery.ReconstructSecret([split.Shares[0], split.Shares[2], split.Shares[4]], 3);
        Assert.Equal(secret, reconstructed);

        var req = vss.InitiateRecovery("b1-testbrain");
        Assert.False(vss.CanFinalizeRecovery(req.RequestId));
        clock.Advance(TimeSpan.FromHours(72));
        Assert.True(vss.CanFinalizeRecovery(req.RequestId));
        Assert.True(vss.VetoRecovery(req.RequestId));
        Assert.False(vss.CanFinalizeRecovery(req.RequestId));
    }

    [Fact]
    public void LanMeshBeacon_SignedBeaconVerifiesAndRejectsTamperedOrExpired()
    {
        var now = new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero);
        using var key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
        var packet = LanMeshBeacon.CreateSignedBeacon("b1-localnode", "workstation", 7443, key, now);

        Assert.True(LanMeshBeacon.VerifySignedBeacon(packet, now.AddSeconds(10)));
        Assert.False(LanMeshBeacon.VerifySignedBeacon(packet, now.AddSeconds(60)));
        Assert.False(LanMeshBeacon.VerifySignedBeacon(packet with { HostName = "spoofed" }, now));
    }

    [Fact]
    public void CasRepairAndGarbageCollector_ReconstructsMissingSlicesAndSweepsOrphans()
    {
        var codec = new SystematicReedSolomonCodec();
        var router = new SplitKeyspaceKadRouter(RandomNumberGenerator.GetBytes(32));
        router.UpsertContact(KadKeyspace.PrivateRendezvous, new KadPeerContact(
            new BrainId("b1-peer1"), "dev-1", RandomNumberGenerator.GetBytes(32), "https://peer1:7443", DateTimeOffset.UtcNow));
        var repair = new CasRepairCoordinator(codec, router);

        var payload = RandomNumberGenerator.GetBytes(64 * 1024);
        var encoded = codec.EncodeStripe(payload);
        var degraded = encoded.Slices.ToArray();
        degraded[1] = null!;
        degraded[5] = null!;

        var plan = repair.EvaluateAndRepairStripe(degraded, encoded.OriginalLength, encoded.ErasureMerkleRoot);
        Assert.Equal(6, plan.HealthySlices);
        Assert.Equal(2, plan.ReconstructedSlices);
        Assert.Single(plan.TargetPeers);

        var now = new DateTimeOffset(2026, 6, 10, 0, 0, 0, TimeSpan.Zero);
        var gc = new SovereignCasGarbageCollector(new FixedTimeProvider(now));
        var result = gc.SweepOrphans(
            ["cid-live"],
            [
                new CasBlobEntry("cid-live", 1024, now.AddDays(-5)),
                new CasBlobEntry("cid-recent-orphan", 2048, now.AddHours(-2)),
                new CasBlobEntry("cid-expired-orphan", 4096, now.AddDays(-2)),
            ]);
        Assert.Equal(1, result.DeletedCount);
        Assert.Equal(4096, result.ReclaimedBytes);
        Assert.Equal(["cid-expired-orphan"], result.DeletedCids);
    }

    [Fact]
    public async Task TwoTierKnowledgeOverlayGraph_MergesTiersAndAppliesSupersedesSuppression()
    {
        var graph = new TwoTierKnowledgeOverlayGraph(
            csrTierQuery: static (_, _, _, _) => ValueTask.FromResult<IReadOnlyList<GraphEdgeHit>>(
            [
                new GraphEdgeHit("n1", "KNOWS", "n2", 0.9, "csr"),
                new GraphEdgeHit("n1", "KNOWS", "n3", 0.8, "csr"),
            ]),
            relateDbTierQuery: static (_, _, _, _) => ValueTask.FromResult<IReadOnlyList<GraphEdgeHit>>(
            [
                new GraphEdgeHit("n1", "SUPERSEDES", "n2", 1.0, "relatedb"),
                new GraphEdgeHit("n1", "KNOWS", "n4", 0.95, "relatedb"),
            ]));

        List<GraphEdgeHit> hits = [];
        await foreach (var hit in graph.QueryNeighborsAsync("n1", "KNOWS", 1, TestContext.Current.CancellationToken))
        {
            hits.Add(hit);
        }

        Assert.Equal(2, hits.Count);
        Assert.Equal("n4", hits[0].TargetNodeId);
        Assert.Equal("n3", hits[1].TargetNodeId);
    }

    private sealed class FixedTimeProvider(DateTimeOffset utcNow) : TimeProvider
    {
        private DateTimeOffset _utcNow = utcNow;

        public override DateTimeOffset GetUtcNow() => _utcNow;

        public void Advance(TimeSpan delta) => _utcNow += delta;
    }
}
