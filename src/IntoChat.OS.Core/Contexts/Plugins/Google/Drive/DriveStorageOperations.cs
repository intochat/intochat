using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using DigitalBrain.Capabilities.Connections;
using DigitalBrain.Capabilities.Storage;
using CultureInfo = System.Globalization.CultureInfo;
using DateTimeStyles = System.Globalization.DateTimeStyles;
using NumberStyles = System.Globalization.NumberStyles;

namespace IntoChat.OS.Modules.Google.Drive;

internal sealed class DriveStorageOperations(
    Func<DriveModuleOptions> options,
    Func<IDisposable?> enterTrace,
    Func<Func<Credential, CancellationToken, Task<HttpResponseMessage>>, CancellationToken, Task<HttpResponseMessage>> useCredential,
    Func<Uri, string, string, CancellationToken, RangeHeaderValue?, HttpMethod?, HttpContent?, Task<HttpResponseMessage>> sendRequest,
    Func<string, Task> markExpired,
    Func<bool> canWrite)
{
    public const string Root = "root";
    public const string RootName = "My Drive";
    public const string FolderType = "application/vnd.google-apps.folder";
    public const string DocumentType = "application/vnd.google-apps.document";
    public const string ShortcutType = "application/vnd.google-apps.shortcut";
    private const string GooglePrefix = "application/vnd.google-apps.";
    public const int MaxDepth = 32;
    private const string ItemFields = "id,name,mimeType,size,modifiedTime,md5Checksum,trashed,parents,shortcutDetails,capabilities(canTrash,canDelete,canModifyContent,canRename,canMoveItemWithinDrive,canMoveItemOutOfDrive,canCopy,canAddChildren,canListChildren)";

    public ItemFlags Offered => ItemFlags.Read | ItemFlags.Search | (canWrite()
        ? ItemFlags.Write | ItemFlags.CreateFolder | ItemFlags.Rename | ItemFlags.Copy | ItemFlags.Move | ItemFlags.Trash | ItemFlags.Delete : ItemFlags.None);

    public async Task<StorageDescriptor> DescribeAsync(CancellationToken ct)
    {
        Quota quota;
        try
        {
            quota = await StorageAsync(GoogleDriveOperations.About, "about?fields=storageQuota(limit,usage,usageInDrive,usageInDriveTrash)", null, ct,
                async response => DriveQuota.From(await response.Content.ReadAsStringAsync(ct))).ConfigureAwait(true);
        }
        catch (StorageException) { quota = Quota.Unknown; }
        catch (HttpRequestException) { quota = Quota.Unknown; }
        return new StorageDescriptor("Google Drive", "google-drive", quota, Offered);
    }

    public async Task<IReadOnlyList<Item>> RootsAsync(CancellationToken ct)
        => [await StatAsync(new(Root), ct).ConfigureAwait(true)];

    public async Task<Page<Item>> ListAsync(ItemId folder, ListQuery query, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(query);
        var parent = await ListableFolderAsync(folder, ct).ConfigureAwait(true);
        var q = $"'{Escape(parent)}' in parents and trashed = false";
        return await PageAsync(GoogleDriveOperations.List, q, OrderBy(query.Sort, query.Descending), query.PageSize, query.Cursor, folder, ct).ConfigureAwait(true);
    }

    public async Task<Item> StatAsync(ItemId id, CancellationToken ct)
    {
        var file = await MetadataAsync(id, ct).ConfigureAwait(true);
        // My Drive answers with its real id; callers keep the alias they asked for.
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
        var q = $"name contains '{Escape(query.Text)}' and trashed = false";
        var page = await PageAsync(GoogleDriveOperations.List, q, OrderBy(SortKey.FolderThenName, false), query.PageSize, query.Cursor, query.Within, ct).ConfigureAwait(true);
        if (folder is null) { return page; }
        var found = new List<Item>();
        foreach (var item in page.Items)
        {
            var parents = await AncestorsAsync(item.Id, ct).ConfigureAwait(true);
            if (parents.Any(parent => parent.Id.Value == folder)) { found.Add(item); }
        }
        return new(found, page.NextCursor);
    }

    // The folders holding an item, My Drive first, excluding the item; parents[0] at each step, at most MaxDepth deep.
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
            if (parentId == rootId)
            {
                chain.Add(new Item(new ItemId(Root), RootName, ItemKind.Folder, null, null, ItemFlags.Read));
                break;
            }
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
        if (type == FolderType || type == ShortcutType) { throw new Unsupported(item); }
        var modified = ToItem(file).Modified;
        var hash = file.TryGetProperty("md5Checksum", out var md5) ? md5.GetString() : null;
        if (type.StartsWith(GooglePrefix, StringComparison.Ordinal))
        {
            // Google documents stream their text export; other Google formats have none.
            var (bytes, mediaType, _) = await ReadBytesAsync(item, range, ct).ConfigureAwait(true);
            return new StorageReadStream(new MemoryStream(bytes, writable: false), bytes.Length, mediaType, hash, canSeek: false, modified);
        }
        var path = $"files/{Uri.EscapeDataString(item.Value!)}?alt=media";
        var response = await OpenStorageAsync(GoogleDriveOperations.Media, path, item, range, ct).ConfigureAwait(true);
        var contentType = response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream";
        if (range is not null && response.StatusCode != HttpStatusCode.PartialContent)
        {
            // The server ignored Range and sent the whole file: cut the range here.
            using (response)
            {
                var cut = Slice(await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true), range);
                return new StorageReadStream(new MemoryStream(cut, writable: false), cut.Length, contentType, hash, canSeek: false, modified);
            }
        }
        return new StorageReadStream(new ResponseStream(response, await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(true)), response.Content.Headers.ContentLength, contentType, hash, canSeek: false, modified);
    }

    // A folder to list: My Drive, a folder, or the target of a folder shortcut (one hop only).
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

    private static string OrderBy(SortKey sort, bool descending)
    {
        var keys = sort switch
        {
            SortKey.Name => ["name_natural"],
            SortKey.Modified => ["modifiedTime"],
            SortKey.Size => ["quotaBytesUsed"],
            _ => new[] { "folder", "name_natural" },
        };
        return string.Join(',', keys.Select(key => descending ? key + " desc" : key));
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
        if (type == FolderType || type == ShortcutType) { throw new Unsupported(id); }
        if (type == DocumentType)
        {
            var text = await StorageAsync(GoogleDriveOperations.Export, $"files/{Uri.EscapeDataString(id.Value!)}/export?mimeType=text%2Fplain", id, ct,
                response => response.Content.ReadAsByteArrayAsync(ct)).ConfigureAwait(true);
            return (Slice(text, range), "text/plain", text.Length);
        }
        if (type.StartsWith(GooglePrefix, StringComparison.Ordinal)) { throw new Unsupported(id); }
        var size = ToItem(file).Size;
        var (bytes, mediaType, partial) = await StorageAsync(GoogleDriveOperations.Media, $"files/{Uri.EscapeDataString(id.Value!)}?alt=media", id, ct,
            async response => (await response.Content.ReadAsByteArrayAsync(ct).ConfigureAwait(true), response.Content.Headers.ContentType?.MediaType ?? "application/octet-stream",
                response.StatusCode == HttpStatusCode.PartialContent), range).ConfigureAwait(true);
        // A server that ignores Range sends the whole file (200): cut it here.
        return (range is not null && !partial ? Slice(bytes, range) : bytes, mediaType, size);
    }

    private static byte[] Slice(byte[] bytes, ByteRange? range)
    {
        if (range is not { } r) { return bytes; }
        var offset = (int)Math.Min(r.Offset, bytes.Length);
        var length = r.Length is { } l ? (int)Math.Min(l, bytes.Length - offset) : bytes.Length - offset;
        return bytes.AsSpan(offset, length).ToArray();
    }

    public Item ToItem(JsonElement file)
    {
        var type = file.TryGetProperty("mimeType", out var mime) ? mime.GetString() : null;
        var kind = type == FolderType ? ItemKind.Folder : type == ShortcutType ? ItemKind.Link : ItemKind.File;
        long? size = file.TryGetProperty("size", out var sizeElement) && long.TryParse(sizeElement.GetString(), NumberStyles.None, CultureInfo.InvariantCulture, out var parsed) ? parsed : null;
        DateTimeOffset? modified = file.TryGetProperty("modifiedTime", out var time)
            && DateTimeOffset.TryParse(time.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var when) ? when : null;
        ItemId? target = kind == ItemKind.Link && file.TryGetProperty("shortcutDetails", out var details) && details.TryGetProperty("targetId", out var targetId)
            ? new ItemId(targetId.GetString()!) : null;
        return new Item(new ItemId(file.GetProperty("id").GetString()!), file.TryGetProperty("name", out var name) ? name.GetString() ?? "" : "", kind,
            kind == ItemKind.File ? size : null, modified, Flags(file), file.TryGetProperty("md5Checksum", out var md5) ? md5.GetString() : null, target);
    }

    // Item permissions are intersected with the actual grant, never inferred from deployment options.
    public ItemFlags Flags(JsonElement file)
    {
        var flags = ItemFlags.Read;
        var folder = file.TryGetProperty("mimeType", out var type) && type.GetString() == FolderType;
        if (file.TryGetProperty("capabilities", out var capabilities))
        {
            if (capabilities.TryGetProperty("canTrash", out var trash) && trash.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Trash; }
            if (capabilities.TryGetProperty("canDelete", out var delete) && delete.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Delete; }
            if (!folder && capabilities.TryGetProperty("canModifyContent", out var edit) && edit.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Write; }
            if (capabilities.TryGetProperty("canRename", out var rename) && rename.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Rename; }
            if (capabilities.TryGetProperty("canMoveItemWithinDrive", out var move) && move.ValueKind == JsonValueKind.True
                || capabilities.TryGetProperty("canMoveItemOutOfDrive", out var moveOut) && moveOut.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Move; }
            if (capabilities.TryGetProperty("canCopy", out var copy) && copy.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Copy; }
            if (folder && capabilities.TryGetProperty("canListChildren", out var list) && list.ValueKind == JsonValueKind.True) { flags |= ItemFlags.Copy; }
            if (capabilities.TryGetProperty("canAddChildren", out var add) && add.ValueKind == JsonValueKind.True) { flags |= ItemFlags.CreateFolder | ItemFlags.Write; }
        }
        return flags & Offered;
    }

    private static string Escape(string value) => value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("'", "\\'", StringComparison.Ordinal);

    private async Task<JsonDocument> StorageJsonAsync(string operation, string path, ItemId? item, CancellationToken ct) =>
        await StorageAsync(operation, path, item, ct, async response => await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct).ConfigureAwait(true), cancellationToken: ct).ConfigureAwait(true)).ConfigureAwait(true);

    // One storage@1 request: failures become typed storage errors (DriveErrors), and a refused token marks the connection expired.
    private async Task<T> StorageAsync<T>(string operation, string path, ItemId? item, CancellationToken ct, Func<HttpResponseMessage, Task<T>> read, ByteRange? range = null)
    {
        using var response = await OpenStorageAsync(operation, path, item, range, ct).ConfigureAwait(true);
        return await read(response).ConfigureAwait(true);
    }

    public async Task<HttpResponseMessage> OpenStorageAsync(string operation, string path, ItemId? item, ByteRange? range, CancellationToken ct)
    {
        using var trace = enterTrace();
        return await useCredential(async (credential, token) =>
        {
            var response = await sendRequest(new Uri(options().Endpoint, path), operation, credential.Value, token, Range(range), null, null).ConfigureAwait(true);
            if (response.IsSuccessStatusCode) { return response; }
            using (response)
            {
                if (response.StatusCode == HttpStatusCode.Unauthorized) { await markExpired("The Google Drive access token was refused. Reconnect Google Drive.").ConfigureAwait(true); }
                throw DriveErrors.Map(response.StatusCode, DriveErrors.ReasonOf(await response.Content.ReadAsStringAsync(token).ConfigureAwait(true)), item);
            }
        }, ct).ConfigureAwait(true);
    }

    private static RangeHeaderValue? Range(ByteRange? range)
        => range is { } r ? new RangeHeaderValue(r.Offset, r.Length is { } length ? r.Offset + Math.Max(0, length - 1) : null) : null;

    // The response body as a stream that disposes its response.
    private sealed class ResponseStream(HttpResponseMessage response, Stream inner) : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override int Read(byte[] buffer, int offset, int count) => inner.Read(buffer, offset, count);
        public override int Read(Span<byte> buffer) => inner.Read(buffer);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => inner.ReadAsync(buffer, cancellationToken);
        public override Task<int> ReadAsync(byte[] buffer, int offset, int count, CancellationToken cancellationToken) => inner.ReadAsync(buffer, offset, count, cancellationToken);
        public override void Flush() { }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        protected override void Dispose(bool disposing)
        {
            if (disposing) { inner.Dispose(); response.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
