using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed partial class VfsManifestCatalog
{
    public IReadOnlyList<string> PlanCacheEviction(DeviceReplicaPolicy policy, long maxLocalCacheBytes)
    {
        lock (_gate)
        {
            if (policy == DeviceReplicaPolicy.FullReplica) { return []; }
            var residentFiles = _entries.Values
                .Where(e => e.Kind == ItemKind.File && !_evictedLocalPaths.Contains(e.VirtualPath))
                .OrderBy(e => _lastAccessTicks.GetValueOrDefault(e.VirtualPath, 0L))
                .ToList();
            return policy == DeviceReplicaPolicy.OnDemandStream
                ? EvictAllResidentFilesLocked(residentFiles)
                : EvictLruOverLimitLocked(residentFiles, maxLocalCacheBytes);
        }
    }

    public bool IsLocallyEvicted(string virtualPath)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        lock (_gate) { return _evictedLocalPaths.Contains(normalized); }
    }

    public void MarkHydrated(string virtualPath)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        lock (_gate) { _ = _evictedLocalPaths.Remove(normalized); _lastAccessTicks[normalized] = ++_accessClock; }
    }

    public VfsCatalogManifest ExportSnapshot(string brainId, DateTimeOffset nowUtc)
    {
        lock (_gate) { return new VfsCatalogManifest(brainId, _sequence, nowUtc, [.. _entries.Values.OrderBy(static e => e.VirtualPath, StringComparer.Ordinal)]); }
    }

    public void ImportSnapshot(VfsCatalogManifest manifest, bool markRemoteOnlyAsEvicted = false)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        lock (_gate)
        {
            foreach (var entry in manifest.Entries ?? [])
            {
                var norm = NormalizeVirtualPath(entry.VirtualPath);
                var hadLocal = _entries.ContainsKey(norm) && !_evictedLocalPaths.Contains(norm);
                _entries[norm] = entry with { VirtualPath = norm };
                if (markRemoteOnlyAsEvicted && entry.Kind == ItemKind.File && !hadLocal) { _ = _evictedLocalPaths.Add(norm); }
            }
            _sequence = Math.Max(_sequence, manifest.Sequence);
        }
    }

    private string[] EvictAllResidentFilesLocked(List<VfsEntryManifest> residentFiles)
    {
        var all = residentFiles.Select(static f => f.VirtualPath).ToArray();
        foreach (var p in all) { _ = _evictedLocalPaths.Add(p); }
        return all;
    }

    private List<string> EvictLruOverLimitLocked(List<VfsEntryManifest> residentFiles, long maxLocalCacheBytes)
    {
        var limit = Math.Max(0, maxLocalCacheBytes);
        var totalResident = residentFiles.Sum(static f => f.SizeBytes);
        var evicted = new List<string>();
        foreach (var candidate in residentFiles)
        {
            if (totalResident <= limit) { break; }
            _ = _evictedLocalPaths.Add(candidate.VirtualPath);
            evicted.Add(candidate.VirtualPath);
            totalResident -= candidate.SizeBytes;
        }
        return evicted;
    }

    private void EnsureParentFoldersLocked(string normalizedPath, DateTimeOffset nowUtc)
    {
        var parts = normalizedPath.Split('/', StringSplitOptions.RemoveEmptyEntries);
        lock (_gate)
        {
            var cur = string.Empty;
            for (var i = 0; i < parts.Length - 1; i++)
            {
                cur += "/" + parts[i];
                if (!_entries.ContainsKey(cur)) { _entries[cur] = new VfsEntryManifest(cur, ItemKind.Folder, 0, string.Empty, [], nowUtc); }
            }
        }
    }
}
