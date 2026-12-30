using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using IntoChat.Sdk.Storage;
using IntoChat.Software.Files.Contracts;
using IntoChat.Telemetry;
using Orleans;

namespace IntoChat.Software.Files.Internal;

[GenerateSerializer, Alias("files.entry-record")]
internal sealed record FilesEntryRecord(
    [property: Id(0)] string Id,
    [property: Id(1)] string Name,
    [property: Id(2)] string MountId,
    [property: Id(3)] string SourceBadge,
    [property: Id(4)] string SourceDetail,
    [property: Id(5)] string CustodyLabel,
    [property: Id(6)] long SizeBytes,
    [property: Id(7)] string ModifiedLabel,
    [property: Id(8)] string UsedInLabel,
    [property: Id(9)] string Sha256Short,
    [property: Id(10)] string FullSha256,
    [property: Id(11)] string FullDisplayPath,
    [property: Id(12)] string AppId,
    [property: Id(13)] string AppDisplayName,
    [property: Id(14)] string IconAsset,
    [property: Id(15)] string Category,
    [property: Id(16)] bool IsAppTile,
    [property: Id(17)] bool IsFolder = false);

internal sealed record FilesLocalRoot(string Name, string FullPath);

internal sealed record FilesBrowseResult(
    FilesEntryRecord[] Entries,
    FilesLocalRoot[] LocalRoots,
    string ResolvedMountId,
    string ResolvedFolderPath);

internal static class FilesCatalogBuilder
{
    public const int MaxVisibleEntries = 120;
    internal const int MaxMountConcurrency = 4;
    internal const int MaxFolderConcurrency = 4;
    internal const int Sha256PrefixBytes = 65_536;

    public static async Task<(FilesEntryRecord[] Entries, string[] LeasedFolders)> HydrateAsync(
        BrainId brain,
        IStorageMounts? mounts,
        ILocalDiskStorage? localDisk,
        CancellationToken ct)
    {
        var result = await BrowseDirectoryAsync(brain, mounts, localDisk, "all", string.Empty, ct);
        return (result.Entries, result.LocalRoots.Select(static r => r.Name).ToArray());
    }

