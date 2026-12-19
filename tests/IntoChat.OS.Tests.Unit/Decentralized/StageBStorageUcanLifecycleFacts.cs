using System.Security.Cryptography;
using DigitalBrain;
using DigitalBrain.Capabilities.Mesh;
using IntoChat.Mesh.Domain;
using IntoChat.SystemLifecycle;
using IntoChat.SystemLifecycle.Domain;
using Org.BouncyCastle.Crypto.Parameters;
using Xunit;

namespace IntoChat.OS.Tests.Unit.Decentralized;

public sealed class StageBStorageUcanLifecycleFacts
{
    [Fact]
    public void SystematicReedSolomonCodec_RecoversStripeWithFourMissingShards()
    {
        var codec = new SystematicReedSolomonCodec();
        var original = new byte[SystematicReedSolomonCodec.MinStripeBytes + 137];
        RandomNumberGenerator.Fill(original);

        var encoded = codec.EncodeStripe(original);

        Assert.Equal(SystematicReedSolomonCodec.TotalShards, encoded.Slices.Length);
        Assert.Equal(32, encoded.ErasureMerkleRoot.Length);
        Assert.Equal(original.Length, encoded.OriginalLength);

        byte[]?[] damaged = [null, null, encoded.Slices[2], null, encoded.Slices[4], null, encoded.Slices[6], encoded.Slices[7]];
        var recovered = codec.DecodeStripe(damaged, encoded.OriginalLength);

        Assert.Equal(original, recovered);
    }

    [Fact]
    public async Task SystematicReedSolomonCodec_VerifiesFourKibMerkleProofOfStorage()
    {
        var codec = new SystematicReedSolomonCodec();
        var blocks = Enumerable.Range(0, 8)
            .Select(i => Enumerable.Repeat((byte)(i + 1), SystematicReedSolomonCodec.ProofBlockBytes).ToArray())
            .ToArray();
        var root = SystematicReedSolomonCodec.ComputeMerkleRoot(blocks);
        const int leafIndex = 5;
        var auditPath = SystematicReedSolomonCodec.BuildMerkleAuditPath(blocks, leafIndex);
        var cid = ShardCid.Compute(root);
        var challenge = new StorageProofChallenge(cid, leafIndex, SystematicReedSolomonCodec.ProofBlockBytes, new byte[32]);
        var response = new StorageProofResponse(cid, leafIndex, blocks[leafIndex], auditPath, root, [1, 2, 3]);

        var ct = TestContext.Current.CancellationToken;
        var valid = await codec.VerifyProofAsync(challenge, response, root, ct);
        Assert.True(valid.IsValid);
        Assert.Null(valid.FailureReason);

        var tamperedLeaf = (byte[])blocks[leafIndex].Clone();
        tamperedLeaf[0] ^= 0xFF;
        var tamperedResponse = response with { LeafBlockData = tamperedLeaf };
        var invalid = await codec.VerifyProofAsync(challenge, tamperedResponse, root, ct);
        Assert.False(invalid.IsValid);
    }

    [Fact]
    public async Task UcanCapabilityChainVerifier_AcceptsValidAttenuatedChain()
    {
        var rootIssuer = new BrainId("root-issuer");
        var delegatePeer = new BrainId("delegate-peer");
        var leafPeer = new BrainId("leaf-peer");
        var verifier = new BrainId("verifier-peer");
        var now = DateTimeOffset.UtcNow;

        var root = CreateToken(
            null, rootIssuer, delegatePeer, verifier,
            [MeshScopes.ShardReadWrite, MeshScopes.ShardRead], TimeSpan.FromHours(2), 3, now.AddMinutes(-5), now.AddHours(1));
        var leaf = CreateToken(
            root.TokenCid, delegatePeer, leafPeer, verifier,
            [MeshScopes.ShardRead], TimeSpan.FromHours(1), 3, now.AddMinutes(-2), now.AddMinutes(30));

        var sut = new UcanCapabilityChainVerifier(_ => 2L);
        var result = await sut.VerifyChainAsync([root, leaf], MeshScopes.ShardRead, verifier, now, TestContext.Current.CancellationToken);

        Assert.True(result.IsValid);
        Assert.Null(result.FailureReason);
        Assert.Equal(2, result.ChainDepth);
    }

