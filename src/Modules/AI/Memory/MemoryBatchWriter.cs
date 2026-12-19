using System.Text.Json;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

internal static class MemoryBatchWriter
{
    internal const int MaxItemsPerCall = MemoryBatchChunkPolicy.DefaultMaxItemsPerChunk;
    internal const int MaxBatchBytes = MemoryBatchChunkPolicy.DefaultMaxChunkBytes;
    private const int MaxSingleItemBytes = 700_000;
    private static readonly MemoryBatchChunkPolicy ChunkPolicy = MemoryBatchChunkPolicy.Default;

    public static async Task WritePageAsync(IPersonalMemory memory, MemoryArchivePage page, IRelateGraph? graph = null, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(memory);
        ArgumentNullException.ThrowIfNull(page);
        if (page.Items.Length == 0) { return; }

        var chunk = new List<MemoryBatchItem>(Math.Min(MaxItemsPerCall, page.Items.Length));
        var (chunkBytes, graphSent) = (0, false);

        foreach (var rawItem in page.Items)
        {
            var (item, itemBytes) = BoundItemSize(rawItem);
            if (ChunkPolicy.ShouldFlush(chunk.Count, chunkBytes, itemBytes))
            {
                graphSent = await FlushChunkAsync(memory, graph, chunk, chunkBytes, graphSent ? null : page.Entities, graphSent ? null : page.Links, ct).ConfigureAwait(false) || graphSent;
                chunk.Clear();
                chunkBytes = 0;
            }
            chunk.Add(item);
            chunkBytes += itemBytes;
        }

        if (chunk.Count > 0)
        {
            _ = await FlushChunkAsync(memory, graph, chunk, chunkBytes, graphSent ? null : page.Entities, graphSent ? null : page.Links, ct).ConfigureAwait(false);
        }
    }

    private static async Task<bool> FlushChunkAsync(
        IPersonalMemory memory, IRelateGraph? graph, List<MemoryBatchItem> chunk, int chunkBytes, MemoryEntity[]? entities, MemoryLink[]? links, CancellationToken ct)
    {
        if (entities is not { Length: > 0 } && links is not { Length: > 0 })
        {
            await memory.SaveBatch([.. chunk], null, null, ct).ConfigureAwait(false);
            return false;
        }

        if (ChunkPolicy.FitsSingleArgumentBudget(chunkBytes, EstimateGraphBytes(entities, links)))
        {
            await memory.SaveBatch([.. chunk], entities, links, ct).ConfigureAwait(false);
            return true;
        }

        if (graph is not null)
        {
            await WriteGraphDirectAsync(memory, graph, chunk, entities, links, ct).ConfigureAwait(false);
            return true;
        }

        await WriteChunkedSlicesAsync(memory, chunk, entities, links, ct).ConfigureAwait(false);
        return true;
    }

    private static async Task WriteGraphDirectAsync(
        IPersonalMemory memory, IRelateGraph graph, List<MemoryBatchItem> chunk, MemoryEntity[]? entities, MemoryLink[]? links, CancellationToken ct)
    {
        await memory.SaveBatch([.. chunk], null, null, ct).ConfigureAwait(false);
        for (var i = 0; i < (entities?.Length ?? 0); i += 256)
        {
            await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(graph, entities!.Skip(i).Take(256).ToArray(), [], ct).ConfigureAwait(false);
        }
        for (var i = 0; i < (links?.Length ?? 0); i += 256)
        {
            await MemoryGraphOntology.ExecuteBatchedGraphWriteAsync(graph, [], links!.Skip(i).Take(256).ToArray(), ct).ConfigureAwait(false);
        }
    }

    private static async Task WriteChunkedSlicesAsync(IPersonalMemory memory, List<MemoryBatchItem> chunk, MemoryEntity[]? entities, MemoryLink[]? links, CancellationToken ct)
    {
        var (entitySlices, linkSlices) = (ChunkArray(entities, 64), ChunkArray(links, 128));
        var maxSlices = Math.Max(1, Math.Max(entitySlices.Count, linkSlices.Count));
        for (var i = 0; i < maxSlices; i++)
        {
            var eSlice = i < entitySlices.Count ? entitySlices[i] : null;
            var lSlice = i < linkSlices.Count ? linkSlices[i] : null;
            var entries = i == 0 ? [.. chunk] : new[] { chunk[0] with { Entry = chunk[0].Entry with { Transcript = null } } };
            await memory.SaveBatch(entries, eSlice, lSlice, ct).ConfigureAwait(false);
        }
    }

    private static (MemoryBatchItem Item, int Bytes) BoundItemSize(MemoryBatchItem item)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
        if (bytes <= MaxSingleItemBytes) { return (item, bytes); }

        var summary = item.Entry.Summary ?? string.Empty;
        if (summary.Length > MemoryEntryNeuronState.MaxSummaryCharacters)
        {
            item = item with { Entry = item.Entry with { Summary = string.Concat(summary.AsSpan(0, MemoryEntryNeuronState.MaxSummaryCharacters - 16), "\n...[truncated]") } };
            bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
            if (bytes <= MaxSingleItemBytes) { return (item, bytes); }
        }

        return item.Entry.Transcript is { Length: > 0 } ? ShrinkTranscript(item, bytes) : (item, bytes);
    }

    private static (MemoryBatchItem Item, int Bytes) ShrinkTranscript(MemoryBatchItem item, int bytes)
    {
        var transcript = item.Entry.Transcript!;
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
            item = item with { Entry = item.Entry with { Transcript = trimmed } };
            bytes = JsonSerializer.SerializeToUtf8Bytes(item, AiModulePascalJsonContext.Default.MemoryBatchItem).Length;
            if (keepCount == 1) { break; }
            keepCount = Math.Max(1, keepCount / 2);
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
        if (source is null || source.Length == 0) { return result; }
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
