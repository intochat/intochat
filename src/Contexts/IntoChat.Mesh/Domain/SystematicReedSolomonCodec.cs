using System.Security.Cryptography;
using DigitalBrain.Capabilities.Mesh;

namespace IntoChat.Mesh.Domain;

public sealed record ErasureStripeResult(byte[][] Slices, byte[] ErasureMerkleRoot, int OriginalLength);

public sealed class SystematicReedSolomonCodec : IProofOfStorageVerifier
{
    public const int DataShards = Gf256MatrixOps.DataShards;
    public const int ParityShards = Gf256MatrixOps.ParityShards;
    public const int TotalShards = Gf256MatrixOps.TotalShards;
    public const int MinStripeBytes = 64 * 1024;
    public const int ProofBlockBytes = 4 * 1024;

    public ErasureStripeResult EncodeStripe(ReadOnlySpan<byte> stripe)
    {
        if (stripe.Length < MinStripeBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(stripe), "Stripe length must be at least 64 KiB.");
        }

        var sliceLength = (stripe.Length + DataShards - 1) / DataShards;
        var slices = SplitDataSlices(stripe, sliceLength);
        ComputeParitySlices(slices, sliceLength);
        return new ErasureStripeResult(slices, ComputeMerkleRoot(slices), stripe.Length);
    }

    public byte[] DecodeStripe(byte[]?[] slices, int originalLength)
    {
        ArgumentNullException.ThrowIfNull(slices);
        if (slices.Length != TotalShards)
        {
            throw new ArgumentException("Exactly 8 slice slots are required.", nameof(slices));
        }

        if (originalLength < MinStripeBytes)
        {
            throw new ArgumentOutOfRangeException(nameof(originalLength));
        }

        var present = CollectPresentIndices(slices);
        if (present.Count < DataShards)
        {
            throw new InvalidOperationException("At least 4 slices are required to reconstruct the stripe.");
        }

        var sliceLength = slices[present[0]]!.Length;
        var dataSlices = ReconstructDataSlices(slices, present, sliceLength);
        return AssembleOriginal(dataSlices, originalLength);
    }

    public static byte[] ComputeMerkleRoot(IReadOnlyList<byte[]> blocks)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        if (blocks.Count == 0)
        {
            throw new ArgumentException("At least one block is required.", nameof(blocks));
        }

        var level = HashLeaves(blocks);
        while (level.Length > 1)
        {
            level = ReduceMerkleLevel(level);
        }

        return level[0];
    }

    public static byte[][] BuildMerkleAuditPath(IReadOnlyList<byte[]> blocks, int leafIndex)
    {
        ArgumentNullException.ThrowIfNull(blocks);
        ArgumentOutOfRangeException.ThrowIfNegative(leafIndex);
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual(leafIndex, blocks.Count);
        var level = HashLeaves(blocks);
        List<byte[]> path = [];
        var idx = leafIndex;
        while (level.Length > 1)
        {
            var siblingIdx = (idx ^ 1) < level.Length ? idx ^ 1 : idx;
            path.Add(level[siblingIdx]);
            level = ReduceMerkleLevel(level);
            idx >>= 1;
        }

        return [.. path];
    }

    public ValueTask<StorageProofVerificationResult> VerifyProofAsync(
        StorageProofChallenge challenge,
        StorageProofResponse response,
        ReadOnlyMemory<byte> expectedMerkleRoot,
        CancellationToken ct = default)
    {
        ct.ThrowIfCancellationRequested();
        var validationError = ValidateProofInputs(challenge, response, expectedMerkleRoot.Span);
        if (validationError is not null)
        {
            return ValueTask.FromResult(new StorageProofVerificationResult(false, validationError));
        }

        var computed = HashLeaf(response.LeafBlockData);
        var idx = response.LeafBlockIndex;
        foreach (var sibling in response.MerkleAuditPath)
        {
            if (sibling.Length != 32)
            {
                return ValueTask.FromResult(new StorageProofVerificationResult(false, "Audit path node must be 32 bytes."));
            }

            computed = (idx & 1) == 0 ? HashNode(computed, sibling) : HashNode(sibling, computed);
            idx >>= 1;
        }

        var valid = CryptographicOperations.FixedTimeEquals(computed, expectedMerkleRoot.Span);
        return ValueTask.FromResult(new StorageProofVerificationResult(valid, valid ? null : "Merkle root mismatch."));
    }

    private static byte[][] SplitDataSlices(ReadOnlySpan<byte> stripe, int sliceLength)
    {
        var slices = new byte[TotalShards][];
        for (var i = 0; i < DataShards; i++)
        {
            slices[i] = new byte[sliceLength];
            var offset = i * sliceLength;
            var remaining = Math.Min(sliceLength, Math.Max(0, stripe.Length - offset));
            if (remaining > 0)
            {
                stripe.Slice(offset, remaining).CopyTo(slices[i]);
            }
        }

        return slices;
    }

    private static void ComputeParitySlices(byte[][] slices, int sliceLength)
    {
        for (var p = 0; p < ParityShards; p++)
        {
            var parity = new byte[sliceLength];
            for (var c = 0; c < DataShards; c++)
            {
                Gf256MatrixOps.MultiplyAccumulate(slices[c], Gf256MatrixOps.EncodingMatrix[DataShards + p, c], parity);
            }

            slices[DataShards + p] = parity;
        }
    }

    private static string? ValidateProofInputs(
        StorageProofChallenge challenge,
        StorageProofResponse response,
        ReadOnlySpan<byte> expectedRoot)
        => (challenge.ShardCid != response.ShardCid || challenge.LeafBlockIndex != response.LeafBlockIndex)
            ? "Challenge and response identifiers do not match."
            : (challenge.LeafBlockSizeBytes != ProofBlockBytes || challenge.Nonce32.Length != 32)
                ? "Challenge must specify 4 KiB leaf blocks and a 32-byte nonce."
                : (response.LeafBlockData.Length == 0 || response.LeafBlockData.Length > ProofBlockBytes)
                    ? "Leaf block data size is out of bounds."
                    : (expectedRoot.Length != 32 || response.MerkleRootHash.Length != 32 ||
                        !CryptographicOperations.FixedTimeEquals(response.MerkleRootHash, expectedRoot))
                        ? "Merkle root hash does not match expected root."
                        : null;

    private static List<int> CollectPresentIndices(byte[]?[] slices)
        => [.. Enumerable.Range(0, TotalShards).Where(i => slices[i] is not null).Take(DataShards)];

    private static byte[][] ReconstructDataSlices(byte[]?[] slices, List<int> present, int sliceLength)
    {
        var inv = Gf256MatrixOps.InvertSubmatrix(present);
        var data = new byte[DataShards][];
        for (var r = 0; r < DataShards; r++)
        {
            data[r] = new byte[sliceLength];
            for (var c = 0; c < DataShards; c++)
            {
                Gf256MatrixOps.MultiplyAccumulate(slices[present[c]]!, inv[r, c], data[r]);
            }
        }

        return data;
    }

    private static byte[] AssembleOriginal(byte[][] dataSlices, int originalLength)
    {
        var output = new byte[originalLength];
        var written = 0;
        for (var i = 0; i < DataShards && written < originalLength; i++)
        {
            var copy = Math.Min(dataSlices[i].Length, originalLength - written);
            dataSlices[i].AsSpan(0, copy).CopyTo(output.AsSpan(written));
            written += copy;
        }

        return output;
    }

    private static byte[][] HashLeaves(IReadOnlyList<byte[]> blocks) => [.. blocks.Select(b => HashLeaf(b))];

    private static byte[][] ReduceMerkleLevel(byte[][] level)
    {
        var next = new byte[(level.Length + 1) / 2][];
        for (var i = 0; i < next.Length; i++)
        {
            var left = level[i * 2];
            next[i] = HashNode(left, (i * 2) + 1 < level.Length ? level[(i * 2) + 1] : left);
        }

        return next;
    }

    private static byte[] HashLeaf(ReadOnlySpan<byte> data)
    {
        var buf = new byte[data.Length + 1];
        buf[0] = 0x00;
        data.CopyTo(buf.AsSpan(1));
        return SHA256.HashData(buf);
    }

    private static byte[] HashNode(ReadOnlySpan<byte> left, ReadOnlySpan<byte> right)
    {
        Span<byte> buf = stackalloc byte[65];
        buf[0] = 0x01;
        left.CopyTo(buf[1..33]);
        right.CopyTo(buf[33..65]);
        return SHA256.HashData(buf);
    }
}
