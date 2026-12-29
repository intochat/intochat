using System.ComponentModel;
using System.Text;
using IntoChat.Contracts;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.Storage.Operations;
using ReadOnlyAttribute = Orleans.Concurrency.ReadOnlyAttribute;

namespace IntoChat.Sdk.Storage;

[Capability("storage", 1), NeuronAlias("storage")]
public interface IStorage
{
    [ReadOnly]
    [Description("Describe this storage: its label, kind, quota and the actions it allows.")]
    Task<StorageDescriptor> Describe(CancellationToken ct = default);

    [Description("The top-level folders this storage offers.")]
    Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default);

    [Description("List one page of the files and folders inside a folder, sorted.")]
    Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default);

    [Description("Get the name, kind, size, modified time and allowed actions of one item.")]
    Task<Item> Stat(ItemId id, CancellationToken ct = default);

    [Description("Read the bytes of a file, whole or a byte range.")]
    Task<Content> Read(ItemId id, ByteRange? range, CancellationToken ct = default);

    [Description("Start a change: create a folder, write a file, move, copy, rename or delete. Returns the operation id.")]
    Task<OperationId> Write(WritePlan plan, CancellationToken ct = default);

    [Description("Search this storage for items by name.")]
    Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default);

    [ReadOnly]
    [Description("The folders that contain an item, from the root down.")]
    Task<IReadOnlyList<Item>> Ancestors(ItemId id, CancellationToken ct = default);

    [Description("Open a file for streaming read, whole or a byte range. Host-local only.")]
    Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default);

    [Description("Open a streaming write for a file; commit to finish, abort or dispose to discard. Host-local only.")]
    Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default);
}

public static class StorageExtensions
{
    public static async Task<string> ReadText(this IStorage storage, ItemId id, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var content = await storage.Read(id, null, ct).ConfigureAwait(false);
        return Encoding.UTF8.GetString(content.Bytes.Span);
    }

    public static async Task<Item?> ResolvePath(this IStorage storage, string relativePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(relativePath);
        var segments = relativePath.Split(['/', '\\'], StringSplitOptions.RemoveEmptyEntries);
        var roots = await storage.Roots(ct).ConfigureAwait(false);
        if (segments.Length == 0) { return roots.Count > 0 ? roots[0] : null; }
        var current = roots.FirstOrDefault(r => string.Equals(r.Name, segments[0], StringComparison.OrdinalIgnoreCase));
        var startIndex = current is null && roots.Count == 1 ? 0 : 1;
        current ??= roots.Count == 1 ? roots[0] : null;
        for (var i = startIndex; current is not null && i < segments.Length; i++)
        {
            if (current.Kind != ItemKind.Folder) { return null; }
            current = await FindChildByNameAsync(storage, current.Id, segments[i], ct).ConfigureAwait(false);
        }
        return current;
    }

    private static async Task<Item?> FindChildByNameAsync(IStorage storage, ItemId folderId, string segment, CancellationToken ct)
    {
        string? cursor = null;
        do
        {
            var page = await storage.List(folderId, new ListQuery(Cursor: cursor, PageSize: 100), ct).ConfigureAwait(false);
            if (page.Items.FirstOrDefault(item => string.Equals(item.Name, segment, StringComparison.OrdinalIgnoreCase)) is { } match) { return match; }
            cursor = page.NextCursor;
        }
        while (!string.IsNullOrEmpty(cursor));
        return null;
    }

    public const int DefaultMaxAncestorConcurrency = 8;

    public static async Task<IReadOnlyList<Item>[]> ResolveAncestorsBatchAsync(
        this IStorage storage,
        IReadOnlyList<Item> items,
        int maxConcurrency = DefaultMaxAncestorConcurrency,
        bool fallbackOnStorageException = false,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        ArgumentNullException.ThrowIfNull(items);
        if (maxConcurrency <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(maxConcurrency), maxConcurrency, "Concurrency limit must be positive.");
        }

        if (items.Count == 0)
        {
            return [];
        }

        var results = new IReadOnlyList<Item>[items.Count];
        using var gate = new SemaphoreSlim(maxConcurrency, maxConcurrency);
        var tasks = new Task[items.Count];
        for (var i = 0; i < items.Count; i++)
        {
            var index = i;
            var itemId = items[i].Id;
            tasks[i] = ResolveOneAsync(storage, itemId, index, results, gate, fallbackOnStorageException, ct);
        }

        await Task.WhenAll(tasks).ConfigureAwait(false);
        return results;
    }

    private static async Task ResolveOneAsync(
        IStorage storage,
        ItemId itemId,
        int index,
        IReadOnlyList<Item>[] results,
        SemaphoreSlim gate,
        bool fallbackOnStorageException,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            results[index] = await storage.Ancestors(itemId, ct).ConfigureAwait(false);
        }
        catch (StorageException) when (fallbackOnStorageException)
        {
            results[index] = [];
        }
        finally
        {
            gate.Release();
        }
    }

    public static async Task<string> ReadTextByPath(this IStorage storage, string relativePath, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(storage);
        var item = await storage.ResolvePath(relativePath, ct).ConfigureAwait(false)
            ?? throw new System.IO.FileNotFoundException($"File '{relativePath}' was not found in storage.");
        return await storage.ReadText(item.Id, ct).ConfigureAwait(false);
    }
}
