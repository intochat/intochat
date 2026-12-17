using System.Security.Cryptography;
using System.Text.Json.Serialization;
using DigitalBrain.Capabilities.Storage;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, WriteIndented = false)]
[JsonSerializable(typeof(VfsChunkRef))]
[JsonSerializable(typeof(VfsEntryManifest))]
[JsonSerializable(typeof(VfsCatalogManifest))]
internal sealed partial class VfsCatalogJsonContext : JsonSerializerContext;

public sealed class VfsManifestCatalog
{
    public const int DefaultChunkSizeBytes = 256 * 1024;
    public static readonly string[] CanonicalRoots = ["/work", "/media", "/creations", "/shared"];

    private readonly Lock _gate = new();
    private readonly Dictionary<string, VfsEntryManifest> _entries = new(StringComparer.Ordinal);
    private readonly Dictionary<string, long> _lastAccessTicks = new(StringComparer.Ordinal);
    private readonly HashSet<string> _evictedLocalPaths = new(StringComparer.Ordinal);
    private long _accessClock;
    private long _sequence;

    public VfsManifestCatalog()
    {
        var now = DateTimeOffset.UtcNow;
        foreach (var root in CanonicalRoots)
        {
            _entries[root] = new VfsEntryManifest(root, ItemKind.Folder, 0, string.Empty, [], now);
        }
    }

    public int Count { get { lock (_gate) { return _entries.Count; } } }
    public long Sequence { get { lock (_gate) { return _sequence; } } }

    public static string NormalizeVirtualPath(string rawPath)
    {
        var trimmed = (rawPath ?? string.Empty).Trim().Replace('\\', '/').Trim('/');
        if (trimmed.Length == 0) { return "/"; }
        if (!SafeRelativePath.TryParse(trimmed, out var safe)) { throw new Denied(null); }
        foreach (var seg in safe.Value.Split('/', StringSplitOptions.RemoveEmptyEntries))
        {
            if (WorkspaceNames.IsHiddenOrSecretSegment(seg)) { throw new Denied(null); }
        }

        return "/" + safe.Value;
    }

    public static (string ContentSha256, VfsChunkRef[] Chunks, IReadOnlyList<(string Sha256, byte[] Data)> Slices) IndexContent(
        ReadOnlySpan<byte> content,
        int chunkSizeBytes = DefaultChunkSizeBytes)
    {
        ArgumentOutOfRangeException.ThrowIfLessThanOrEqual(chunkSizeBytes, 0);
        var fullSha = Convert.ToHexStringLower(SHA256.HashData(content));
        if (content.IsEmpty) { return (fullSha, [], []); }

        var refs = new List<VfsChunkRef>((content.Length / chunkSizeBytes) + 1);
        var slices = new List<(string, byte[])>((content.Length / chunkSizeBytes) + 1);
        for (var offset = 0; offset < content.Length;)
        {
            var len = Math.Min(chunkSizeBytes, content.Length - offset);
            var slice = content.Slice(offset, len).ToArray();
            var chunkSha = Convert.ToHexStringLower(SHA256.HashData(slice));
            refs.Add(new VfsChunkRef(chunkSha, offset, len));
            slices.Add((chunkSha, slice));
            offset += len;
        }

        return (fullSha, [.. refs], slices);
    }

    public VfsEntryManifest UpsertFile(string virtualPath, long sizeBytes, string contentSha256, VfsChunkRef[] chunks, DateTimeOffset modifiedAtUtc)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        EnsureParentFoldersLocked(normalized, modifiedAtUtc);
        var entry = new VfsEntryManifest(normalized, ItemKind.File, sizeBytes, contentSha256, chunks ?? [], modifiedAtUtc);
        lock (_gate)
        {
            _entries[normalized] = entry;
            _lastAccessTicks[normalized] = ++_accessClock;
            _evictedLocalPaths.Remove(normalized);
            _sequence++;
        }

