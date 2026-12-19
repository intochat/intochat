using System.Security.Cryptography;

namespace IntoChat.Mesh.Domain;

public sealed record CasRepairPlan(
    byte[] ErasureMerkleRoot,
    int HealthySlices,
    int ReconstructedSlices,
    byte[][] RepairedSlices,
    IReadOnlyList<KadPeerContact> TargetPeers);

public sealed class CasRepairCoordinator(
    SystematicReedSolomonCodec codec,
    SplitKeyspaceKadRouter kadRouter)
{
    private readonly SystematicReedSolomonCodec _codec = codec ?? throw new ArgumentNullException(nameof(codec));
    private readonly SplitKeyspaceKadRouter _kadRouter = kadRouter ?? throw new ArgumentNullException(nameof(kadRouter));

    public CasRepairPlan EvaluateAndRepairStripe(
        byte[]?[] currentSlices,
        int originalLength,
        byte[] expectedMerkleRoot)
    {
        ArgumentNullException.ThrowIfNull(currentSlices);
        ArgumentNullException.ThrowIfNull(expectedMerkleRoot);
        var healthy = currentSlices.Count(static s => s is not null);
        if (healthy < SystematicReedSolomonCodec.DataShards)
        {
            throw new InvalidOperationException($"Cannot repair stripe with only {healthy} healthy slices.");
        }

        if (healthy == SystematicReedSolomonCodec.TotalShards)
        {
            return new CasRepairPlan(expectedMerkleRoot, healthy, 0, [.. currentSlices.Select(static s => s!)], []);
        }

        var decoded = _codec.DecodeStripe(currentSlices, originalLength);
        var reencoded = _codec.EncodeStripe(decoded);
        if (!CryptographicOperations.FixedTimeEquals(reencoded.ErasureMerkleRoot, expectedMerkleRoot))
        {
            throw new CryptographicException("Reconstructed stripe Merkle root mismatch.");
        }

        var peers = _kadRouter.FindClosestPeers(
            KadKeyspace.PrivateRendezvous,
            expectedMerkleRoot,
            SystematicReedSolomonCodec.TotalShards);
        return new CasRepairPlan(
            expectedMerkleRoot,
            healthy,
            SystematicReedSolomonCodec.TotalShards - healthy,
            reencoded.Slices,
            peers);
    }
}
