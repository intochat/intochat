using System.Text.Json;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Domain service that writes <see cref="MemoryArchivePage"/> payloads to <see cref="IPersonalMemory"/>
/// in size-bounded RPC chunks so no grain-to-grain call approaches the 1 MiB DigitalBrain argument limit.
/// </summary>
internal static class MemoryBatchWriter
{
    internal const int MaxItemsPerCall = 16;
    internal const int MaxBatchBytes = 400_000;
    private const int MaxSingleItemBytes = 350_000;

    public static async Task WritePageAsync(
        IPersonalMemory memory,
        MemoryArchivePage page,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(page);

        if (page.Items.Length == 0)
        {
            return;
        }

        var chunk = new List<MemoryBatchItem>(Math.Min(MaxItemsPerCall, page.Items.Length));
        var chunkBytes = 0;
        var graphSent = false;

        foreach (var rawItem in page.Items)
        {
            var item = BoundItemSize(rawItem);
            var itemBytes = JsonSerializer.SerializeToUtf8Bytes(item).Length;

            if (chunk.Count > 0 && (chunk.Count >= MaxItemsPerCall || chunkBytes + itemBytes > MaxBatchBytes))
            {
                await FlushChunkAsync(
                    memory,
                    chunk,
                    graphSent ? null : page.Entities,
                    graphSent ? null : page.Links,
                    ct).ConfigureAwait(false);
                graphSent = true;
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Add(item);
            chunkBytes += itemBytes;
        }

        if (chunk.Count > 0)
        {
            await FlushChunkAsync(
                memory,
                chunk,
                graphSent ? null : page.Entities,
                graphSent ? null : page.Links,
                ct).ConfigureAwait(false);
        }
    }

    private static async Task FlushChunkAsync(
        IPersonalMemory memory,
        List<MemoryBatchItem> chunk,
        MemoryEntity[]? entities,
        MemoryLink[]? links,
        CancellationToken ct)
    {
        // Attach graph entities/links to the first non-empty item chunk (PersonalMemoryNeuron.SaveBatch
        // requires 1-256 entries). If entities+links themselves exceed MaxBatchBytes, send them in slices
        // alongside the chunk or truncate oversized batches safely.
        if ((entities is { Length: > 0 } || links is { Length: > 0 })
            && EstimateGraphBytes(entities, links) > MaxBatchBytes / 2)
        {
            var entitySlices = ChunkArray(entities, 64);
            var linkSlices = ChunkArray(links, 128);
            var maxSlices = Math.Max(entitySlices.Count, linkSlices.Count);

            for (var i = 0; i < maxSlices; i++)
            {
                var eSlice = i < entitySlices.Count ? entitySlices[i] : null;
                var lSlice = i < linkSlices.Count ? linkSlices[i] : null;
                // PersonalMemoryNeuron.SaveBatch requires at least 1 entry; reuse the first item on overflow slices.
                var entries = i == 0 ? [.. chunk] : new[] { chunk[0] };
                await memory.SaveBatch(entries, eSlice, lSlice, ct).ConfigureAwait(false);
            }
            return;
        }

        await memory.SaveBatch([.. chunk], entities, links, ct).ConfigureAwait(false);
    }

    private static MemoryBatchItem BoundItemSize(MemoryBatchItem item)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(item).Length;
        if (bytes <= MaxSingleItemBytes)
        {
            return item;
        }

        var entry = item.Entry;
        var summary = entry.Summary ?? string.Empty;
        if (summary.Length > 0)
        {
            // Trim summary proportionally so the serialized MemoryBatchItem fits comfortably under MaxSingleItemBytes.
            var targetChars = Math.Max(1024, (int)(summary.Length * ((double)MaxSingleItemBytes / bytes) * 0.85));
            if (targetChars < summary.Length)
            {
                entry = entry with { Summary = string.Concat(summary.AsSpan(0, targetChars), "\n...[truncated]") };
            }
        }

        return item with { Entry = entry };
    }

    private static int EstimateGraphBytes(MemoryEntity[]? entities, MemoryLink[]? links)
    {
        var total = 0;
        if (entities is { Length: > 0 }) { total += JsonSerializer.SerializeToUtf8Bytes(entities).Length; }
        if (links is { Length: > 0 }) { total += JsonSerializer.SerializeToUtf8Bytes(links).Length; }
        return total;
    }

    private static List<T[]> ChunkArray<T>(T[]? source, int chunkSize)
    {
        var result = new List<T[]>();
        if (source is null || source.Length == 0)
        {
            return result;
        }

        for (var i = 0; i < source.Length; i += chunkSize)
        {
            var len = Math.Min(chunkSize, source.Length - i);
            var slice = new T[len];
            Array.Copy(source, i, slice, 0, len);
            result.Add(slice);
        }

        return result;
    }
}
