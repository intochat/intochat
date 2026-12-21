namespace DigitalBrain.Capabilities.Mesh;

public sealed record StorageProofChallenge(
    ShardCid ShardCid,
    int LeafBlockIndex,
    int LeafBlockSizeBytes,
    byte[] Nonce32);

public sealed record StorageProofResponse(
    ShardCid ShardCid,
    int LeafBlockIndex,
    byte[] LeafBlockData,
    byte[][] MerkleAuditPath,
    byte[] MerkleRootHash,
    byte[] ResponderSignature);

public sealed record StorageProofVerificationResult(
    bool IsValid,
    string? FailureReason = null);

public interface IProofOfStorageVerifier
{
    ValueTask<StorageProofVerificationResult> VerifyProofAsync(
        StorageProofChallenge challenge,
        StorageProofResponse response,
        ReadOnlyMemory<byte> expectedMerkleRoot,
        CancellationToken ct = default);
}
