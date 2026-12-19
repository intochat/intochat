using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Storage;

namespace IntoChat.OS.Modules.Apps;

internal static class FilesPreviewAndSearch
{
    public static async Task<SearchResultsDto> SearchAsync(
        ICapabilityBroker broker,
        BrainId brain,
        TimeSpan searchTimeout,
        string query,
        string? connection,
        string? withinFolderId,
        bool everywhere,
        CancellationToken ct)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var needle = query.Trim();
        var allConnections = await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false);
        var targets = allConnections
            .Where(item => everywhere || string.IsNullOrWhiteSpace(connection) || string.Equals(item.ConnectionKey, connection.Trim(), StringComparison.Ordinal))
            .ToArray();
        ItemId? within = !everywhere && !string.IsNullOrWhiteSpace(withinFolderId) ? new ItemId(withinFolderId.Trim()) : null;
        var groups = await Task.WhenAll(targets.Select(c => SearchOneAsync(brain, c, needle, within, searchTimeout, ct))).ConfigureAwait(false);
        return new SearchResultsDto(needle, groups);
    }

    public static async Task<FilePreviewDto> PreviewAsync(BrainId brain, IStorage storage, StorageItemRef itemRef, CancellationToken ct)
    {
        var item = await storage.Stat(itemRef.ItemId, ct).ConfigureAwait(false);
        if (item is { Kind: ItemKind.Link, Target: { } linkTarget }) { item = await storage.Stat(linkTarget, ct).ConfigureAwait(false); }
        if (item.Kind == ItemKind.Folder)
        {
            return new FilePreviewDto(itemRef.Connection.Value, item.Id.Value, item.Name, "folder", null, false, null, null);
        }

        var contentUrl = StorageContentEndpoints.ContentPath(brain.Value, itemRef.Connection.Value, item.Id.Value);
        if (TryBuildMediaPreview(itemRef.Connection.Value, item, contentUrl) is { } media) { return media; }
        if (!FilesContentClassification.IsText(item.Name))
        {
            return new FilePreviewDto(itemRef.Connection.Value, item.Id.Value, item.Name, "binary", null, false, contentUrl, "No preview for this file type. Use Download to open it.");
        }

        return await BuildTextPreviewAsync(storage, itemRef.Connection.Value, item, contentUrl, ct).ConfigureAwait(false);
    }

    private static FilePreviewDto? TryBuildMediaPreview(string connection, Item item, string contentUrl)
    {
        if (FilesContentClassification.IsImage(item.Name))
        {
            var tooLarge = item.Size is > FilesContentClassification.MaxImagePreviewBytes;
            return new FilePreviewDto(connection, item.Id.Value, item.Name, "image", null, false, tooLarge ? null : contentUrl,
                tooLarge ? "This file is too large to preview. Use Download to open it." : null);
        }
        if (FilesContentClassification.IsAudio(item.Name)) { return new FilePreviewDto(connection, item.Id.Value, item.Name, "audio", null, false, contentUrl, null); }
        if (FilesContentClassification.IsVideo(item.Name)) { return new FilePreviewDto(connection, item.Id.Value, item.Name, "video", null, false, contentUrl, null); }
        if (FilesContentClassification.IsPdf(item.Name)) { return new FilePreviewDto(connection, item.Id.Value, item.Name, "pdf", null, false, contentUrl, null); }
        return null;
    }

    private static async Task<FilePreviewDto> BuildTextPreviewAsync(
        IStorage storage, string connection, Item item, string contentUrl, CancellationToken ct)
    {
        var content = await storage.Read(item.Id, new ByteRange(0, FilesContentClassification.MaxPreviewBytes), ct).ConfigureAwait(false);
        if (content.Bytes.Span.Contains((byte)0))
        {
            return new FilePreviewDto(connection, item.Id.Value, item.Name, "binary", null, false, contentUrl, "No preview for this file type. Use Download to open it.");
        }

        var text = Encoding.UTF8.GetString(content.Bytes.Span);
        var truncated = content.TotalLength > content.Bytes.Length;
        var ancestors = await storage.Ancestors(item.Id, ct).ConfigureAwait(false);
        var parentWritable = ancestors.LastOrDefault()?.Flags.HasFlag(ItemFlags.Write) == true;
        var editable = parentWritable && !truncated && text.Length <= FilesContentClassification.MaxEditableTextChars;
        var kind = FilesContentClassification.IsMarkdown(item.Name) ? "markdown" : FilesContentClassification.IsCode(item.Name) ? "code" : "text";
        return new FilePreviewDto(connection, item.Id.Value, item.Name, kind, text, editable, contentUrl, truncated ? "Preview shows the first 256 KB." : null);
    }

    private static async Task<SearchGroupDto> SearchOneAsync(
        BrainId brain, CapabilityConnection<IStorage> connection, string needle, ItemId? within, TimeSpan searchTimeout, CancellationToken ct)
    {
        var label = FilesContentClassification.FormatStorageLabel(connection.Label, "storage");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(searchTimeout);
        try
        {
            var page = await connection.Capability.Search(new SearchQuery(needle, Within: within, PageSize: FilesQueryService.DefaultPageSize), timeout.Token).ConfigureAwait(false);
            var connKey = StorageConnectionKey.Parse(connection.ConnectionKey);
            var items = new DirectoryEntryDto[page.Items.Count];
            for (var i = 0; i < page.Items.Count; i++)
            {
                items[i] = FilesQueryService.ToEntry(brain, connKey, page.Items[i], await TryAncestorsAsync(connection.Capability, page.Items[i].Id, timeout.Token).ConfigureAwait(false)).ToDto();
            }
            return new SearchGroupDto(connection.ConnectionKey, label, items, false, page.NextCursor is not null, page.NextCursor);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new SearchGroupDto(connection.ConnectionKey, label, [], true, false, null);
        }
        catch (StorageException)
        {
            return new SearchGroupDto(connection.ConnectionKey, label, [], true, false, null);
        }
    }

    private static async Task<IReadOnlyList<Item>> TryAncestorsAsync(IStorage storage, ItemId itemId, CancellationToken ct)
    {
        try { return await storage.Ancestors(itemId, ct).ConfigureAwait(false); }
        catch (StorageException) { return []; }
    }
}
