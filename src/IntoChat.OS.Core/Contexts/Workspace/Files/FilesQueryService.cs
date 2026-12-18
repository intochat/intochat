using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Storage;

namespace IntoChat.OS.Modules.Apps;

// Stateless CQRS read service over ICapabilityBroker -> IStorage. Never mutates grain state or builds UI nodes.
internal sealed class FilesQueryService(ICapabilityBroker broker, TimeSpan? searchTimeout = null)
{
    public const int DefaultPageSize = 100;
    public const int MaxPageSize = 500;
    private readonly TimeSpan _searchTimeout = searchTimeout ?? TimeSpan.FromSeconds(5);

    public async Task<StorageSummaryDto[]> ListStoragesAsync(BrainId brain, CancellationToken ct = default)
    {
        var connections = await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false);
        var summaries = new List<StorageSummaryDto>(connections.Count);
        foreach (var connection in connections)
        {
            try
            {
                var descriptor = await connection.Capability.Describe(ct).ConfigureAwait(false);
                var quota = descriptor.Quota;
                long? usedBytes = quota?.State is QuotaState.Known or QuotaState.Unlimited ? quota.Used : null;
                long? totalBytes = quota?.State == QuotaState.Known ? quota.Total : null;
                summaries.Add(new StorageSummaryDto(
                    Connection: connection.ConnectionKey,
                    Label: FilesContentClassification.FormatStorageLabel(connection.Label, descriptor.Kind),
                    Kind: descriptor.Kind,
                    Flags: FilesContentClassification.FormatFlags(descriptor.Flags),
                    UsedBytes: usedBytes,
                    TotalBytes: totalBytes,
                    Error: null));
            }
            catch (StorageException error)
            {
                summaries.Add(new StorageSummaryDto(
                    Connection: connection.ConnectionKey,
                    Label: FilesContentClassification.FormatStorageLabel(connection.Label, "storage"),
                    Kind: "storage",
                    Flags: [],
                    UsedBytes: null,
                    TotalBytes: null,
                    Error: error.Code));
            }
        }

