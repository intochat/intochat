using System.Security.Cryptography;
using System.Text.Json;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Operations;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.LocalDisk;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

internal sealed class LocalConfinedVfsBackend : ICloudVfsBackend
{
    public const string DefaultBackendId = "local-confined";
    public const string BackendKind = "local-workspace";
    public const string CasFolderName = ".intochat-cas";

    private readonly string _workspaceRoot;
    private readonly string _casRoot;
    private readonly ConfinedDiskStorage _storage;

    public LocalConfinedVfsBackend(
        string workspaceRoot,
        long maxStorageBytes,
        IOperations? operations = null,
        ConfinedDiskCoordinator? coordinator = null,
        ILogger? logger = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(workspaceRoot);
        _workspaceRoot = PathConfinement.Normalize(workspaceRoot);
        Directory.CreateDirectory(_workspaceRoot);
        _casRoot = Path.Combine(Path.GetDirectoryName(_workspaceRoot) ?? _workspaceRoot, "vfs-cas");
        Directory.CreateDirectory(_casRoot);
        _storage = new ConfinedDiskStorage(
            [new LocalRoot(LocalCloudNeuron.RootId, _workspaceRoot)],
            operations,
            volumes: null,
            coordinator,
            ConfinedDiskShape.Workspace(maxStorageBytes, WorkspaceNames.IsHiddenOrSecretSegment),
            logger);
    }

    public string BackendId => DefaultBackendId;

    public string Kind => BackendKind;

    public bool IsConnected => Directory.Exists(_workspaceRoot);

    public ConfinedDiskStorage Storage => _storage;

    public string WorkspaceRoot => _workspaceRoot;

    public async Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        ValidateHex64(chunkSha256);
        var actual = Convert.ToHexStringLower(SHA256.HashData(bytes.Span));
        if (!string.Equals(actual, chunkSha256, StringComparison.OrdinalIgnoreCase))
        {
            throw new CryptographicException($"Local CAS chunk SHA-256 mismatch (expected {chunkSha256}, got {actual}).");
        }

        var path = ResolveChunkPath(chunkSha256);
        if (File.Exists(path))
        {
            return;
        }

        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        await File.WriteAllBytesAsync(tmp, bytes.ToArray(), ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default)
    {
        ValidateHex64(chunkSha256);
        var path = ResolveChunkPath(chunkSha256);
        if (!File.Exists(path))
        {
            return null;
        }

        var full = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return SliceRange(full, range);
    }

    public async Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default)
    {
        var path = PathConfinement.ResolveUnder(_casRoot, "manifest.json", refuseLinks: true);
        if (!File.Exists(path))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(path, ct).ConfigureAwait(false);
        return JsonSerializer.Deserialize(bytes, VfsCatalogJsonContext.Default.VfsCatalogManifest);
    }

    public async Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        var path = PathConfinement.ResolveUnder(_casRoot, "manifest.json", refuseLinks: true);
        var tmp = path + ".tmp";
        var bytes = JsonSerializer.SerializeToUtf8Bytes(manifest, VfsCatalogJsonContext.Default.VfsCatalogManifest);
        await File.WriteAllBytesAsync(tmp, bytes, ct).ConfigureAwait(false);
        File.Move(tmp, path, overwrite: true);
    }

    public async Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default)
    {
        var manifest = await StatManifestAsync(brainId, ct).ConfigureAwait(false);
        if (manifest is null)
        {
            return [];
        }

        if (string.IsNullOrWhiteSpace(virtualFolderPrefix))
        {
            return manifest.Entries;
        }

        var prefix = VfsManifestCatalog.NormalizeVirtualPath(virtualFolderPrefix).TrimEnd('/') + "/";
        return [.. manifest.Entries.Where(e => e.VirtualPath.StartsWith(prefix, StringComparison.Ordinal))];
    }

    public string ResolvePhysicalPath(string virtualPath)
    {
        var norm = VfsManifestCatalog.NormalizeVirtualPath(virtualPath).TrimStart('/');
        if (norm.Length == 0)
        {
            return _workspaceRoot;
        }

        return SafeRelativePath.Parse(norm).ResolveUnder(_workspaceRoot);
    }

    public void EvictPhysicalFileOnly(string virtualPath)
    {
        var full = ResolvePhysicalPath(virtualPath);
        if (File.Exists(full))
        {
            File.Delete(full);
        }
    }

    public async Task HydratePhysicalFileAsync(string virtualPath, ReadOnlyMemory<byte> content, CancellationToken ct = default)
    {
        var full = ResolvePhysicalPath(virtualPath);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        var stage = full + "." + Guid.NewGuid().ToString("N")[..8] + ConfinedDiskStorage.PartialSuffix;
        await File.WriteAllBytesAsync(stage, content.ToArray(), ct).ConfigureAwait(false);
        File.Move(stage, full, overwrite: true);
    }

    internal static byte[] SliceRange(byte[] bytes, ByteRange? range)
    {
        if (range is null)
        {
            return bytes;
        }

        var offset = (int)Math.Clamp(range.Value.Offset, 0, bytes.Length);
        var len = range.Value.Length is { } wanted
            ? (int)Math.Clamp(wanted, 0, bytes.Length - offset)
            : bytes.Length - offset;
        return bytes.AsSpan(offset, len).ToArray();
    }

    private string ResolveChunkPath(string sha256)
        => PathConfinement.ResolveUnder(_casRoot, $"chunks/{sha256[..2]}/{sha256}.bin", refuseLinks: true);

    private static void ValidateHex64(string hex)
    {
        if (string.IsNullOrWhiteSpace(hex) || hex.Length != 64 || !hex.All(Uri.IsHexDigit))
        {
            throw new ArgumentException("Chunk SHA-256 must be 64 hex characters.", nameof(hex));
        }
    }
}
