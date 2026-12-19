using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Storage;

namespace IntoChat.OS.Modules.Apps;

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
            summaries.Add(await DescribeStorageAsync(connection, ct).ConfigureAwait(false));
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
                var rootEntries = roots.Select(item => ToEntry(brain, connKey, item, [])).ToArray();
                return new FolderListing(connKey, null, [], rootEntries, null, null, null).ToDto();
            }

            return await BrowseFolderAsync(brain, connKey, storage, folderId, cursor, clampedPageSize, ct).ConfigureAwait(false);
        }
        catch (StorageException error)
        {
            return new FolderListing(connKey, string.IsNullOrWhiteSpace(folderId) ? null : new ItemId(folderId.Trim()), [], [], null, null, error.Code).ToDto();
        }
    }

    public Task<SearchResultsDto> SearchAsync(
        BrainId brain, string query, string? connection = null, string? withinFolderId = null, bool everywhere = false, CancellationToken ct = default)
        => FilesPreviewAndSearch.SearchAsync(broker, brain, _searchTimeout, query, connection, withinFolderId, everywhere, ct);

    public async Task<FilePreviewDto> PreviewAsync(BrainId brain, string connection, string itemId, CancellationToken ct = default)
    {
        var itemRef = StorageItemRef.Parse(connection, itemId);
        var storage = await ResolveStorageAsync(brain, itemRef.Connection, ct).ConfigureAwait(false);
        return await FilesPreviewAndSearch.PreviewAsync(brain, storage, itemRef, ct).ConfigureAwait(false);
    }

    internal static FileEntry ToEntry(BrainId brain, StorageConnectionKey connection, Item item, IReadOnlyList<Item> ancestors)
    {
        var contentUrl = item.Kind == ItemKind.File ? StorageContentEndpoints.ContentPath(brain.Value, connection.Value, item.Id.Value) : null;
        var neuronUri = FilesContentClassification.NeuronUriOf(brain, connection.Value, item, ancestors);
        var displayPath = BrainWorkspaceFiles.DisplayPathOf(connection.Value, item, ancestors);
        return new FileEntry(new StorageItemRef(connection, item.Id), item.Name, item.Kind, item.Size, item.Modified, item.Flags, contentUrl, neuronUri, displayPath);
    }

    internal static string UploadTicketBasePath(BrainId brain, string connection, ItemId folderId)
        => "/brains/" + Uri.EscapeDataString(brain.Value)
            + "/storage/" + StorageContentEndpoints.Segment(connection)
            + "/items/" + StorageContentEndpoints.Escape(folderId.Value)
            + "/upload-ticket";

    private static async Task<StorageSummaryDto> DescribeStorageAsync(CapabilityConnection<IStorage> connection, CancellationToken ct)
    {
        try
        {
            var descriptor = await connection.Capability.Describe(ct).ConfigureAwait(false);
            var quota = descriptor.Quota;
            long? usedBytes = quota?.State is QuotaState.Known or QuotaState.Unlimited ? quota.Used : null;
            long? totalBytes = quota?.State == QuotaState.Known ? quota.Total : null;
            return new StorageSummaryDto(connection.ConnectionKey, FilesContentClassification.FormatStorageLabel(connection.Label, descriptor.Kind),
                descriptor.Kind, FilesContentClassification.FormatFlags(descriptor.Flags), usedBytes, totalBytes, null);
        }
        catch (StorageException error)
        {
            return new StorageSummaryDto(connection.ConnectionKey, FilesContentClassification.FormatStorageLabel(connection.Label, "storage"),
                "storage", [], null, null, error.Code);
        }
    }

    private async Task<DirectoryPageDto> BrowseFolderAsync(
        BrainId brain, StorageConnectionKey connKey, IStorage storage, string folderId, string? cursor, int pageSize, CancellationToken ct)
    {
        var targetId = new ItemId(folderId.Trim());
        var current = await storage.Stat(targetId, ct).ConfigureAwait(false);
        if (current is { Kind: ItemKind.Link, Target: { } linkTarget })
        {
            current = await storage.Stat(linkTarget, ct).ConfigureAwait(false);
            targetId = current.Id;
        }
        if (current.Kind != ItemKind.Folder) { throw new Unsupported(targetId); }

        var ancestors = await storage.Ancestors(targetId, ct).ConfigureAwait(false);
        var chain = ancestors.Concat([current]).ToArray();
        var page = await storage.List(targetId, new ListQuery(cursor, pageSize), ct).ConfigureAwait(false);
        var breadcrumbs = chain.Select(folder => new BreadcrumbDto(connKey.Value, folder.Id.Value, folder.Name)).ToArray();
        var entries = page.Items.Select(item => ToEntry(brain, connKey, item, chain)).ToArray();
        var uploadTicketBaseUrl = current.Flags.HasFlag(ItemFlags.Write) ? UploadTicketBasePath(brain, connKey.Value, targetId) : null;
        return new FolderListing(connKey, targetId, breadcrumbs, entries, page.NextCursor, uploadTicketBaseUrl, null).ToDto();
    }

    private async Task<IStorage> ResolveStorageAsync(BrainId brain, StorageConnectionKey connection, CancellationToken ct)
        => (await broker.ResolveAll<IStorage>(brain, ct).ConfigureAwait(false))
            .FirstOrDefault(item => string.Equals(item.ConnectionKey, connection.Value, StringComparison.Ordinal))?.Capability
            ?? throw new Unavailable(null);
}
