using System.Collections.Concurrent;
using System.Net.Http.Headers;
using System.Text.Json;
using Google.Software.Drive.Contracts;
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
    private const string ItemFields = "id,name,mimeType,size,modifiedTime,parents";
    private const int MaxAncestorDepth = 64;
    private const int MaxCachedNodes = 1024;
    internal static readonly TimeSpan NodeCacheTtl = TimeSpan.FromMinutes(5);

    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly GoogleDriveOptions _options = options.Value;
    private readonly ConcurrentDictionary<string, Lazy<Task<DriveNode>>> _nodeCache = new(StringComparer.Ordinal);
    private DriveNode? _cachedRoot;

    private sealed record DriveNode(Item Item, string[] Parents, DateTimeOffset CachedAtUtc);

    public async Task<IReadOnlyList<Item>> ListRootsAsync(CancellationToken ct = default)
    {
        var root = await GetRootNodeAsync(ct);
        return [root.Item];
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
        var node = await GetNodeAsync(id.Value, ct);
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

        var root = await GetRootNodeAsync(ct);
        var targetFolderId = string.Equals(within.Value, "root", StringComparison.OrdinalIgnoreCase)
            ? root.Item.Id.Value
            : within.Value;

        var matched = new bool[nodes.Count];
        await Parallel.ForEachAsync(
            Enumerable.Range(0, nodes.Count),
            new ParallelOptions
            {
                MaxDegreeOfParallelism = 8,
                TaskScheduler = TaskScheduler.Default,
                CancellationToken = ct,
            },
            async (index, token) =>
            {
                matched[index] = await IsDescendantOfAsync(nodes[index], targetFolderId, root.Item.Id.Value, token);
            });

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
        var current = await GetNodeAsync(id.Value, ct);
        var chain = new List<Item>();
        var visited = new HashSet<string>(StringComparer.Ordinal) { current.Item.Id.Value };
        var parentId = current.Parents.FirstOrDefault();

        for (var depth = 0; depth < MaxAncestorDepth && !string.IsNullOrWhiteSpace(parentId); depth++)
        {
            if (!visited.Add(parentId))
            {
                break;
            }

            var parentNode = await GetNodeAsync(parentId, ct);
            chain.Add(parentNode.Item);
            parentId = parentNode.Parents.FirstOrDefault();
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
            item = ParseNode(doc.RootElement, fallbackId: path, fallbackName: path).Item;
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

        if (plan.Kind is WriteKind.Move or WriteKind.Rename or WriteKind.Delete)
        {
            _nodeCache.Clear();
        }
        else
        {
            _nodeCache.TryRemove(item.Id.Value, out _);
        }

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

    private async Task<DriveNode> GetRootNodeAsync(CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_cachedRoot is { } cached && now - cached.CachedAtUtc < NodeCacheTtl)
        {
            return cached;
        }

        var uri = new Uri(_options.ApiBaseUri, $"files/root?fields={ItemFields}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        var node = ParseNode(doc.RootElement, defaultKind: ItemKind.Folder);
        _cachedRoot = node;
        CacheNode(node);
        return node;
    }

    private async Task<DriveNode> GetNodeAsync(string id, CancellationToken ct)
    {
        var now = _time.GetUtcNow();
        if (_nodeCache.TryGetValue(id, out var existing))
        {
            try
            {
                var cached = await existing.Value.WaitAsync(ct);
                if (now - cached.CachedAtUtc < NodeCacheTtl)
                {
                    return cached;
                }

                _nodeCache.TryRemove(new KeyValuePair<string, Lazy<Task<DriveNode>>>(id, existing));
            }
            catch
            {
                _nodeCache.TryRemove(new KeyValuePair<string, Lazy<Task<DriveNode>>>(id, existing));
                throw;
            }
        }

        if (_nodeCache.Count >= MaxCachedNodes)
        {
            _nodeCache.Clear();
        }

        var lazy = _nodeCache.GetOrAdd(
            id,
            key => new Lazy<Task<DriveNode>>(() => FetchNodeCoreAsync(key, ct), LazyThreadSafetyMode.ExecutionAndPublication));

        try
        {
            return await lazy.Value.WaitAsync(ct);
        }
        catch
        {
            _nodeCache.TryRemove(new KeyValuePair<string, Lazy<Task<DriveNode>>>(id, lazy));
            throw;
        }
    }

    private async Task<DriveNode> FetchNodeCoreAsync(string id, CancellationToken ct)
    {
        var uri = new Uri(_options.ApiBaseUri, $"files/{Uri.EscapeDataString(id)}?fields={ItemFields}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParseNode(doc.RootElement);
    }

    private async Task<bool> IsDescendantOfAsync(DriveNode node, string targetFolderId, string rootId, CancellationToken ct)
    {
        if (string.Equals(node.Item.Id.Value, targetFolderId, StringComparison.Ordinal))
        {
            return true;
        }

        var visited = new HashSet<string>(StringComparer.Ordinal) { node.Item.Id.Value };
        var parentId = node.Parents.FirstOrDefault();
        for (var depth = 0; depth < MaxAncestorDepth && !string.IsNullOrWhiteSpace(parentId); depth++)
        {
            if (string.Equals(parentId, targetFolderId, StringComparison.Ordinal))
            {
                return true;
            }

            if (string.Equals(parentId, rootId, StringComparison.Ordinal) || !visited.Add(parentId))
            {
                return false;
            }

            var parentNode = await GetNodeAsync(parentId, ct);
            parentId = parentNode.Parents.FirstOrDefault();
        }

        return false;
    }

    private void CacheNodes(IReadOnlyList<DriveNode> nodes)
    {
        for (var i = 0; i < nodes.Count; i++)
        {
            CacheNode(nodes[i]);
        }
    }

    private void CacheNode(DriveNode node)
    {
        if (string.IsNullOrWhiteSpace(node.Item.Id.Value))
        {
            return;
        }

        if (_nodeCache.Count >= MaxCachedNodes)
        {
            _nodeCache.Clear();
        }

        _nodeCache[node.Item.Id.Value] = new Lazy<Task<DriveNode>>(Task.FromResult(node));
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

    private (List<DriveNode> Nodes, string? NextCursor) ParseNodesPage(JsonElement root)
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

    private DriveNode ParseNode(JsonElement element, ItemKind? defaultKind = null, string? fallbackId = null, string? fallbackName = null)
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

        string[] parents = [];
        if (element.TryGetProperty("parents", out var parentsProp) && parentsProp.ValueKind == JsonValueKind.Array)
        {
            var list = new List<string>();
            foreach (var p in parentsProp.EnumerateArray())
            {
                if (p.ValueKind == JsonValueKind.String && p.GetString() is { Length: > 0 } pv)
                {
                    list.Add(pv);
                }
            }

            parents = [.. list];
        }

        var item = new Item(
            new ItemId(id),
            name,
            kind,
            size,
            modified,
            ItemFlags.Read | ItemFlags.Write | ItemFlags.Search | ItemFlags.CloudOnly);
        return new DriveNode(item, parents, _time.GetUtcNow());
    }
}
