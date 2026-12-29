using System.Net.Http.Headers;
using System.Text;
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
    private readonly TimeProvider _time = timeProvider ?? TimeProvider.System;
    private readonly GoogleDriveOptions _options = options.Value;

    public async Task<IReadOnlyList<Item>> ListRootsAsync(CancellationToken ct = default)
    {
        var uri = new Uri(_options.ApiBaseUri, "files/root?fields=id,name,mimeType,modifiedTime");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return [ParseItem(doc.RootElement, defaultKind: ItemKind.Folder)];
    }

    public async Task<Page<Item>> ListChildrenAsync(ItemId folder, ListQuery query, CancellationToken ct = default)
    {
        var pageSize = query.PageSize > 0 ? query.PageSize : _options.DefaultPageSize;
        var q = Uri.EscapeDataString($"'{folder.Value}' in parents and trashed = false");
        var cursorPart = string.IsNullOrEmpty(query.Cursor) ? string.Empty : $"&pageToken={Uri.EscapeDataString(query.Cursor)}";
        var uri = new Uri(_options.ApiBaseUri, $"files?q={q}&pageSize={pageSize}&fields=nextPageToken,files(id,name,mimeType,size,modifiedTime){cursorPart}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParsePage(doc.RootElement);
    }

    public async Task<Item> StatAsync(ItemId id, CancellationToken ct = default)
    {
        var uri = new Uri(_options.ApiBaseUri, $"files/{Uri.EscapeDataString(id.Value)}?fields=id,name,mimeType,size,modifiedTime");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParseItem(doc.RootElement);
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
        var uri = new Uri(_options.ApiBaseUri, $"files?q={q}&pageSize={pageSize}&fields=nextPageToken,files(id,name,mimeType,size,modifiedTime){cursorPart}");
        using var response = await httpClient.GetAsync(uri, ct);
        response.EnsureSuccessStatusCode();
        using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);
        return ParsePage(doc.RootElement);
    }

    public async Task<IReadOnlyList<Item>> GetAncestorsAsync(ItemId id, CancellationToken ct = default)
    {
        var item = await StatAsync(id, ct);
        return [item];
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

    private static Page<Item> ParsePage(JsonElement root)
    {
        var items = new List<Item>();
        if (root.TryGetProperty("files", out var files) && files.ValueKind == JsonValueKind.Array)
        {
            foreach (var element in files.EnumerateArray())
            {
                items.Add(ParseItem(element));
            }
        }

        var nextCursor = root.TryGetProperty("nextPageToken", out var token) && token.ValueKind == JsonValueKind.String
            ? token.GetString()
            : null;
        return new Page<Item>(items, nextCursor);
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
