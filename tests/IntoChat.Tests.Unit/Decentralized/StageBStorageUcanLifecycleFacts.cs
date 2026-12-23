using System.Security.Cryptography;
using DigitalBrain;
using IntoChat.Capabilities.Mesh;
using IntoChat.Mesh.Domain;

namespace IntoChat.Tests.Unit.Decentralized;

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
