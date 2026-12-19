namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class MemoryBatchChunkPolicy
{
    internal const int DefaultMaxItemsPerChunk = 64;
    internal const int DefaultMaxChunkBytes = 750_000;
    internal const int DefaultMaxChunkChars = 4_096;

    internal static MemoryBatchChunkPolicy Default { get; } = new(DefaultMaxItemsPerChunk, DefaultMaxChunkBytes, DefaultMaxChunkChars);

    internal MemoryBatchChunkPolicy(int maxItemsPerChunk, int maxChunkBytes, int maxChunkChars)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxItemsPerChunk, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChunkBytes, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxChunkChars, 1);

        MaxItemsPerChunk = maxItemsPerChunk;
        MaxChunkBytes = maxChunkBytes;
        MaxChunkChars = maxChunkChars;
    }

    internal int MaxItemsPerChunk { get; }
    internal int MaxChunkBytes { get; }
    internal int MaxChunkChars { get; }

    internal bool ShouldFlush(int currentItemCount, int currentChunkBytes, int nextItemBytes)
        => currentItemCount > 0 && (currentItemCount >= MaxItemsPerChunk || currentChunkBytes + nextItemBytes > MaxChunkBytes);

    internal bool FitsSingleArgumentBudget(int chunkBytes, int graphBytes)
        => chunkBytes + graphBytes <= MaxChunkBytes;

    internal int[][] PartitionByBudget(ReadOnlySpan<int> itemBytes)
    {
        if (itemBytes.IsEmpty) { return []; }
        var chunks = new List<int[]>();
        var (start, count, bytes) = (0, 0, 0);

        for (var i = 0; i < itemBytes.Length; i++)
        {
            if (ShouldFlush(count, bytes, itemBytes[i]))
            {
                chunks.Add(Range(start, count));
                (start, count, bytes) = (i, 0, 0);
            }
            count++;
            bytes += itemBytes[i];
        }

        chunks.Add(Range(start, count));
        return [.. chunks];
    }

    internal string[] ChunkText(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty) { return []; }
        var chunkCount = (text.Length + MaxChunkChars - 1) / MaxChunkChars;
        var result = new string[chunkCount];
        for (var i = 0; i < chunkCount; i++)
        {
            var offset = i * MaxChunkChars;
            result[i] = text.Slice(offset, Math.Min(MaxChunkChars, text.Length - offset)).ToString();
        }
        return result;
    }

    private static int[] Range(int start, int count)
    {
        var range = new int[count];
        for (var i = 0; i < count; i++) { range[i] = start + i; }
        return range;
    }
}