    [Fact]
    public async Task UcanCapabilityChainVerifier_RejectsExpiredRevokedAndEscalatedChains()
    {
        var rootIssuer = new BrainId("root-issuer");
        var delegatePeer = new BrainId("delegate-peer");
        var verifier = new BrainId("verifier-peer");
        var now = DateTimeOffset.UtcNow;

        var expired = CreateToken(null, rootIssuer, delegatePeer, verifier, [MeshScopes.ShardRead], TimeSpan.FromMinutes(10), 5, now.AddMinutes(-20), now.AddMinutes(-10));
        var ttlExceeded = CreateToken(null, rootIssuer, delegatePeer, verifier, [MeshScopes.ShardRead], TimeSpan.FromMinutes(5), 5, now.AddMinutes(-1), now.AddMinutes(10));
        var revoked = CreateToken(null, rootIssuer, delegatePeer, verifier, [MeshScopes.ShardRead], TimeSpan.FromHours(1), 1, now.AddMinutes(-1), now.AddMinutes(30));
        var validRoot = CreateToken(null, rootIssuer, delegatePeer, verifier, [MeshScopes.ShardRead], TimeSpan.FromHours(1), 5, now.AddMinutes(-1), now.AddMinutes(30));
        var escalatedLeaf = CreateToken(validRoot.TokenCid, delegatePeer, new BrainId("leaf-escalated"), verifier, [MeshScopes.ShardReadWrite], TimeSpan.FromMinutes(30), 5, now.AddMinutes(-1), now.AddMinutes(20));

        var ct = TestContext.Current.CancellationToken;
        var sut = new UcanCapabilityChainVerifier(_ => 3L);
        Assert.False((await sut.VerifyChainAsync([expired], MeshScopes.ShardRead, verifier, now, ct)).IsValid);
        Assert.False((await sut.VerifyChainAsync([ttlExceeded], MeshScopes.ShardRead, verifier, now, ct)).IsValid);
        Assert.False((await sut.VerifyChainAsync([revoked], MeshScopes.ShardRead, verifier, now, ct)).IsValid);
        Assert.False((await sut.VerifyChainAsync([validRoot, escalatedLeaf], MeshScopes.ShardReadWrite, verifier, now, ct)).IsValid);
    }

    [Fact]
    public void LoaderEntryOneShotPlanner_DoesNotMutateLoaderConfDuringTrialBootAndSupportsRollback()
    {
        var planner = new LoaderEntryOneShotPlanner();

        var trial = planner.PlanTrialBoot(OsSlot.SlotA);
        Assert.Equal(SlotSwitchAction.StageTrialBoot, trial.Action);
        Assert.Equal(OsSlot.SlotB, trial.TargetSlot);
        Assert.False(trial.LoaderConf.ShouldWrite);
        Assert.Null(trial.LoaderConf.Content);
        Assert.False(trial.EfiVariable.ClearVariable);
        Assert.True(trial.AutoRollbackOnUnhealthyBoot);

        var rollback = planner.RollbackToActiveSlot(OsSlot.SlotA);
        Assert.Equal(SlotSwitchAction.RollbackToActiveSlot, rollback.Action);
        Assert.Equal(OsSlot.SlotA, rollback.TargetSlot);
        Assert.True(rollback.EfiVariable.ClearVariable);
        Assert.False(rollback.LoaderConf.ShouldWrite);
    }

    [Fact]
    public void Tpm2PolicyAuthorizePlan_VerifiesSignedPcr11OtaSurvivalPolicy()
    {
        var privateSeed = Enumerable.Range(1, 32).Select(i => (byte)i).ToArray();
        var publicKey = new Ed25519PrivateKeyParameters(privateSeed, 0).GeneratePublicKey().GetEncoded();
        var pcr11Hex = new string('a', Tpm2PolicyAuthorizePlan.Sha256HexLength);

        var descriptor = Tpm2PolicyAuthorizePlan.CreateSignedDescriptor(
            "1.4.0", securityEpoch: 7, pcr11Hex, "release-key-1", privateSeed);
        var plan = new Tpm2PolicyAuthorizePlan([publicKey]);

        var ok = plan.VerifyForOtaSurvival(descriptor, minimumSecurityEpoch: 7);
        Assert.True(ok.IsValid);
        Assert.Null(ok.FailureReason);
        Assert.Equal(descriptor.PolicyDigestHex, ok.ComputedPolicyDigestHex);

        var rollbackRejected = plan.VerifyForOtaSurvival(descriptor, minimumSecurityEpoch: 8);
        Assert.False(rollbackRejected.IsValid);

        var tampered = descriptor with { ExpectedPcr11DigestHex = new string('b', Tpm2PolicyAuthorizePlan.Sha256HexLength) };
        var tamperedRejected = plan.VerifyForOtaSurvival(tampered, minimumSecurityEpoch: 7);
        Assert.False(tamperedRejected.IsValid);
    }

    private static DelegatedCapabilityToken CreateToken(
        ShardCid? parentCid,
        BrainId issuer,
        BrainId audience,
        BrainId verifier,
        string[] scopes,
        TimeSpan maxTtl,
        long revocationEpoch,
        DateTimeOffset issuedAt,
        DateTimeOffset expiresAt)
        => new(
            ShardCid.Compute(Guid.NewGuid().ToByteArray()),
            parentCid,
            issuer,
            audience,
            verifier,
            scopes,
            maxTtl,
            revocationEpoch,
            issuedAt,
            expiresAt,
            [0x01, 0x02, 0x03, 0x04]);
}
