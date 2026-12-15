namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Pure, stateless-after-construction domain policy that is the single authority for all chunk sizing
/// and byte/char budget arithmetic used by <see cref="MemoryBatchWriter"/>. It has no DI, no I/O, no
/// <c>lock(...)</c>, and no Orleans/Grain dependencies, so it is exhaustively unit-testable without mocks.
/// </summary>
internal sealed class MemoryBatchChunkPolicy
{
    internal const int DefaultMaxItemsPerChunk = 64;
    internal const int DefaultMaxChunkBytes = 750_000;
    internal const int DefaultMaxChunkChars = 4_096;

    /// <summary>The authoritative limits consumed by <see cref="MemoryBatchWriter"/>.</summary>
    internal static MemoryBatchChunkPolicy Default { get; } =
        new(DefaultMaxItemsPerChunk, DefaultMaxChunkBytes, DefaultMaxChunkChars);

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

    /// <summary>
    /// True when appending an item of <paramref name="nextItemBytes"/> to the current chunk would cross the
    /// per-call item-count cap or the byte budget and therefore must be flushed first. An empty chunk never
    /// flushes (an oversize single item still forms its own chunk rather than being dropped).
    /// </summary>
    internal bool ShouldFlush(int currentItemCount, int currentChunkBytes, int nextItemBytes)
        => currentItemCount > 0
            && (currentItemCount >= MaxItemsPerChunk || currentChunkBytes + nextItemBytes > MaxChunkBytes);

    /// <summary>
    /// True when an item chunk plus its graph payload still fits a single RPC argument budget (inclusive boundary).
    /// </summary>
    internal bool FitsSingleArgumentBudget(int chunkBytes, int graphBytes)
        => chunkBytes + graphBytes <= MaxChunkBytes;

    /// <summary>
    /// Partitions a stream of item byte sizes into ordered, non-overlapping item-index ranges, closing a chunk
    /// before the item-count or byte budget is exhausted. Oversize single items are isolated into their own chunk
    /// rather than dropped, and every input index appears exactly once.
    /// </summary>
    internal int[][] PartitionByBudget(ReadOnlySpan<int> itemBytes)
    {
        if (itemBytes.IsEmpty)
        {
            return [];
        }

        var chunks = new List<int[]>();
        var start = 0;
        var count = 0;
        var bytes = 0;

        for (var i = 0; i < itemBytes.Length; i++)
        {
            if (ShouldFlush(count, bytes, itemBytes[i]))
            {
                chunks.Add(Range(start, count));
                start = i;
                count = 0;
                bytes = 0;
            }

            count++;
            bytes += itemBytes[i];
        }

        chunks.Add(Range(start, count));
        return [.. chunks];
    }

    /// <summary>
    /// Splits <paramref name="text"/> into ordered, non-overlapping character chunks of at most
    /// <see cref="MaxChunkChars"/> characters. Concatenating the result reproduces the original text with no
    /// dropped characters; empty input yields no chunks and whitespace is preserved verbatim.
    /// </summary>
    internal string[] ChunkText(ReadOnlySpan<char> text)
    {
        if (text.IsEmpty)
        {
            return [];
        }

        var chunkCount = (text.Length + MaxChunkChars - 1) / MaxChunkChars;
        var result = new string[chunkCount];
        for (var i = 0; i < chunkCount; i++)
        {
            var offset = i * MaxChunkChars;
            var length = Math.Min(MaxChunkChars, text.Length - offset);
            result[i] = text.Slice(offset, length).ToString();
        }

        return result;
    }

    private static int[] Range(int start, int count)
    {
        var range = new int[count];
        for (var i = 0; i < count; i++)
        {
            range[i] = start + i;
        }

        return range;
    }
}