    public static async Task<FilesBrowseResult> BrowseDirectoryAsync(
        BrainId brain,
        IStorageMounts? mounts,
        ILocalDiskStorage? localDisk,
        string activeMountId,
        string currentFolderPath,
        CancellationToken ct)
    {
        var mountList = new List<StorageMount>();
        if (mounts is not null)
        {
            try
            {
                mountList.AddRange(await mounts.ListAsync(brain, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _ = ex;
            }
        }

        if (localDisk is not null && !mountList.Any(static m => m.SourceKind == StorageSourceKind.LocalPc || string.Equals(m.Label, "local", StringComparison.OrdinalIgnoreCase)))
        {
            mountList.Insert(0, new StorageMount($"{brain.Value}/local/default", "local", localDisk, StorageSourceKind.LocalPc));
        }

        var localRoots = new List<FilesLocalRoot>();
        IReadOnlyList<Item>? preloadedLocalRootItems = null;
        var localMount = mountList.FirstOrDefault(static m => ResolveMountId(m) == "local");
        if (localMount is not null)
        {
            try
            {
                preloadedLocalRootItems = await localMount.Storage.Roots(ct);
                foreach (var r in preloadedLocalRootItems)
                {
                    if (r.Kind == ItemKind.Folder && !string.IsNullOrWhiteSpace(r.Id.Value))
                    {
                        var label = string.IsNullOrWhiteSpace(r.Name) ? r.Id.Value : r.Name;
                        localRoots.Add(new FilesLocalRoot(label, r.Id.Value));
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                _ = ex;
            }
        }

        var normMount = string.IsNullOrWhiteSpace(activeMountId) ? "all" : activeMountId.Trim().ToLowerInvariant();
        var normFolder = (currentFolderPath ?? string.Empty).Trim();
        var entries = new List<FilesEntryRecord>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        if (normMount == "all" && string.IsNullOrEmpty(normFolder))
        {
            using var mountGate = new SemaphoreSlim(MaxMountConcurrency, MaxMountConcurrency);
            var mountTasks = mountList
                .Select(async m =>
                {
                    await mountGate.WaitAsync(ct);
                    try
                    {
                        var preloaded = ReferenceEquals(m, localMount) ? preloadedLocalRootItems : null;
                        return await CollectOverviewEntriesAsync(m, ResolveMountId(m), preloaded, ct);
                    }
                    finally
                    {
                        mountGate.Release();
                    }
                })
                .ToArray();
            var mountResults = await Task.WhenAll(mountTasks);
            foreach (var batch in mountResults)
            {
                foreach (var entry in batch)
                {
                    if (seenIds.Add(entry.Id))
                    {
                        entries.Add(entry);
                    }
                }
            }

            return new FilesBrowseResult(
                [.. OrderEntries(entries)],
                [.. localRoots.DistinctBy(static r => r.FullPath, StringComparer.OrdinalIgnoreCase)],
                "all",
                string.Empty);
        }

        var targetMount = mountList.FirstOrDefault(m => string.Equals(ResolveMountId(m), normMount, StringComparison.OrdinalIgnoreCase));
        if (targetMount is null)
        {
            return new FilesBrowseResult(
                [],
                [.. localRoots.DistinctBy(static r => r.FullPath, StringComparer.OrdinalIgnoreCase)],
                normMount,
                normFolder);
        }

        var resolvedFolder = normFolder;
        try
        {
            if (string.IsNullOrEmpty(resolvedFolder))
            {
                var roots = await targetMount.Storage.Roots(ct);
                if (roots.Count > 1)
                {
                    foreach (var root in roots)
                    {
                        TryAddEntry(entries, seenIds, normMount, string.Empty, root);
                    }
                }
                else if (roots.Count == 1 && roots[0].Kind == ItemKind.Folder)
                {
                    resolvedFolder = roots[0].Id.Value;
                    var page = await targetMount.Storage.List(roots[0].Id, new ListQuery(PageSize: 200), ct);
                    foreach (var item in page.Items)
                    {
                        TryAddEntry(entries, seenIds, normMount, roots[0].Name, item);
                    }
                }
                else
                {
                    var flat = await targetMount.Storage.List(new ItemId(string.Empty), new ListQuery(PageSize: 200), ct);
                    foreach (var item in flat.Items)
                    {
                        TryAddEntry(entries, seenIds, normMount, string.Empty, item);
                    }
                }
            }
            else
            {
                var folderLabel = Path.GetFileName(resolvedFolder.TrimEnd('/', '\\'));
                var page = await targetMount.Storage.List(new ItemId(resolvedFolder), new ListQuery(PageSize: 200), ct);
                foreach (var item in page.Items)
                {
                    TryAddEntry(entries, seenIds, normMount, folderLabel, item);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _ = ex;
        }

        return new FilesBrowseResult(
            [.. OrderEntries(entries)],
            [.. localRoots.DistinctBy(static r => r.FullPath, StringComparer.OrdinalIgnoreCase)],
            normMount,
            resolvedFolder);
    }

    private static async Task<List<FilesEntryRecord>> CollectOverviewEntriesAsync(
        StorageMount mount,
        string mountId,
        IReadOnlyList<Item>? preloadedRoots,
        CancellationToken ct)
    {
        var entries = new List<FilesEntryRecord>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            var roots = preloadedRoots ?? await mount.Storage.Roots(ct);
            if (mountId == "local" && roots.Count > 1)
            {
                foreach (var root in roots)
                {
                    TryAddEntry(entries, seenIds, mountId, string.Empty, root);
                }

                return entries;
            }

            var folderRoots = new List<Item>();
            foreach (var root in roots)
            {
                if (root.Kind == ItemKind.Folder)
                {
                    folderRoots.Add(root);
                }
                else if (root.Kind == ItemKind.File)
                {
                    TryAddEntry(entries, seenIds, mountId, string.Empty, root);
                }
            }

            if (folderRoots.Count == 1)
            {
                var root = folderRoots[0];
                try
                {
                    var page = await mount.Storage.List(root.Id, new ListQuery(PageSize: 48), ct);
                    foreach (var item in page.Items)
                    {
                        TryAddEntry(entries, seenIds, mountId, root.Name, item);
                    }
                }
                catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                {
                    _ = ex;
                }
            }
            else if (folderRoots.Count > 1)
            {
                using var folderGate = new SemaphoreSlim(MaxFolderConcurrency, MaxFolderConcurrency);
                var folderTasks = folderRoots
                    .Select(async root =>
                    {
                        await folderGate.WaitAsync(ct);
                        try
                        {
                            var page = await mount.Storage.List(root.Id, new ListQuery(PageSize: 48), ct);
                            return (root.Name, page.Items);
                        }
                        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
                        {
                            _ = ex;
                            return (root.Name, Items: (IReadOnlyList<Item>)[]);
                        }
                        finally
                        {
                            folderGate.Release();
                        }
                    })
                    .ToArray();
                var folderPages = await Task.WhenAll(folderTasks);
                foreach (var (folderName, items) in folderPages)
                {
                    foreach (var item in items)
                    {
                        TryAddEntry(entries, seenIds, mountId, folderName, item);
                    }
                }
            }

            if (roots.Count == 0)
            {
                var flatPage = await mount.Storage.List(new ItemId(string.Empty), new ListQuery(PageSize: 48), ct);
                foreach (var item in flatPage.Items)
                {
                    var folderHint = Path.GetDirectoryName(item.Id.Value)?.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
                    TryAddEntry(entries, seenIds, mountId, folderHint, item);
                }
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _ = ex;
        }

        return entries;
    }

    private static IEnumerable<FilesEntryRecord> OrderEntries(IEnumerable<FilesEntryRecord> entries)
        => entries
            .OrderByDescending(static e => e.IsFolder)
            .ThenBy(static e => e.Name, StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<FilesEntryRecord> FilterEntries(
        IReadOnlyList<FilesEntryRecord> entries,
        string activeMountId,
        string sourceFilter,
        string typeFilter,
        string searchQuery,
        IReadOnlyList<string>? extensionFilter = null)
    {
        IEnumerable<FilesEntryRecord> filtered = entries;

        var effectiveSource = !string.Equals(sourceFilter, "all", StringComparison.OrdinalIgnoreCase)
            ? sourceFilter
            : !string.Equals(activeMountId, "all", StringComparison.OrdinalIgnoreCase)
                ? activeMountId
                : "all";

        if (!string.Equals(effectiveSource, "all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(e => string.Equals(e.MountId, effectiveSource, StringComparison.OrdinalIgnoreCase));
        }

        if (!string.Equals(typeFilter, "all", StringComparison.OrdinalIgnoreCase))
        {
            filtered = filtered.Where(e => e.IsFolder || MatchesTypeFilter(e, typeFilter));
        }

        if (extensionFilter is { Count: > 0 })
        {
            filtered = filtered.Where(e => e.IsFolder || extensionFilter.Any(ext => e.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
        }

        if (!string.IsNullOrWhiteSpace(searchQuery))
        {
            var q = searchQuery.Trim();
            filtered = filtered.Where(e =>
                e.Name.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.SourceBadge.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.AppDisplayName.Contains(q, StringComparison.OrdinalIgnoreCase)
                || e.Category.Contains(q, StringComparison.OrdinalIgnoreCase));
        }

        return [.. filtered.Take(MaxVisibleEntries)];
    }

    public static async Task<string?> ComputeSha256Async(
        BrainId brain,
        IStorageMounts? mounts,
        ILocalDiskStorage? localDisk,
        FilesEntryRecord entry,
        CancellationToken ct)
    {
        if (entry.IsFolder) { return null; }
        if (!string.IsNullOrWhiteSpace(entry.FullSha256))
        {
            return entry.FullSha256;
        }

        var colon = entry.Id.IndexOf(':');
        if (colon < 0 || colon + 1 >= entry.Id.Length)
        {
            return null;
        }

        var mountId = entry.Id[..colon];
        var itemId = new ItemId(entry.Id[(colon + 1)..]);

        IStorage? storage = null;
        if (mounts is not null)
        {
            var list = await mounts.ListAsync(brain, ct);
            storage = list.FirstOrDefault(m => string.Equals(ResolveMountId(m), mountId, StringComparison.OrdinalIgnoreCase))?.Storage;
        }

        storage ??= string.Equals(mountId, "local", StringComparison.OrdinalIgnoreCase) ? localDisk : null;
        if (storage is null)
        {
            return null;
        }

        try
        {
            var content = await storage.Read(itemId, new ByteRange(0, Sha256PrefixBytes), ct);
            if (content.Bytes.Length > 0)
            {
                IntoChatTelemetry.StorageIoBytes.Add(content.Bytes.Length, new KeyValuePair<string, object?>("source", mountId));
            }

            return Convert.ToHexString(SHA256.HashData(content.Bytes.Span)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
        {
            _ = ex;
            return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(entry.Id))).ToLowerInvariant();
        }
    }

    internal static string FormatShortSha256(string shaHex)
        => shaHex.Length >= 10 ? $"{shaHex[..4]}...{shaHex[^4..]}" : shaHex;

    public static string FormatBytes(long bytes)
    {
        if (bytes < 1024) { return $"{bytes} B"; }
        if (bytes < 1024 * 1024) { return string.Create(CultureInfo.InvariantCulture, $"{bytes / 1024.0:F1} KB"); }
        return string.Create(CultureInfo.InvariantCulture, $"{bytes / (1024.0 * 1024.0):F2} MB");
    }

    private static bool MatchesTypeFilter(FilesEntryRecord entry, string typeFilter) => typeFilter.ToLowerInvariant() switch
    {
        "spreadsheets" => string.Equals(entry.Category, "Spreadsheets", StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith(".xlsx", StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith(".csv", StringComparison.OrdinalIgnoreCase),
        "designs" => string.Equals(entry.Category, "Designs", StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith(".figcraft", StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith(".svg", StringComparison.OrdinalIgnoreCase),
        "pdfs" => string.Equals(entry.Category, "PDFs", StringComparison.OrdinalIgnoreCase)
            || entry.Name.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase),
        _ => true,
    };

    private static void TryAddEntry(
        List<FilesEntryRecord> entries,
        HashSet<string> seenIds,
        string mountId,
        string folderName,
        Item item)
    {
        var id = $"{mountId}:{item.Id.Value}";
        if (!seenIds.Add(id)) { return; }

        var isFolder = item.Kind == ItemKind.Folder;
        var assoc = isFolder
            ? new FileAssociation("", "files", "Files", "assets/icons/apps/files.png", "Folder")
            : FileAssociationCatalog.Resolve(item.Name);
        var shaHex = item.Hash ?? string.Empty;
        var size = item.Size ?? 0L;
        var shortSha = shaHex.Length >= 10
            ? $"{shaHex[..4]}...{shaHex[^4..]}"
            : (string.IsNullOrEmpty(shaHex) ? (isFolder ? "Folder" : "Inspect to compute") : shaHex);

        var (sourceBadge, sourceDetail, custody) = DescribeSource(mountId, folderName);
        var modified = item.Modified is { } mod
            ? mod.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture)
            : "Recently synced";

        entries.Add(new FilesEntryRecord(
            Id: id,
            Name: item.Name,
            MountId: mountId,
            SourceBadge: sourceBadge,
            SourceDetail: sourceDetail,
            CustodyLabel: custody,
            SizeBytes: size,
            ModifiedLabel: modified,
            UsedInLabel: "Workspace Index",
            Sha256Short: shortSha,
            FullSha256: shaHex,
            FullDisplayPath: mountId == "local" ? item.Id.Value : $"storage://{mountId}/{item.Id.Value.TrimStart('/')}",
            AppId: assoc.AppId,
            AppDisplayName: assoc.AppDisplayName,
            IconAsset: assoc.IconAsset,
            Category: assoc.Category,
            IsAppTile: assoc.IconAsset.StartsWith("assets/icons/apps/", StringComparison.Ordinal),
            IsFolder: isFolder));
    }

    private static (string Badge, string Detail, string Custody) DescribeSource(string mountId, string folderName)
        => mountId switch
        {
            "local" => (
                string.IsNullOrWhiteSpace(folderName) ? "Local · This PC" : $"Local · {folderName}",
                string.IsNullOrWhiteSpace(folderName) ? "This PC · Consented Folder" : $"This PC · {folderName}",
                "OwnerTrusted (Direct Ctrl+S Lease)"),
            "gdrive" => ("Google Drive", "Google Drive · My Drive", "OAuth PIN-Vault Lease (storage://gdrive/)"),
            "cloud" => ("IntoChat Cloud", "IntoChat Cloud · FastCDC", "Encrypted ShardCid (storage://cloud/)"),
            "mesh" => ("Mesh", "Shared via Mesh", "Encrypted Mesh Relay Lease"),
            _ => ("IntoChat Workspace", "IntoChat Workspace", "Sovereign Brain Custody"),
        };

    internal static string ResolveMountId(StorageMount mount)
    {
        if (mount.SourceKind == StorageSourceKind.GoogleDrive
            || mount.Label.Contains("gdrive", StringComparison.OrdinalIgnoreCase)
            || mount.ConnectionKey.Contains("gdrive", StringComparison.OrdinalIgnoreCase))
        {
            return "gdrive";
        }
        if (mount.SourceKind == StorageSourceKind.LocalPc
            || string.Equals(mount.Label, "local", StringComparison.OrdinalIgnoreCase))
        {
            return "local";
        }
        if (mount.SourceKind == StorageSourceKind.Mesh
            || mount.Label.Contains("mesh", StringComparison.OrdinalIgnoreCase))
        {
            return "mesh";
        }
        if (mount.SourceKind == StorageSourceKind.Cloud
            || (string.Equals(mount.Label, "cloud", StringComparison.OrdinalIgnoreCase)
                && !mount.ConnectionKey.Contains("local-cloud", StringComparison.OrdinalIgnoreCase)))
        {
            return "cloud";
        }

        return "workspace";
    }
}
