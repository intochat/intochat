using Google.Software.Drive.Contracts;
using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using Microsoft.Extensions.Options;

namespace Google.Software.Drive.Internal;

internal sealed class GoogleDriveApiClient(
    HttpClient httpClient,
    IOptions<GoogleDriveOptions> options,
    TimeProvider? timeProvider = null)
{
    private const string FolderMimeType = "application/vnd.google-apps.folder";
    private const string RootAlias = "root";
    private const string DefaultRootName = "My Drive";
    private const int MaxAncestorDepth = 64;
    private const int MaxCachedNodes = 1024;
    private const string ItemFields = "id,name,mimeType,size,modifiedTime,parents";

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly GoogleDriveOptions _options = options.Value;
    private readonly Lock _rootLock = new();
    private readonly ConcurrentDictionary<string, DriveNode> _nodeCache = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, Task<DriveNode>> _inFlightNodes = new(StringComparer.Ordinal);

    private Item? _cachedRoot;
    private Task<Item>? _inFlightRoot;

    private sealed record DriveNode(Item Item, string[] Parents);

    public async Task<IReadOnlyList<Item>> ListRootsAsync(CancellationToken ct = default)
    {
        var root = await FetchRootAsync(ct);
        CacheRoot(root);
        return [root];
    }

    public async Task<Page<Item>> ListChildrenAsync(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        var pageSize = query.PageSize > 0 ? query.PageSize : _options.DefaultPageSize;
        var q = Uri.EscapeDataString($"'{folder.Value}' in parents and trashed = false");
        var cursorPart = string.IsNullOrEmpty(query.Cursor) ? string.Empty : $"&pageToken={Uri.EscapeDataString(query.Cursor)}";
        var uri = new Uri(_options.ApiBaseUri, $"files?q={q}&pageSize={pageSize}&fields=nextPageToken,files({ItemFields}){cursorPart}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var (nodes, nextCursor) = ParseNodesPage(doc.RootElement);
        CacheNodes(nodes);
        return new Page<Item>(nodes.Select(static n => n.Item).ToArray(), nextCursor);
    }

    public async Task<Item> StatAsync(ItemId id, CancellationToken ct = default)
    {
        var node = await FetchNodeAsync(id.Value, ct);
        CacheNode(node);
        return node.Item;
    }

    public async Task<Content> ReadBytesAsync(ItemId id, ByteRange? range, CancellationToken ct = default)
    {
        var uri = new Uri(_options.ApiBaseUri, $"files/{Uri.EscapeDataString(id.Value)}?alt=media");
        using var request = new HttpRequestMessage(HttpMethod.Get, uri);
        if (range is { } r)
        {
            request.Headers.Range = r.Length is { } len
                ? new RangeHeaderValue(r.Offset, r.Offset + len - 1)
                : new RangeHeaderValue(r.Offset, null);
        }

        using var response = await httpClient.SendAsync(request, ct);
        response.EnsureSuccessStatusCode();
        var bytes = await response.Content.ReadAsByteArrayAsync(ct);
        var mediaType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        var totalLength = response.Content.Headers.ContentRange?.Length ?? bytes.LongLength;
        return new Content(bytes, mediaType, totalLength);
    }

    public async Task<Page<Item>> SearchAsync(SearchQuery query, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(query);
        var escaped = (query.Text ?? string.Empty).Replace("'", "\\'", StringComparison.Ordinal);
        var q = Uri.EscapeDataString($"name contains '{escaped}' and trashed = false");
        var pageSize = query.PageSize > 0 ? query.PageSize : _options.DefaultPageSize;
        var cursorPart = string.IsNullOrEmpty(query.Cursor) ? string.Empty : $"&pageToken={Uri.EscapeDataString(query.Cursor)}";
        var uri = new Uri(_options.ApiBaseUri, $"files?q={q}&pageSize={pageSize}&fields=nextPageToken,files({ItemFields}){cursorPart}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var (nodes, nextCursor) = ParseNodesPage(doc.RootElement);
        CacheNodes(nodes);

        if (query.Within is not { } within || string.IsNullOrWhiteSpace(within.Value))
        {
            return new Page<Item>(nodes.Select(static n => n.Item).ToArray(), nextCursor);
        }

        var root = await GetCachedRootAsync(ct);
        var targetFolderId = string.Equals(within.Value, RootAlias, StringComparison.OrdinalIgnoreCase)
            ? root.Id.Value
            : within.Value;

        if (nodes.Count == 0)
        {
            return new Page<Item>([], nextCursor);
        }

        var matched = new bool[nodes.Count];
        using var gate = new SemaphoreSlim(StorageExtensions.DefaultMaxAncestorConcurrency, StorageExtensions.DefaultMaxAncestorConcurrency);
        var checks = new Task[nodes.Count];
        for (var i = 0; i < nodes.Count; i++)
        {
            var index = i;
            var node = nodes[i];
            checks[i] = CheckDescendantAsync(node, targetFolderId, root.Id.Value, index, matched, gate, ct);
        }

        await Task.WhenAll(checks);

        var filtered = new List<Item>(nodes.Count);
        for (var i = 0; i < nodes.Count; i++)
        {
            if (matched[i])
            {
                filtered.Add(nodes[i].Item);
            }
        }

        return new Page<Item>(filtered, nextCursor);
    }

    public async Task<IReadOnlyList<Item>> GetAncestorsAsync(ItemId id, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(id.Value) || string.Equals(id.Value, RootAlias, StringComparison.OrdinalIgnoreCase))
        {
            return [];
        }

        var root = await GetCachedRootAsync(ct);
        if (string.Equals(id.Value, root.Id.Value, StringComparison.Ordinal))
        {
            return [];
        }

        var current = await GetOrFetchNodeAsync(id.Value, ct);
        var chain = new List<Item>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { id.Value };

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (current.Parents.Length == 0)
            {
                break;
            }

            var parentId = current.Parents[0];
            if (string.IsNullOrWhiteSpace(parentId) || !visited.Add(parentId))
            {
                break;
            }

            if (string.Equals(parentId, root.Id.Value, StringComparison.Ordinal)
                || string.Equals(parentId, RootAlias, StringComparison.OrdinalIgnoreCase))
            {
                chain.Add(root);
                break;
            }

            var parentNode = await GetOrFetchNodeAsync(parentId, ct);
            chain.Add(parentNode.Item);
            current = parentNode;
        }

        chain.Reverse();
        return chain;
    }

    public async Task<(OperationId OperationId, Item Item)> ExecuteWriteAsync(WritePlan plan, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(plan);
        var opId = new OperationId($"gdrive-{Guid.NewGuid():N}");

        var folderPrefix = plan.TargetFolder is { } tf && !string.IsNullOrWhiteSpace(tf.Value) ? tf.Value.TrimEnd('/') + "/" : string.Empty;
        var path = folderPrefix + (plan.Name ?? plan.Source?.Value ?? "untitled");
        var bytes = plan.Inline ?? ReadOnlyMemory<byte>.Empty;
        const string mediaType = "application/octet-stream";

        var uploadUri = new Uri(_options.UploadBaseUri, $"files?uploadType=media&name={Uri.EscapeDataString(path)}");
        using var content = new ByteArrayContent(bytes.ToArray());
        content.Headers.ContentType = new MediaTypeHeaderValue(mediaType);
        using var response = await httpClient.PostAsync(uploadUri, content, ct);
        response.EnsureSuccessStatusCode();

        var body = await response.Content.ReadAsStringAsync(ct);
        Item item;
        if (!string.IsNullOrWhiteSpace(body) && body.TrimStart().StartsWith('{'))
        {
            using var doc = JsonDocument.Parse(body);
            item = ParseItem(doc.RootElement, fallbackId: path, fallbackName: path);
        }
        else
        {
            item = new Item(
                new ItemId(path),
                path,
                plan.Kind == WriteKind.CreateFolder ? ItemKind.Folder : ItemKind.File,
                bytes.Length,
                _time.GetUtcNow(),
                ItemFlags.Read | ItemFlags.Write | ItemFlags.CloudOnly);
        }

        _nodeCache.TryRemove(item.Id.Value, out _);
        return (opId, item);
    }

    public async Task<StorageReadStream> OpenReadStreamAsync(ItemId item, ByteRange? range, CancellationToken ct = default)
    {
        var content = await ReadBytesAsync(item, range, ct);
        return new StorageReadStream(
            new MemoryStream(content.Bytes.ToArray(), writable: false),
            content.TotalLength,
            content.MediaType,
            eTag: null,
            canSeek: true,
            modified: null);
    }

    public Task<StorageWriteStream> OpenWriteStreamAsync(WritePlan plan, CancellationToken _ = default)
        => Task.FromResult<StorageWriteStream>(new GoogleDriveWriteStream(this, plan));

    private async Task CheckDescendantAsync(
        DriveNode node,
        string targetFolderId,
        string rootId,
        int index,
        bool[] matched,
        SemaphoreSlim gate,
        CancellationToken ct)
    {
        await gate.WaitAsync(ct);
        try
        {
            matched[index] = await IsDescendantOfAsync(node, targetFolderId, rootId, ct);
        }
        finally
        {
            gate.Release();
        }
    }

    private async Task<bool> IsDescendantOfAsync(DriveNode node, string targetFolderId, string rootId, CancellationToken ct)
    {
        var currentParents = node.Parents;
        var visited = new HashSet<string>(StringComparer.Ordinal) { node.Item.Id.Value };

        for (var depth = 0; depth < MaxAncestorDepth; depth++)
        {
            if (currentParents.Length == 0)
            {
                return false;
            }

            foreach (var candidate in currentParents)
            {
                if (string.Equals(candidate, targetFolderId, StringComparison.Ordinal)
                    || (string.Equals(targetFolderId, rootId, StringComparison.Ordinal)
                        && string.Equals(candidate, RootAlias, StringComparison.OrdinalIgnoreCase)))
                {
                    return true;
                }
            }

            var parentId = currentParents[0];
            if (string.IsNullOrWhiteSpace(parentId)
                || string.Equals(parentId, rootId, StringComparison.Ordinal)
                || string.Equals(parentId, RootAlias, StringComparison.OrdinalIgnoreCase)
                || !visited.Add(parentId))
            {
                return false;
            }

            var parentNode = await GetOrFetchNodeAsync(parentId, ct);
            currentParents = parentNode.Parents;
        }

        return false;
    }

    private async Task<Item> GetCachedRootAsync(CancellationToken ct)
    {
        if (_cachedRoot is { } cached)
        {
            return cached;
        }

        Task<Item> task;
        lock (_rootLock)
        {
            if (_cachedRoot is { } doubleChecked)
            {
                return doubleChecked;
            }

            task = _inFlightRoot ??= FetchAndCacheRootAsync();
        }

        return await task.WaitAsync(ct);
    }

    private async Task<Item> FetchAndCacheRootAsync()
    {
        try
        {
            var root = await FetchRootAsync(CancellationToken.None);
            CacheRoot(root);
            return root;
        }
        finally
        {
            lock (_rootLock)
            {
                _inFlightRoot = null;
            }
        }
    }

    private void CacheRoot(Item root)
    {
        lock (_rootLock)
        {
            _cachedRoot = root;
        }
    }

    private async Task<Item> FetchRootAsync(CancellationToken ct)
    {
        var uri = new Uri(_options.ApiBaseUri, "files/root?fields=id,name,mimeType,modifiedTime");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParseItem(doc.RootElement, defaultKind: ItemKind.Folder, fallbackId: RootAlias, fallbackName: DefaultRootName);
    }

    private async Task<DriveNode> GetOrFetchNodeAsync(string id, CancellationToken ct)
    {
        if (_nodeCache.TryGetValue(id, out var cached))
        {
            return cached;
        }

        var task = _inFlightNodes.GetOrAdd(id, FetchAndCacheNodeAsync);
        return await task.WaitAsync(ct);
    }

    private async Task<DriveNode> FetchAndCacheNodeAsync(string id)
    {
        try
        {
            var node = await FetchNodeAsync(id, CancellationToken.None);
            CacheNode(node);
            return node;
        }
        finally
        {
            _inFlightNodes.TryRemove(id, out _);
        }
    }

    private async Task<DriveNode> FetchNodeAsync(string id, CancellationToken ct)
    {
        var uri = new Uri(_options.ApiBaseUri, $"files/{Uri.EscapeDataString(id)}?fields={ItemFields}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParseNode(doc.RootElement, fallbackId: id);
    }

    private void CacheNodes(IReadOnlyList<DriveNode> nodes)
    {
        foreach (var node in nodes)
        {
            CacheNode(node);
        }
    }

    private void CacheNode(DriveNode node)
    {
        if (string.IsNullOrWhiteSpace(node.Item.Id.Value))
        {
            return;
        }

        if (_nodeCache.Count >= MaxCachedNodes && !_nodeCache.ContainsKey(node.Item.Id.Value))
        {
            _nodeCache.Clear();
        }

        _nodeCache[node.Item.Id.Value] = node;
    }

    private sealed class GoogleDriveWriteStream(GoogleDriveApiClient api, WritePlan plan)
        : StorageWriteStream(new MemoryStream())
    {
        protected override async Task<ItemId> CommitCore(CancellationToken ct)
        {
            var ms = (MemoryStream)Content;
            var (_, item) = await api.ExecuteWriteAsync(plan with { Inline = ms.ToArray() }, ct);
            return item.Id;
        }

        protected override Task AbortCore(CancellationToken ct) => Task.CompletedTask;
    }

    private static (List<DriveNode> Nodes, string? NextCursor) ParseNodesPage(JsonElement root)
    {
        var nodes = new List<DriveNode>();
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in files.EnumerateArray())
            {
                nodes.Add(ParseNode(element));
            }
        }

        var nextCursor = root.TryGetProperty("nextPageToken", out var token) && token.ValueKind == JsonValueKind.String
            ? token.GetString()
            : null;
        return (nodes, nextCursor);
    }

    private static DriveNode ParseNode(JsonElement element, ItemKind? defaultKind = null, string? fallbackId = null, string? fallbackName = null)
    {
        var item = ParseItem(element, defaultKind, fallbackId, fallbackName);
        var parents = ParseParents(element);
        return new DriveNode(item, parents);
    }

    private static string[] ParseParents(JsonElement element)
    {
        if (!element.TryGetProperty("parents", out var parentsProp) || parentsProp.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var count = parentsProp.GetArrayLength();
        if (count == 0)
        {
            return [];
        }

        var list = new List<string>(count);
        foreach (var entry in parentsProp.EnumerateArray())
        {
            if (entry.ValueKind == JsonValueKind.String && entry.GetString() is { Length: > 0 } parentId)
            {
                list.Add(parentId);
            }
        }

        return [.. list];
    }

    private static Item ParseItem(JsonElement element, ItemKind? defaultKind = null, string? fallbackId = null, string? fallbackName = null)
    {
        var id = element.TryGetProperty("id", out var idProp) && idProp.ValueKind == JsonValueKind.String
            ? idProp.GetString() ?? fallbackId ?? string.Empty
            : fallbackId ?? string.Empty;
        var name = element.TryGetProperty("name", out var nameProp) && nameProp.ValueKind == JsonValueKind.String
            ? nameProp.GetString() ?? fallbackName ?? id
            : fallbackName ?? id;
        var mimeType = element.TryGetProperty("mimeType", out var mimeProp) && mimeProp.ValueKind == JsonValueKind.String
            ? mimeProp.GetString()
            : null;
        var kind = defaultKind ?? (string.Equals(mimeType, FolderMimeType, StringComparison.OrdinalIgnoreCase)
            ? ItemKind.Folder
            : ItemKind.File);

        long? size = null;
        if (element.TryGetProperty("size", out var sizeProp))
        {
            if (sizeProp.ValueKind == JsonValueKind.Number && sizeProp.TryGetInt64(out var num))
            {
                size = num;
            }
            else if (sizeProp.ValueKind == JsonValueKind.String && long.TryParse(sizeProp.GetString(), out var parsed))
            {
                size = parsed;
            }
        }

        DateTimeOffset? modified = null;
        if (element.TryGetProperty("modifiedTime", out var modProp)
            && modProp.ValueKind == JsonValueKind.String
            && DateTimeOffset.TryParse(modProp.GetString(), out var parsedTime))
        {
            modified = parsedTime;
        }

        return new Item(
            new ItemId(id),
            name,
            kind,
            size,
            modified,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Search | ItemFlags.CloudOnly);
    }
}