        return [.. summaries];
    }

    public async Task<DirectoryPageDto> BrowseAsync(
        BrainId brain,
        string connection,
        string? folderId = null,
        string? cursor = null,
        int pageSize = DefaultPageSize,
        CancellationToken ct = default)
    {
        var connKey = StorageConnectionKey.Parse(connection);
        var clampedPageSize = Math.Clamp(pageSize <= 0 ? DefaultPageSize : pageSize, 1, MaxPageSize);

        try
        {
            var storage = await ResolveStorageAsync(brain, connKey, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(folderId))
            {
                var roots = await storage.Roots(ct).ConfigureAwait(false);
                var rootEntries = roots
                    .Select(item => ToEntry(brain, connKey, item, ancestors: []))
                    .ToArray();
                return new FolderListing(
                    Connection: connKey,
                    FolderId: null,
                    Breadcrumbs: [],
                    Items: rootEntries,
                    NextCursor: null,
                    UploadTicketBaseUrl: null,
                    Error: null).ToDto();
            }

            var targetId = new ItemId(folderId.Trim());
            var current = await storage.Stat(targetId, ct).ConfigureAwait(false);
            if (current is { Kind: ItemKind.Link, Target: { } linkTarget })
            {
                current = await storage.Stat(linkTarget, ct).ConfigureAwait(false);
                targetId = current.Id;
            }

            if (current.Kind != ItemKind.Folder)
            {
                throw new Unsupported(targetId);
            }

            var ancestors = await storage.Ancestors(targetId, ct).ConfigureAwait(false);
            var chain = ancestors.Concat([current]).ToArray();
            var page = await storage.List(targetId, new ListQuery(cursor, clampedPageSize), ct).ConfigureAwait(false);

            var breadcrumbs = chain
                .Select(folder => new BreadcrumbDto(connKey.Value, folder.Id.Value, folder.Name))
                .ToArray();

            var entries = page.Items
                .Select(item => ToEntry(brain, connKey, item, chain))
                .ToArray();

            var uploadTicketBaseUrl = current.Flags.HasFlag(ItemFlags.Write)
                ? UploadTicketBasePath(brain, connKey.Value, targetId)
                : null;

            return new FolderListing(
                Connection: connKey,
                FolderId: targetId,
                Breadcrumbs: breadcrumbs,
                Items: entries,
                NextCursor: page.NextCursor,
                UploadTicketBaseUrl: uploadTicketBaseUrl,
                Error: null).ToDto();
        }
        catch (StorageException error)
        {
            return new FolderListing(
                Connection: connKey,
                FolderId: string.IsNullOrWhiteSpace(folderId) ? null : new ItemId(folderId.Trim()),
                Breadcrumbs: [],
                Items: [],
                NextCursor: null,
                UploadTicketBaseUrl: null,
                Error: error.Code).ToDto();
        }
    }

    public async Task<SearchResultsDto> SearchAsync(
        BrainId brain,
        string query,
        string? connection = null,
        string? withinFolderId = null,
        bool everywhere = false,
        CancellationToken ct = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(query);
        var needle = query.Trim();

        var allConnections = await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false);
        var targets = allConnections
            .Where(item => everywhere || string.IsNullOrWhiteSpace(connection) || string.Equals(item.ConnectionKey, connection.Trim(), StringComparison.Ordinal))
            .ToArray();

        ItemId? within = !everywhere && !string.IsNullOrWhiteSpace(withinFolderId)
            ? new ItemId(withinFolderId.Trim())
            : null;

        var groups = await Task.WhenAll(targets.Select(c => SearchOneAsync(brain, c, needle, within, ct))).ConfigureAwait(false);
        return new SearchResultsDto(needle, groups);
    }

    public async Task<FilePreviewDto> PreviewAsync(
        BrainId brain,
        string connection,
        string itemId,
        CancellationToken ct = default)
    {
        var itemRef = StorageItemRef.Parse(connection, itemId);
        var storage = await ResolveStorageAsync(brain, itemRef.Connection, ct).ConfigureAwait(false);
        var item = await storage.Stat(itemRef.ItemId, ct).ConfigureAwait(false);
        if (item is { Kind: ItemKind.Link, Target: { } linkTarget })
        {
            item = await storage.Stat(linkTarget, ct).ConfigureAwait(false);
        }

        if (item.Kind == ItemKind.Folder)
        {
            return new FilePreviewDto(
                Connection: itemRef.Connection.Value,
                ItemId: item.Id.Value,
                Name: item.Name,
                Kind: "folder",
                TextContent: null,
                Editable: false,
                ContentUrl: null,
                Note: null);
        }

        var contentUrl = StorageContentEndpoints.ContentPath(brain.Value, itemRef.Connection.Value, item.Id.Value);

        if (FilesContentClassification.IsImage(item.Name))
        {
            var tooLarge = item.Size is > FilesContentClassification.MaxImagePreviewBytes;
            return new FilePreviewDto(
                Connection: itemRef.Connection.Value,
                ItemId: item.Id.Value,
                Name: item.Name,
                Kind: "image",
                TextContent: null,
                Editable: false,
                ContentUrl: tooLarge ? null : contentUrl,
                Note: tooLarge ? "This file is too large to preview. Use Download to open it." : null);
        }

        if (FilesContentClassification.IsAudio(item.Name))
        {
            return new FilePreviewDto(itemRef.Connection.Value, item.Id.Value, item.Name, "audio", null, false, contentUrl, null);
        }

        if (FilesContentClassification.IsVideo(item.Name))
        {
            return new FilePreviewDto(itemRef.Connection.Value, item.Id.Value, item.Name, "video", null, false, contentUrl, null);
        }

        if (FilesContentClassification.IsPdf(item.Name))
        {
            return new FilePreviewDto(itemRef.Connection.Value, item.Id.Value, item.Name, "pdf", null, false, contentUrl, null);
        }

        if (!FilesContentClassification.IsText(item.Name))
        {
            return new FilePreviewDto(
                itemRef.Connection.Value,
                item.Id.Value,
                item.Name,
                "binary",
                TextContent: null,
                Editable: false,
                ContentUrl: contentUrl,
                Note: "No preview for this file type. Use Download to open it.");
        }

        var content = await storage.Read(item.Id, new ByteRange(0, FilesContentClassification.MaxPreviewBytes), ct).ConfigureAwait(false);
        if (content.Bytes.Span.Contains((byte)0))
        {
            return new FilePreviewDto(
                itemRef.Connection.Value,
                item.Id.Value,
                item.Name,
                "binary",
                TextContent: null,
                Editable: false,
                ContentUrl: contentUrl,
                Note: "No preview for this file type. Use Download to open it.");
        }

        var text = Encoding.UTF8.GetString(content.Bytes.Span);
        var truncated = content.TotalLength > content.Bytes.Length;
        var ancestors = await storage.Ancestors(item.Id, ct).ConfigureAwait(false);
        var parentWritable = ancestors.LastOrDefault()?.Flags.HasFlag(ItemFlags.Write) == true;
        var editable = parentWritable && !truncated && text.Length <= FilesContentClassification.MaxEditableTextChars;
        var kind = FilesContentClassification.IsMarkdown(item.Name)
            ? "markdown"
            : FilesContentClassification.IsCode(item.Name)
                ? "code"
                : "text";

        return new FilePreviewDto(
            Connection: itemRef.Connection.Value,
            ItemId: item.Id.Value,
            Name: item.Name,
            Kind: kind,
            TextContent: text,
            Editable: editable,
            ContentUrl: contentUrl,
            Note: truncated ? "Preview shows the first 256 KB." : null);
    }

    private async Task<SearchGroupDto> SearchOneAsync(
        BrainId brain,
        CapabilityConnection<IStorage> connection,
        string needle,
        ItemId? within,
        CancellationToken ct)
    {
        var label = FilesContentClassification.FormatStorageLabel(connection.Label, "storage");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(_searchTimeout);
        try
        {
            var page = await connection.Capability.Search(new SearchQuery(needle, Within: within, PageSize: DefaultPageSize), timeout.Token).ConfigureAwait(false);
            var connKey = StorageConnectionKey.Parse(connection.ConnectionKey);
            var items = new DirectoryEntryDto[page.Items.Count];
            for (var i = 0; i < page.Items.Count; i++)
            {
                var item = page.Items[i];
                IReadOnlyList<Item> ancestors = [];
                try
                {
                    ancestors = await connection.Capability.Ancestors(item.Id, timeout.Token).ConfigureAwait(false);
                }
                catch (StorageException)
                {
                    // Fall back to empty ancestors if the provider cannot resolve them for a search hit.
                }

                items[i] = ToEntry(brain, connKey, item, ancestors).ToDto();
            }

            return new SearchGroupDto(
                Connection: connection.ConnectionKey,
                Label: label,
                Items: items,
                Failed: false,
                Bounded: page.NextCursor is not null,
                Cursor: page.NextCursor);
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        {
            return new SearchGroupDto(connection.ConnectionKey, label, [], Failed: true, Bounded: false, Cursor: null);
        }
        catch (StorageException)
        {
            return new SearchGroupDto(connection.ConnectionKey, label, [], Failed: true, Bounded: false, Cursor: null);
        }
    }

    private static FileEntry ToEntry(BrainId brain, StorageConnectionKey connection, Item item, IReadOnlyList<Item> ancestors)
    {
        var contentUrl = item.Kind == ItemKind.File
            ? StorageContentEndpoints.ContentPath(brain.Value, connection.Value, item.Id.Value)
            : null;
        var neuronUri = FilesContentClassification.NeuronUriOf(brain, connection.Value, item, ancestors);
        var displayPath = BrainWorkspaceFiles.DisplayPathOf(connection.Value, item, ancestors);
        return new FileEntry(
            Ref: new StorageItemRef(connection, item.Id),
            Name: item.Name,
            Kind: item.Kind,
            SizeBytes: item.Size,
            ModifiedAt: item.Modified,
            Flags: item.Flags,
            ContentUrl: contentUrl,
            NeuronUri: neuronUri,
            DisplayPath: displayPath);
    }

    private async Task<IStorage> ResolveStorageAsync(BrainId brain, StorageConnectionKey connection, CancellationToken ct)
        => (await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false))
            .FirstOrDefault(item => string.Equals(item.ConnectionKey, connection.Value, StringComparison.Ordinal))?.Capability
            ?? throw new Unavailable(null);

    internal static string UploadTicketBasePath(BrainId brain, string connection, ItemId folderId)
        => "/brains/" + Uri.EscapeDataString(brain.Value)
            + "/storage/" + StorageContentEndpoints.Segment(connection)
            + "/items/" + StorageContentEndpoints.Escape(folderId.Value)
            + "/upload-ticket";
}
