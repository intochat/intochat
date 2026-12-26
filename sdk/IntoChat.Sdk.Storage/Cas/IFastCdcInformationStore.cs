using System.Security.Cryptography;
using IntoChat.Sdk.Identity.Mesh;
using IntoChat.Sdk.Storage.Mesh;

namespace IntoChat.Sdk.Storage.Cas;

[GenerateSerializer, Immutable]
public sealed record InformationChunkEntry(
    [property: Id(0)] ShardCid Cid,
    [property: Id(1)] long Offset,
    [property: Id(2)] int Length);

[GenerateSerializer, Immutable]
public sealed record InformationManifest(
    [property: Id(0)] ShardCid RootCid,
    [property: Id(1)] long TotalBytes,
    [property: Id(2)] string ContentType,
    [property: Id(3)] DateTimeOffset CreatedAtUtc,
    [property: Id(4)] InformationChunkEntry[] Chunks)
{
    public static ShardCid ComputeRootCid(IReadOnlyList<InformationChunkEntry> chunks)
    {
        ArgumentNullException.ThrowIfNull(chunks);
        if (chunks.Count == 0)
        {
            return ShardCid.Compute([]);
        }

        if (chunks.Count == 1)
        {
            return chunks[0].Cid;
        }

        var level = new byte[chunks.Count][];
        for (var i = 0; i < chunks.Count; i++)
        {
            level[i] = Convert.FromHexString(chunks[i].Cid.Value);
        }

        while (level.Length > 1)
        {
            level = HashMerkleLevel(level);
        }

        return new ShardCid(Convert.ToHexStringLower(level[0]));
    }

    private static byte[][] HashMerkleLevel(byte[][] current)
    {
        var nextCount = (current.Length + 1) / 2;
        var next = new byte[nextCount][];
        Span<byte> pair = stackalloc byte[64];
        for (var i = 0; i < nextCount; i++)
        {
            var left = current[i * 2];
            var right = (i * 2) + 1 < current.Length ? current[(i * 2) + 1] : left;
            left.CopyTo(pair[..32]);
            right.CopyTo(pair[32..]);
            next[i] = SHA256.HashData(pair);
        }

        return next;
    }
}

[GenerateSerializer, Immutable]
public sealed record CasPutResult(
    [property: Id(0)] InformationManifest Manifest,
    [property: Id(1)] int TotalChunks,
    [property: Id(2)] int ReusedChunks,
    [property: Id(3)] int StoredChunks);

public interface IFastCdcInformationStore
{
    ValueTask<CasPutResult> PutAsync(
        ReadOnlyMemory<byte> payload,
        string contentType = "application/octet-stream",
        CancellationToken ct = default);

    ValueTask<InformationManifest?> GetManifestAsync(ShardCid rootCid, CancellationToken ct = default);

    ValueTask<bool> HasChunkAsync(ShardCid chunkCid, CancellationToken ct = default);

    ValueTask<byte[]?> ReadAllAsync(ShardCid rootCid, CancellationToken ct = default);

    ValueTask<byte[]?> ReadRangeAsync(ShardCid rootCid, long offset, int length, CancellationToken ct = default);
}
