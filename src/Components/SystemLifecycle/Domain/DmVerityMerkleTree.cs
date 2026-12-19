using System.Security.Cryptography;

namespace IntoChat.SystemLifecycle.Domain;

internal static class DmVerityMerkleTree
{
    private const int BlockSize = 4096;

    public static string ComputeRootHash(ReadOnlySpan<byte> erofsPartitionBytes)
    {
        if (erofsPartitionBytes.IsEmpty)
        {
            return Convert.ToHexStringLower(SHA256.HashData([]));
        }

        var currentLevel = BuildLeafHashes(erofsPartitionBytes);
        while (currentLevel.Count > 1)
        {
            currentLevel = BuildParentLevel(currentLevel);
        }

        return Convert.ToHexStringLower(currentLevel[0]);
    }

    private static List<byte[]> BuildLeafHashes(ReadOnlySpan<byte> payload)
    {
        var leafCount = (payload.Length + BlockSize - 1) / BlockSize;
        var leaves = new List<byte[]>(leafCount);
        var paddedBlock = new byte[BlockSize];

        for (var i = 0; i < leafCount; i++)
        {
            var offset = i * BlockSize;
            var len = Math.Min(BlockSize, payload.Length - offset);
            Array.Clear(paddedBlock);
            payload.Slice(offset, len).CopyTo(paddedBlock);
            leaves.Add(SHA256.HashData(paddedBlock));
        }

        return leaves;
    }

    private static List<byte[]> BuildParentLevel(List<byte[]> children)
    {
        var paddedBlock = new byte[BlockSize];
        var nextLevel = new List<byte[]>((children.Count + 127) / 128);
        for (var i = 0; i < children.Count; i += 128)
        {
            Array.Clear(paddedBlock);
            var take = Math.Min(128, children.Count - i);
            for (var j = 0; j < take; j++)
            {
                children[i + j].CopyTo(paddedBlock, j * 32);
            }

            nextLevel.Add(SHA256.HashData(paddedBlock));
        }

        return nextLevel;
    }
}
