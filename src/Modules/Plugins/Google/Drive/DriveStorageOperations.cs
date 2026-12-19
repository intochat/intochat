using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Google.Drive;

internal sealed class DriveStorageOperations(IDriveNeuronContext context)
{
    public const string Root = "root";
    public const string RootName = "My Drive";
    public const string FolderType = DriveResponseMapper.FolderType;
    public const string DocumentType = "application/vnd.google-apps.document";
    public const string ShortcutType = DriveResponseMapper.ShortcutType;
    private const string GooglePrefix = "application/vnd.google-apps.";
    public const int MaxDepth = 32;
    private const string ItemFields = "id,name,mimeType,size,modifiedTime,md5Checksum,trashed,parents,shortcutDetails,capabilities(canTrash,canDelete,canModifyContent,canRename,canMoveItemWithinDrive,canMoveItemOutOfDrive,canCopy,canAddChildren,canListChildren)";

    public ItemFlags Offered => ItemFlags.Read | ItemFlags.Search | (context.CanWrite
        ? ItemFlags.Write | ItemFlags.CreateFolder | ItemFlags.Rename | ItemFlags.Copy | ItemFlags.Move | ItemFlags.Trash | ItemFlags.Delete
        : ItemFlags.None);

    public async Task<StorageDescriptor> DescribeAsync(CancellationToken ct)
    {
        Quota quota;
        try
        {
            quota = await StorageAsync(GoogleDriveOperations.About, "about?fields=storageQuota(limit,usage,usageInDrive,usageInDriveTrash)", null, ct,
                response => response.Content.ReadAsStringAsync(ct)).ConfigureAwait(true) is { } json ? DriveQuota.From(json) : Quota.Unknown;
        }
        catch (StorageException) { quota = Quota.Unknown; }
        catch (HttpRequestException) { quota = Quota.Unknown; }
        return new StorageDescriptor("Google Drive", "google-drive", quota, Offered);
    }

    public async Task<IReadOnlyList<Item>> RootsAsync(CancellationToken ct) => [await StatAsync(new(Root), ct).ConfigureAwait(true)];

    public async Task<Page<Item>> ListAsync(ItemId folder, ListQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var parent = await ListableFolderAsync(folder, ct).ConfigureAwait(true);
        var q = $"'{DriveResponseMapper.Escape(parent)}' in parents and trashed = false";
        return await PageAsync(GoogleDriveOperations.List, q, DriveResponseMapper.OrderBy(query.Sort, query.Descending), query.PageSize, query.Cursor, folder, ct).ConfigureAwait(true);
    }

    public async Task<Item> StatAsync(ItemId id, CancellationToken ct)
    {
        var file = await MetadataAsync(id, ct).ConfigureAwait(true);
        return id.Value == Root ? new Item(new ItemId(Root), RootName, ItemKind.Folder, null, ToItem(file).Modified, Flags(file)) : ToItem(file);
    }

    public async Task<Content> ReadAsync(ItemId id, ByteRange? range, CancellationToken ct)
    {
        var (bytes, mediaType, total) = await ReadBytesAsync(id, range, ct).ConfigureAwait(true);
        return new Content(bytes, mediaType, total);
    }

    public async Task<Page<Item>> SearchAsync(SearchQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var folder = query.Within is { } within ? await ListableFolderAsync(within, ct).ConfigureAwait(true) : null;
        var q = $"name contains '{DriveResponseMapper.Escape(query.Text)}' and trashed = false";
        var page = await PageAsync(GoogleDriveOperations.List, q, DriveResponseMapper.OrderBy(DigitalBrain.Capabilities.Storage.SortKey.FolderThenName, false), query.PageSize, query.Cursor, query.Within, ct).ConfigureAwait(true);
        if (folder is null) { return page; }

        var found = new List<Item>();
        foreach (var item in page.Items)
        {
            var parents = await AncestorsAsync(item.Id, ct).ConfigureAwait(true);
            if (parents.Any(parent => parent.Id.Value == folder)) { found.Add(item); }
        }
        return new(found, page.NextCursor);
    }

