using DigitalBrain.Capabilities.Storage;

namespace IntoChat.OS.Modules.Infrastructure.Cloud.Vfs;

public sealed record VfsChunkRef(
    string ChunkSha256,
    long Offset,
    int Length,
    string? CipherCid = null);

public sealed record VfsEntryManifest(
    string VirtualPath,
    ItemKind Kind,
    long SizeBytes,
    string ContentSha256,
    VfsChunkRef[] Chunks,
    DateTimeOffset ModifiedAtUtc);

public sealed record VfsCatalogManifest(
    string BrainId,
    long Sequence,
    DateTimeOffset UpdatedAtUtc,
    VfsEntryManifest[] Entries);

public interface ICloudVfsBackend
{
    string BackendId { get; }

    string Kind { get; }

    bool IsConnected { get; }

    Task PutChunkAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default);

    async Task<string?> PutChunkWithCidAsync(string chunkSha256, ReadOnlyMemory<byte> bytes, CancellationToken ct = default)
    {
        await PutChunkAsync(chunkSha256, bytes, ct).ConfigureAwait(false);
        return null;
    }

    Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range = null, CancellationToken ct = default);

    Task<byte[]?> GetChunkAsync(string chunkSha256, ByteRange? range, string? cipherCid, CancellationToken ct = default)
        => GetChunkAsync(chunkSha256, range, ct);

    Task<VfsCatalogManifest?> StatManifestAsync(string brainId, CancellationToken ct = default);

    Task PushManifestAsync(VfsCatalogManifest manifest, CancellationToken ct = default);

    Task<IReadOnlyList<VfsEntryManifest>> ListRemoteEntriesAsync(string brainId, string? virtualFolderPrefix = null, CancellationToken ct = default);
}