        return entry;
    }

    public VfsEntryManifest CreateFolder(string virtualPath, DateTimeOffset modifiedAtUtc)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        EnsureParentFoldersLocked(normalized, modifiedAtUtc);
        var entry = new VfsEntryManifest(normalized, ItemKind.Folder, 0, string.Empty, [], modifiedAtUtc);
        lock (_gate) { _entries[normalized] = entry; _sequence++; }
        return entry;
    }

    public VfsEntryManifest? Get(string virtualPath, bool recordAccess = false)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        lock (_gate)
        {
            if (!_entries.TryGetValue(normalized, out var entry)) { return null; }
            if (recordAccess) { _lastAccessTicks[normalized] = ++_accessClock; }
            return entry;
        }
    }

    public VfsEntryManifest CopyZeroCopy(string sourceVirtualPath, string destVirtualPath, DateTimeOffset nowUtc)
    {
        var src = NormalizeVirtualPath(sourceVirtualPath);
        var dst = NormalizeVirtualPath(destVirtualPath);
        EnsureParentFoldersLocked(dst, nowUtc);
        lock (_gate)
        {
            if (!_entries.TryGetValue(src, out var existing)) { throw new NotFound(new ItemId(src)); }
            var copied = existing with { VirtualPath = dst, ModifiedAtUtc = nowUtc };
            _entries[dst] = copied;
            _lastAccessTicks[dst] = ++_accessClock;
            _sequence++;
            return copied;
        }
    }

    public VfsEntryManifest MoveZeroCopy(string sourceVirtualPath, string destVirtualPath, DateTimeOffset nowUtc)
    {
        var src = NormalizeVirtualPath(sourceVirtualPath);
        var dst = NormalizeVirtualPath(destVirtualPath);
        EnsureParentFoldersLocked(dst, nowUtc);
        lock (_gate)
        {
            if (!_entries.Remove(src, out var existing)) { throw new NotFound(new ItemId(src)); }
            _lastAccessTicks.Remove(src);
            var wasEvicted = _evictedLocalPaths.Remove(src);
            var moved = existing with { VirtualPath = dst, ModifiedAtUtc = nowUtc };
            _entries[dst] = moved;
            _lastAccessTicks[dst] = ++_accessClock;
            if (wasEvicted) { _evictedLocalPaths.Add(dst); }
            _sequence++;
            return moved;
        }
    }

    public bool Remove(string virtualPath)
    {
        var normalized = NormalizeVirtualPath(virtualPath);
        lock (_gate)
        {
            var removed = _entries.Remove(normalized);
            var prefix = normalized.TrimEnd('/') + "/";
            foreach (var child in _entries.Keys.Where(k => k.StartsWith(prefix, StringComparison.Ordinal)).ToArray())
            {
                _entries.Remove(child);
                _lastAccessTicks.Remove(child);
                _evictedLocalPaths.Remove(child);
                removed = true;
            }

            if (removed) { _lastAccessTicks.Remove(normalized); _evictedLocalPaths.Remove(normalized); _sequence++; }
            return removed;
        }
    }

    public IReadOnlyList<string> PlanCacheEviction(DeviceReplicaPolicy policy, long maxLocalCacheBytes)
    {
        lock (_gate)
        {
            if (policy == DeviceReplicaPolicy.FullReplica) { return []; }
            var residentFiles = _entries.Values
                .Where(e => e.Kind == ItemKind.File && !_evictedLocalPaths.Contains(e.VirtualPath))
                .OrderBy(e => _lastAccessTicks.GetValueOrDefault(e.VirtualPath, 0L))
                .ToList();

            if (policy == DeviceReplicaPolicy.OnDemandStream)
            {
                var all = residentFiles.Select(static f => f.VirtualPath).ToArray();
                foreach (var p in all) { _evictedLocalPaths.Add(p); }
                return all;
            }

            var limit = Math.Max(0, maxLocalCacheBytes);
            var totalResident = residentFiles.Sum(static f => f.SizeBytes);
            var evicted = new List<string>();
            foreach (var candidate in residentFiles)
            {
                if (totalResident <= limit) { break; }
                _evictedLocalPaths.Add(candidate.VirtualPath);
                evicted.Add(candidate.VirtualPath);
                totalResident -= candidate.SizeBytes;
            }

            return evicted;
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
        lock (_gate) { _evictedLocalPaths.Remove(normalized); _lastAccessTicks[normalized] = ++_accessClock; }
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
                if (markRemoteOnlyAsEvicted && entry.Kind == ItemKind.File && !hadLocal) { _evictedLocalPaths.Add(norm); }
            }

            _sequence = Math.Max(_sequence, manifest.Sequence);
        }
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
