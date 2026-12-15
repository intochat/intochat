using System.Text.Json;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

/// <summary>
/// Domain service that writes <see cref="MemoryArchivePage"/> payloads to <see cref="IPersonalMemory"/>
/// in size-bounded RPC chunks so no grain-to-grain call approaches the 1 MiB DigitalBrain argument limit.
/// </summary>
internal static class MemoryBatchWriter
{
    internal const int MaxItemsPerCall = MemoryBatchChunkPolicy.DefaultMaxItemsPerChunk;
    internal const int MaxBatchBytes = MemoryBatchChunkPolicy.DefaultMaxChunkBytes;
    private const int MaxSingleItemBytes = 700_000;

    private static readonly MemoryBatchChunkPolicy ChunkPolicy = MemoryBatchChunkPolicy.Default;

    public static async Task WritePageAsync(
        IPersonalMemory memory,
        MemoryArchivePage page,
        IRelateGraph? graph = null,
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
            var (item, itemBytes) = BoundItemSize(rawItem);

            if (ChunkPolicy.ShouldFlush(chunk.Count, chunkBytes, itemBytes))
            {
                graphSent = await FlushChunkAsync(
                    memory,
                    graph,
                    chunk,
                    chunkBytes,
                    graphSent ? null : page.Entities,
                    graphSent ? null : page.Links,
                    ct).ConfigureAwait(false) || graphSent;
                chunk.Clear();
                chunkBytes = 0;
            }

            chunk.Add(item);
            chunkBytes += itemBytes;
        }

        if (chunk.Count > 0)
        {
            _ = await FlushChunkAsync(
                memory,
                graph,
                chunk,
                chunkBytes,
                graphSent ? null : page.Entities,
                graphSent ? null : page.Links,
                ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool> FlushChunkAsync(
        IPersonalMemory memory,
        IRelateGraph? graph,
        List<MemoryBatchItem> chunk,
        int chunkBytes,
        MemoryEntity[]? entities,
        MemoryLink[]? links,
        CancellationToken ct)
    {
        var hasGraph = entities is { Length: > 0 } || links is { Length: > 0 };
        if (!hasGraph)
        {
            await memory.SaveBatch([.. chunk], null, null, ct).ConfigureAwait(false);
            return false;
        }

        var graphBytes = EstimateGraphBytes(entities, links);
        if (ChunkPolicy.FitsSingleArgumentBudget(chunkBytes, graphBytes))
        {
            await memory.SaveBatch([.. chunk], entities, links, ct).ConfigureAwait(false);
            return true;
        }

        // When graph entities/links overflow the 1 MiB RPC argument budget alongside the item chunk,
        // write the item chunk once cleanly and project the extra graph slices directly via RelateDB
        // (or single-item slices when no direct graph port is provided) without re-indexing the whole chunk.
        if (graph is not null)
        {
            await memory.SaveBatch([.. chunk], null, null, ct).ConfigureAwait(false);
            for (var i = 0; i < (entities?.Length ?? 0); i += 256)
            {
                var slice = entities!.Skip(i).Take(256).ToArray();
                await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(graph, slice, [], ct).ConfigureAwait(false);
            }

            for (var i = 0; i < (links?.Length ?? 0); i += 256)
            {
                var slice = links!.Skip(i).Take(256).ToArray();
                await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(graph, [], slice, ct).ConfigureAwait(false);
            }

            return true;
        }

        var entitySlices = ChunkArray(entities, 64);
        var linkSlices = ChunkArray(links, 128);
        var maxSlices = Math.Max(1, Math.Max(entitySlices.Count, linkSlices.Count));
        for (var i = 0; i < maxSlices; i++)
        {
            var eSlice = i < entitySlices.Count ? entitySlices[i] : null;
            var lSlice = i < linkSlices.Count ? linkSlices[i] : null;
            var entries = i == 0 ? [.. chunk] : new[] { chunk[0] with { Entry = chunk[0].Entry with { Transcript = null } } };
            await memory.SaveBatch(entries, eSlice, lSlice, ct).ConfigureAwait(false);
        }

        return true;
    }

    private static (MemoryBatchItem Item, int Bytes) BoundItemSize(MemoryBatchItem item)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
        if (bytes <= MaxSingleItemBytes)
        {
            return (item, bytes);
        }

        var entry = item.Entry;
        var summary = entry.Summary ?? string.Empty;
        if (summary.Length > MemoryEntryNeuronState.MaxSummaryCharacters)
        {
            entry = entry with { Summary = string.Concat(summary.AsSpan(0, MemoryEntryNeuronState.MaxSummaryCharacters - 16), "\n...[truncated]") };
            item = item with { Entry = entry };
            bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
            if (bytes <= MaxSingleItemBytes)
            {
                return (item, bytes);
            }
        }

        if (entry.Transcript is { Length: > 0 } transcript)
        {
            var ratio = Math.Clamp((double)MaxSingleItemBytes / bytes * 0.85, 0.1, 0.9);
            var keepCount = Math.Max(1, (int)(transcript.Length * ratio));
            while (bytes > MaxSingleItemBytes && keepCount >= 1)
            {
                var trimmed = transcript[..keepCount];
                if (keepCount == 1 && trimmed[0].Text.Length > 2048)
                {
                    var maxChars = Math.Max(512, (int)(trimmed[0].Text.Length * ratio));
                    trimmed = [trimmed[0] with { Text = trimmed[0].Text[..Math.Min(maxChars, trimmed[0].Text.Length)] }];
                }

                entry = entry with { Transcript = trimmed };
                item = item with { Entry = entry };
                bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
                if (keepCount == 1)
                {
                    break;
                }

                keepCount = Math.Max(1, keepCount / 2);
            }
        }

        return (item, bytes);
    }

    private static int EstimateGraphBytes(MemoryEntity[]? entities, MemoryLink[]? links)
    {
        var total = 0;
        if (entities is { Length: > 0 }) { total += JsonSerializer.SerializeToUtf8Bytes(entities, AiModulePascalJsonContext.Default.MemoryEntityArray).Length; }
        if (links is { Length: > 0 }) { total += JsonSerializer.SerializeToUtf8Bytes(links, AiModulePascalJsonContext.Default.MemoryLinkArray).Length; }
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