    public async Task<IReadOnlyList<Item>> AncestorsAsync(ItemId id, CancellationToken ct)
    {
        if (id.Value is null or Root) { return []; }
        var rootId = (await MetadataAsync(new ItemId(Root), ct).ConfigureAwait(true)).GetProperty("id").GetString();
        var file = await MetadataAsync(id, ct).ConfigureAwait(true);
        var chain = new List<Item>();
        for (var depth = 0; depth < MaxDepth; depth++)
        {
            if (!file.TryGetProperty("parents", out var parents) || parents.ValueKind != JsonValueKind.Array || parents.GetArrayLength() == 0) { break; }
            var parentId = parents[0].GetString()!;
            if (parentId == rootId) { chain.Add(new Item(new ItemId(Root), RootName, ItemKind.Folder, null, null, ItemFlags.Read)); break; }
            file = await MetadataAsync(new ItemId(parentId), ct).ConfigureAwait(true);
            chain.Add(ToItem(file));
        }
        chain.Reverse();
        return chain;
    }

    public async Task<StorageReadStream> OpenReadAsync(ItemId item, ByteRange? range, CancellationToken ct)
    {
        var file = await MetadataAsync(item, ct).ConfigureAwait(true);
        var type = file.GetProperty("mimeType").GetString() ?? "";
        if (type is FolderType or ShortcutType) { throw new Unsupported(item); }
        var modified = ToItem(file).Modified;
        var hash = file.TryGetProperty("md5Checksum", out var md5) ? md5.GetString() : null;
        if (type.StartsWith(GooglePrefix, StringComparison.Ordinal))
        {
            var (bytes, mediaType, _) = await ReadBytesAsync(item, range, ct).ConfigureAwait(true);
            return new StorageReadStream(new MemoryStream(bytes, writable: false), bytes.Length, mediaType, hash, canSeek: false, modified);
        }

        var response = await OpenStorageAsync(GoogleDriveOperations.Media, $"files/{Uri.EscapeDataString(item.Value!)}?alt=media", item, range, ct).ConfigureAwait(true);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        if (range is not null && response.StatusCode != HttpStatusCode.PartialContent)
        {
            using (response)
            {
                var cut = DriveResponseMapper.Slice(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true), range);
                return new StorageReadStream(new MemoryStream(cut, writable: false), cut.Length, contentType, hash, canSeek: false, modified);
            }
        }
        return new StorageReadStream(new DriveResponseMapper.ResponseStream(response, await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(true)),
            response.Content.Headers.ContentLength, contentType, hash, canSeek: false, modified);
    }

    public async Task<string> ListableFolderAsync(ItemId folder, CancellationToken ct)
    {
        if (folder.Value is null or Root) { return Root; }
        var file = await MetadataAsync(folder, ct).ConfigureAwait(true);
        var type = file.GetProperty("mimeType").GetString();
        if (type == FolderType) { return folder.Value; }
        if (type == ShortcutType && file.TryGetProperty("shortcutDetails", out var details)
            && details.TryGetProperty("targetMimeType", out var targetType) && targetType.GetString() == FolderType
            && details.TryGetProperty("targetId", out var target) && target.GetString() is { Length: > 0 } targetId)
        { return targetId; }
        throw new Unsupported(folder);
    }

    private async Task<Page<Item>> PageAsync(string operation, string q, string orderBy, int pageSize, string? cursor, ItemId? item, CancellationToken ct)
    {
        var path = $"files?q={Uri.EscapeDataString(q)}&fields={Uri.EscapeDataString($"nextPageToken,files({ItemFields})")}"
            + $"&orderBy={Uri.EscapeDataString(orderBy)}&pageSize={pageSize.ToString(CultureInfo.InvariantCulture)}"
            + (cursor is { Length: > 0 } ? $"&pageToken={Uri.EscapeDataString(cursor)}" : "");
        using var json = await StorageJsonAsync(operation, path, item, ct).ConfigureAwait(true);
        var root = json.RootElement;
        var items = root.TryGetProperty("files", out var files) ? files.EnumerateArray().Select(ToItem).ToList() : [];
        var next = root.TryGetProperty("nextPageToken", out var token) && token.GetString() is { Length: > 0 } value ? value : null;
        return new Page<Item>(items, next);
    }

    public async Task<JsonElement> MetadataAsync(ItemId id, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(id.Value)) { throw new NotFound(id); }
        using var json = await StorageJsonAsync(GoogleDriveOperations.Metadata, $"files/{Uri.EscapeDataString(id.Value)}?fields={Uri.EscapeDataString(ItemFields)}", id, ct).ConfigureAwait(true);
        if (json.RootElement.TryGetProperty("trashed", out var trashed) && trashed.ValueKind == JsonValueKind.True) { throw new NotFound(id); }
        return json.RootElement.Clone();
    }

    private async Task<(byte[] Bytes, string MediaType, long? Total)> ReadBytesAsync(ItemId id, ByteRange? range, CancellationToken ct)
    {
        var file = await MetadataAsync(id, ct).ConfigureAwait(true);
        var type = file.GetProperty("mimeType").GetString() ?? "";
        if (type is FolderType or ShortcutType) { throw new Unsupported(id); }
        if (type == DocumentType)
        {
            var text = await StorageAsync(GoogleDriveOperations.Export, $"files/{Uri.EscapeDataString(id.Value!)}/export?mimeType=text%2Fplain", id, ct,
                response => response.Content.ReadAsByteArrayAsync(ct)).ConfigureAwait(true);
            return (DriveResponseMapper.Slice(text, range), "text/plain", text.Length);
        }
        if (type.StartsWith(GooglePrefix, StringComparison.Ordinal)) { throw new Unsupported(id); }
        var size = ToItem(file).Size;
        var (bytes, mediaType, partial) = await StorageAsync(GoogleDriveOperations.Media, $"files/{Uri.EscapeDataString(id.Value!)}?alt=media", id, ct,
            async response => (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true), response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
                response.StatusCode == HttpStatusCode.PartialContent), range).ConfigureAwait(true);
        return (range is not null && !partial ? DriveResponseMapper.Slice(bytes, range) : bytes, mediaType, size);
    }

    public Item ToItem(JsonElement file) => DriveResponseMapper.ToItem(file, Offered);
    public ItemFlags Flags(JsonElement file) => DriveResponseMapper.Flags(file, Offered);

    private Task<JsonDocument> StorageJsonAsync(string operation, string path, ItemId? item, CancellationToken ct) =>
        StorageAsync(operation, path, item, ct, async response => await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(true), cancellationToken: ct).ConfigureAwait(true));

    private async Task<T> StorageAsync<T>(string operation, string path, ItemId? item, CancellationToken ct, Func<HttpResponseMessage, Task<T>> read, ByteRange? range = null)
    {
        using var response = await OpenStorageAsync(operation, path, item, range, ct).ConfigureAwait(true);
        return await read(response).ConfigureAwait(true);
    }

    public async Task<HttpResponseMessage> OpenStorageAsync(string operation, string path, ItemId? item, ByteRange? range, CancellationToken ct)
    {
        using var trace = context.EnterTrace();
        return await context.UseCredentialAsync(async (credential, token) =>
        {
            var response = await context.RequestAsync(new Uri(context.Options.Endpoint, path), operation, credential.Value, token, Range(range)).ConfigureAwait(true);
            if (response.IsSuccessStatusCode) { return response; }
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized) { await context.MarkExpiredAsync("The Google Drive access token was refused. Reconnect Google Drive.").ConfigureAwait(true); }
                throw DriveErrors.Map(response.StatusCode, DriveErrors.ReasonOf(await response.Content.ReadAsStringAsync(token).ConfigureAwait(true)), item);
            }
        }, ct).ConfigureAwait(true);
    }

    private static RangeHeaderValue? Range(ByteRange? range)
        => range is { } r ? new RangeHeaderValue(r.Offset, r.Length is { } length ? r.Offset + Math.Max(0, length - 1) : null) : null;
}
