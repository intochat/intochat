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

    private static readonly FilesEntryRecord[] StarterShowcase =
    [
        CreateShowcaseEntry(
            id: "local:downloads/Book1.xlsx",
            name: "Book1.xlsx",
            mountId: "local",
            sourceBadge: "Local · Downloads",
            sourceDetail: "This PC · Downloads",
            custodyLabel: "OwnerTrusted (Direct Ctrl+S)",
            sizeBytes: 43_827,
            modifiedLabel: "Today, 14:22",
            usedInLabel: "2 Chats · Q4 Forecast Space",
            fullPath: @"C:\Users\Owner\Downloads\Book1.xlsx",
            shaSeed: "book1-xlsx-showcase-v16"),
        CreateShowcaseEntry(
            id: "local:design/IntoChat OS UI Kit.figcraft",
            name: "IntoChat OS UI Kit.figcraft",
            mountId: "local",
            sourceBadge: "Local · Design",
            sourceDetail: @"Local · E:\design",
            custodyLabel: "OwnerTrusted (Direct Ctrl+S)",
            sizeBytes: 2_243_952,
            modifiedLabel: "Today, 11:08",
            usedInLabel: "1 Chat · Design System",
            fullPath: @"E:\design\IntoChat OS UI Kit.figcraft",
            shaSeed: "figcraft-ui-kit-v16"),
        CreateShowcaseEntry(
            id: "gdrive:Q4_Targets_2026.pdf",
            name: "Q4_Targets_2026.pdf",
            mountId: "gdrive",
            sourceBadge: "Google Drive",
            sourceDetail: "Google Drive · My Drive",
            custodyLabel: "OAuth PIN-Vault Lease",
            sizeBytes: 626_688,
            modifiedLabel: "Yesterday, 18:40",
            usedInLabel: "Q4 Planning Thread",
            fullPath: "storage://gdrive/Q4_Targets_2026.pdf",
            shaSeed: "q4-targets-2026-pdf-v16"),
        CreateShowcaseEntry(
            id: "mesh:Investor_Deck.deckcraft",
            name: "Investor_Deck.deckcraft",
            mountId: "mesh",
            sourceBadge: "Mesh · Ingrid",
            sourceDetail: "Shared via Mesh · Ingrid",
            custodyLabel: "Encrypted Mesh Relay Lease",
            sizeBytes: 5_033_164,
            modifiedLabel: "Yesterday, 09:15",
            usedInLabel: "Board Review Space",
            fullPath: "storage://mesh/ingrid/Investor_Deck.deckcraft",
            shaSeed: "investor-deck-v16"),
    ];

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
                                await TryAddFileEntryAsync(entries, seenIds, mount, mountId, root.Name, item, ct);
                            }
                            else if (item.Kind == ItemKind.Folder)
                            {
                                var subPage = await mount.Storage.List(item.Id, new ListQuery(PageSize: 16), ct);
                                foreach (var sub in subPage.Items.Where(static x => x.Kind == ItemKind.File))
                                {
                                    await TryAddFileEntryAsync(entries, seenIds, mount, mountId, item.Name, sub, ct);
                                }
                            }
                        }
                    }
                    else if (root.Kind == ItemKind.File)
                    {
                        await TryAddFileEntryAsync(entries, seenIds, mount, mountId, string.Empty, root, ct);
                    }
                }

                if (roots.Count == 0)
                {
                    var flatPage = await mount.Storage.List(new ItemId(string.Empty), new ListQuery(PageSize: 32), ct);
                    foreach (var item in flatPage.Items.Where(static x => x.Kind == ItemKind.File))
                    {
                        var folderHint = Path.GetDirectoryName(item.Id.Value)?.Replace('\\', '/').Split('/', StringSplitOptions.RemoveEmptyEntries).LastOrDefault() ?? string.Empty;
                        await TryAddFileEntryAsync(entries, seenIds, mount, mountId, folderHint, item, ct);
                    }
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        if (entries.Count == 0)
        {
            return (StarterShowcase, ["Downloads"]);
        }

        return ([.. entries], leasedFolders.Distinct(StringComparer.OrdinalIgnoreCase).ToArray());
    }

    public static IReadOnlyList<FilesEntryRecord> FilterEntries(
        IReadOnlyList<FilesEntryRecord> entries,
        string activeMountId,
        string sourceFilter,
        string typeFilter,
        string searchQuery)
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

    private static async Task TryAddFileEntryAsync(
        List<FilesEntryRecord> entries,
        HashSet<string> seenIds,
        StorageMount mount,
        string mountId,
        string folderName,
        Item item,
        CancellationToken ct)
    {
        var id = $"{mountId}:{item.Id.Value}";
        if (!seenIds.Add(id)) { return; }

        var assoc = FileAssociationCatalog.Resolve(item.Name);
        var shaHex = item.Hash;
        var size = item.Size ?? 0L;

        if (string.IsNullOrWhiteSpace(shaHex))
        {
            try
            {
                var content = await mount.Storage.Read(item.Id, new ByteRange(0, 65_536), ct);
                shaHex = Convert.ToHexString(SHA256.HashData(content.Bytes.Span)).ToLowerInvariant();
                if (size == 0) { size = content.TotalLength ?? content.Bytes.Length; }
                if (content.Bytes.Length > 0)
                {
                    IntoChatTelemetry.StorageIoBytes.Add(content.Bytes.Length, new KeyValuePair<string, object?>("source", mountId));
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                shaHex = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id))).ToLowerInvariant();
            }
        }

        var shortSha = shaHex.Length >= 10 ? $"{shaHex[..4]}...{shaHex[^4..]}" : shaHex;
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

    private static FilesEntryRecord CreateShowcaseEntry(
        string id,
        string name,
        string mountId,
        string sourceBadge,
        string sourceDetail,
        string custodyLabel,
        long sizeBytes,
        string modifiedLabel,
        string usedInLabel,
        string fullPath,
        string shaSeed)
    {
        var assoc = FileAssociationCatalog.Resolve(name);
        var fullSha = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(shaSeed))).ToLowerInvariant();
        var shortSha = $"{fullSha[..4]}...{fullSha[^4..]}";
        return new FilesEntryRecord(
            Id: id,
            Name: name,
            MountId: mountId,
            SourceBadge: sourceBadge,
            SourceDetail: sourceDetail,
            CustodyLabel: custodyLabel,
            SizeBytes: sizeBytes,
            ModifiedLabel: modifiedLabel,
            UsedInLabel: usedInLabel,
            Sha256Short: shortSha,
            FullSha256: fullSha,
            FullDisplayPath: fullPath,
            AppId: assoc.AppId,
            AppDisplayName: assoc.AppDisplayName,
            IconAsset: assoc.IconAsset,
            Category: assoc.Category,
            IsAppTile: assoc.IconAsset.StartsWith("assets/icons/apps/", StringComparison.Ordinal));
    }
}
