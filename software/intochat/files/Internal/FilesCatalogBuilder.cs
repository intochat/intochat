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
    [property: Id(16)] bool IsAppTile);

internal static class FilesCatalogBuilder
{
    public const int MaxVisibleEntries = 18;

    public static async Task<(FilesEntryRecord[] Entries, string[] LeasedFolders)> HydrateAsync(
        BrainId brain,
        IStorageMounts? mounts,
        ILocalDiskStorage? localDisk,
        CancellationToken ct)
    {
        var entries = new List<FilesEntryRecord>();
        var leasedFolders = new List<string>();
        var seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        var mountList = new List<StorageMount>();
        if (mounts is not null)
        {
            try
            {
                mountList.AddRange(await mounts.ListAsync(brain, ct));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        if (localDisk is not null && !mountList.Any(static m => m.SourceKind == StorageSourceKind.LocalPc || string.Equals(m.Label, "local", StringComparison.OrdinalIgnoreCase)))
        {
            mountList.Insert(0, new StorageMount($"{brain.Value}/local/default", "local", localDisk, StorageSourceKind.LocalPc));
        }

        foreach (var mount in mountList)
        {
            var mountId = ResolveMountId(mount);
            try
            {
                var roots = await mount.Storage.Roots(ct);
                foreach (var root in roots)
                {
                    if (root.Kind == ItemKind.Folder)
                    {
                        if (mountId == "local" && !string.IsNullOrWhiteSpace(root.Name))
                        {
                            leasedFolders.Add(root.Name);
                        }

                        var page = await mount.Storage.List(root.Id, new ListQuery(PageSize: 32), ct);
                        foreach (var item in page.Items)
                        {
                            if (item.Kind == ItemKind.File)
                            {
                                TryAddFileEntry(entries, seenIds, mountId, root.Name, item);
                            }
                            else if (item.Kind == ItemKind.Folder)
                            {
                                var subPage = await mount.Storage.List(item.Id, new ListQuery(PageSize: 16), ct);
                                foreach (var sub in subPage.Items.Where(static x => x.Kind == ItemKind.File))
                                {
                                    TryAddFileEntry(entries, seenIds, mountId, item.Name, sub);
                                }
                            }
                        }
                    }
                    else if (root.Kind == ItemKind.File)
                    {
                        TryAddFileEntry(entries, seenIds, mountId, string.Empty, root);
                    }
                }

                if (roots.Count == 0)
                {
                    var flatPage = await mount.Storage.List(new ItemId(string.Empty), new ListQuery(PageSize: 32), ct);
                    foreach (var item in flatPage.Items.Where(static x => x.Kind == ItemKind.File))
                    {
                        var folderHint = Path.GetDirectoryName(item.Id.Value)?.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
                        TryAddFileEntry(entries, seenIds, mountId, folderHint, item);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        return ([.. entries], leasedFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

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
            filtered = filtered.Where(e => MatchesTypeFilter(e, typeFilter));
        }

        if (extensionFilter is { Count: > 0 })
        {
            filtered = filtered.Where(e => extensionFilter.Any(ext => e.Name.EndsWith(ext, StringComparison.OrdinalIgnoreCase)));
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
            var content = await storage.Read(itemId, null, ct);
            if (content.Bytes.Length > 0)
            {
                IntoChatTelemetry.StorageIoBytes.Add(content.Bytes.Length, new KeyValuePair<string, object?>("source", mountId));
            }

            return Convert.ToHexString(SHA256.HashData(content.Bytes.Span)).ToLowerInvariant();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            return null;
        }
    }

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

    private static void TryAddFileEntry(
        List<FilesEntryRecord> entries,
        HashSet<string> seenIds,
        string mountId,
        string folderName,
        Item item)
    {
        var id = $"{mountId}:{item.Id.Value}";
        if (!seenIds.Add(id)) { return; }

        var assoc = FileAssociationCatalog.Resolve(item.Name);
        var shaHex = item.Hash ?? string.Empty;
        var size = item.Size ?? 0L;
        var shortSha = shaHex.Length >= 10 ? $"{shaHex[..4]}...{shaHex[^4..]}" : (string.IsNullOrEmpty(shaHex) ? "Inspect to compute" : shaHex);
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
            IsAppTile: assoc.IconAsset.StartsWith("assets/icons/apps/", StringComparison.Ordinal)));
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

    private static string ResolveMountId(StorageMount mount)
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
