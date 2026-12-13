using System.Text.Json;
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Brains;
using DigitalBrain.Capabilities.Storage.Confinement;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Primitives;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Configuration;

namespace IntoChat.OS.Modules.AI.Attachments;

internal sealed record StoredAttachmentMetadata(
    string Id,
    string OwnerBrain,
    string? ConversationId,
    string Kind,
    string FileName,
    string MediaType,
    long SizeBytes,
    string Sha256,
    int? DurationMs,
    string? Transcript,
    DateTimeOffset CreatedAt);

internal sealed record StoredAttachment(StoredAttachmentMetadata Metadata, byte[] Bytes);

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web)]
[JsonSerializable(typeof(StoredAttachmentMetadata))]
[JsonSerializable(typeof(AttachmentRef))]
internal sealed partial class AttachmentJsonContext : JsonSerializerContext;

// Per-brain filesystem attachment store with strict canonical-path containment and ACL ownership checks.
internal sealed class FileAttachmentStore
{
    private readonly string _rootDir;
    private readonly TimeProvider _clock;
    private readonly DigitalBrain.State.IBrainCasStore? _cas;
    private readonly bool _inMemoryOnly;
    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, StoredAttachmentMetadata> _memoryMeta = new(StringComparer.Ordinal);

    public FileAttachmentStore(
        IConfiguration? configuration = null,
        TimeProvider? clock = null,
        DigitalBrain.State.IBrainCasStore? cas = null)
        : this(
            ResolveRootDirectory(configuration),
            clock,
            cas,
            inMemoryOnly: IntoChat.OS.Host.Strategies.SovereignHome.IsAmnesicToken(configuration?[IntoChatOSNames.HomeKey]))
    {
    }

    internal FileAttachmentStore(
        string rootDir,
        TimeProvider? clock = null,
        DigitalBrain.State.IBrainCasStore? cas = null,
        bool inMemoryOnly = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDir);
        _rootDir = Path.GetFullPath(rootDir);
        _clock = clock ?? TimeProvider.System;
        _cas = cas;
        _inMemoryOnly = inMemoryOnly;
    }

    public async Task<AttachmentRef> SaveAsync(
        BrainId ownerBrain,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        byte[] bytes,
        string? redactedTranscript,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(validated);
        ArgumentNullException.ThrowIfNull(bytes);
        if (!BrainScope.IsValidId(ownerBrain.Value))
        {
            throw new UnauthorizedAccessException("Valid brain scope is required to store an attachment.");
        }

        var id = Guid.NewGuid().ToString("N");
        if (_cas is not null)
        {
            var casSha = await _cas.PutContentAsync(ownerBrain, bytes, ct).ConfigureAwait(false);
            validated = validated with { Sha256 = casSha };
            if (_inMemoryOnly)
            {
                return WriteMemoryMetadata(ownerBrain, id, conversationId, validated, redactedTranscript);
            }
        }

        if (_inMemoryOnly)
        {
            return WriteMemoryMetadata(ownerBrain, id, conversationId, validated, redactedTranscript, bytes);
        }

        var brainDir = ResolveBrainDirectory(ownerBrain);
        Directory.CreateDirectory(brainDir);

        var (blobPath, metaPath) = ResolveItemPaths(brainDir, id);
        if (_cas is null)
        {
            await File.WriteAllBytesAsync(blobPath, bytes, ct).ConfigureAwait(false);
        }

        return await WriteMetadataAsync(ownerBrain, id, metaPath, conversationId, validated, redactedTranscript, ct).ConfigureAwait(false);
    }

    private async Task<AttachmentRef> WriteMetadataAsync(
        BrainId ownerBrain,
        string id,
        string metaPath,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        string? redactedTranscript,
        CancellationToken ct)
    {
        var metadata = new StoredAttachmentMetadata(
            id,
            ownerBrain.Value,
            conversationId?.Value,
            validated.Kind,
            validated.FileName,
            validated.MediaType,
            validated.SizeBytes,
            validated.Sha256,
            validated.DurationMs,
            redactedTranscript,
            _clock.GetUtcNow());

        var metaBytes = JsonSerializer.SerializeToUtf8Bytes(metadata, AttachmentJsonContext.Default.StoredAttachmentMetadata);
        await File.WriteAllBytesAsync(metaPath, metaBytes, ct).ConfigureAwait(false);

        return new AttachmentRef(
            Id: id,
            Kind: metadata.Kind,
            FileName: metadata.FileName,
            MediaType: metadata.MediaType,
            SizeBytes: metadata.SizeBytes,
            Url: $"/ai/attachments/{id}",
            DurationMs: metadata.DurationMs,
            Transcript: metadata.Transcript,
            Sha256: metadata.Sha256);
    }

    private readonly System.Collections.Concurrent.ConcurrentDictionary<string, byte[]> _fallbackMemoryBlobs = new(StringComparer.Ordinal);

    private AttachmentRef WriteMemoryMetadata(
        BrainId ownerBrain,
        string id,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        string? redactedTranscript,
        byte[]? rawBytes = null)
    {
        var metadata = new StoredAttachmentMetadata(
            id,
            ownerBrain.Value,
            conversationId?.Value,
            validated.Kind,
            validated.FileName,
            validated.MediaType,
            validated.SizeBytes,
            validated.Sha256,
            validated.DurationMs,
            redactedTranscript,
            _clock.GetUtcNow());
        _memoryMeta[$"{ownerBrain.Value}:{id}"] = metadata;
        if (rawBytes is not null)
        {
            _fallbackMemoryBlobs[$"{ownerBrain.Value}:{id}"] = rawBytes;
        }

        return new AttachmentRef(
            Id: id,
            Kind: metadata.Kind,
            FileName: metadata.FileName,
            MediaType: metadata.MediaType,
            SizeBytes: metadata.SizeBytes,
            Url: $"/ai/attachments/{id}",
            DurationMs: metadata.DurationMs,
            Transcript: metadata.Transcript,
            Sha256: metadata.Sha256);
    }

    public async Task<StoredAttachment?> TryReadAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        var metadata = await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false);
        if (metadata is null)
        {
            return null;
        }

        if (_cas is not null && !string.IsNullOrWhiteSpace(metadata.Sha256))
        {
            var unsealed = await _cas.GetContentAsync(callerBrain, metadata.Sha256, ct).ConfigureAwait(false);
            if (unsealed is not null)
            {
                return new StoredAttachment(metadata, unsealed);
            }
        }

        if (_inMemoryOnly)
        {
            return _fallbackMemoryBlobs.TryGetValue($"{callerBrain.Value}:{id}", out var memBytes)
                ? new StoredAttachment(metadata, memBytes)
                : null;
        }

        var brainDir = ResolveBrainDirectory(callerBrain);
        var (blobPath, _) = ResolveItemPaths(brainDir, id);
        if (!File.Exists(blobPath))
        {
            return null;
        }

        var bytes = await File.ReadAllBytesAsync(blobPath, ct).ConfigureAwait(false);
        return new StoredAttachment(metadata, bytes);
    }

    public async Task<bool> OwnsAsync(BrainId callerBrain, string id, CancellationToken ct)
        => await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false) is not null;

    internal async Task<StoredAttachmentMetadata?> TryReadMetadataAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        if (!BrainScope.IsValidId(callerBrain.Value) || !AttachmentValidator.IsValidAttachmentId(id))
        {
            return null;
        }

        if (_inMemoryOnly)
        {
            return _memoryMeta.TryGetValue($"{callerBrain.Value}:{id}", out var memMeta) ? memMeta : null;
        }

        var brainDir = ResolveBrainDirectory(callerBrain);
        var (_, metaPath) = ResolveItemPaths(brainDir, id);
        if (!File.Exists(metaPath))
        {
            return null;
        }

        var metaBytes = await File.ReadAllBytesAsync(metaPath, ct).ConfigureAwait(false);
        var metadata = JsonSerializer.Deserialize(metaBytes, AttachmentJsonContext.Default.StoredAttachmentMetadata);
        if (metadata is null || !string.Equals(metadata.OwnerBrain, callerBrain.Value, StringComparison.Ordinal))
        {
            return null;
        }

        return metadata;
    }

    public async Task<string?> TryResolveBlobPathAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        if (await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false) is null)
        {
            return null;
        }

        var brainDir = ResolveBrainDirectory(callerBrain);
        var (blobPath, _) = ResolveItemPaths(brainDir, id);
        return File.Exists(blobPath) ? blobPath : null;
    }

    // ---- Chunked (Cloudflare-safe) uploads staged on disk; never buffered whole in memory. ----

    internal sealed record ChunkedUploadSession(string FileName, string MediaType, long TotalBytes, string? ConversationId, string OwnerBrain);

    public async Task<string> BeginChunkedAsync(BrainId ownerBrain, ChunkedUploadSession session, CancellationToken ct)
    {
        var uploadId = Guid.NewGuid().ToString("N");
        var (partPath, sessionPath) = ResolveStagingPaths(ownerBrain, uploadId);
        Directory.CreateDirectory(Path.GetDirectoryName(partPath)!);
        await File.WriteAllBytesAsync(partPath, [], ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(session, AiModulePascalJsonContext.Default.ChunkedUploadSession), ct).ConfigureAwait(false);
        return uploadId;
    }

    public async Task<ChunkedUploadSession?> TryReadChunkedAsync(BrainId ownerBrain, string uploadId, CancellationToken ct)
    {
        if (!BrainScope.IsValidId(ownerBrain.Value) || !AttachmentValidator.IsValidAttachmentId(uploadId)) { return null; }
        var (_, sessionPath) = ResolveStagingPaths(ownerBrain, uploadId);
        if (!File.Exists(sessionPath)) { return null; }
        var session = JsonSerializer.Deserialize(await File.ReadAllTextAsync(sessionPath, ct).ConfigureAwait(false), AiModulePascalJsonContext.Default.ChunkedUploadSession);
        return session is not null && string.Equals(session.OwnerBrain, ownerBrain.Value, StringComparison.Ordinal) ? session : null;
    }

    // Writes a chunk at offset, which must not exceed the bytes received so far (a smaller offset rewinds for retries).
    public async Task<long> AppendChunkAsync(BrainId ownerBrain, string uploadId, long offset, Stream body, long maxChunkBytes, long totalBytes, CancellationToken ct)
    {
        var (partPath, _) = ResolveStagingPaths(ownerBrain, uploadId);
        await using var fs = new FileStream(partPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None, 81920, useAsync: true);
        if (offset < 0 || offset > fs.Length)
        {
            throw new AttachmentValidationException($"Chunk offset {offset} does not match received length {fs.Length}.", statusCode: 409);
        }

        fs.SetLength(offset);
        fs.Seek(offset, SeekOrigin.Begin);
        var buffer = new byte[81920];
        long written = 0;
        int read;
        while ((read = await body.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
        {
            written += read;
            if (written > maxChunkBytes || offset + written > totalBytes)
            {
                throw new AttachmentValidationException("Chunk exceeds the allowed size.", statusCode: 413);
            }
            await fs.WriteAsync(buffer.AsMemory(0, read), ct).ConfigureAwait(false);
        }

        return fs.Length;
    }

    public async Task<AttachmentRef> CompleteChunkedAsync(BrainId ownerBrain, string uploadId, ChunkedUploadSession session, CancellationToken ct)
    {
        var (partPath, sessionPath) = ResolveStagingPaths(ownerBrain, uploadId);
        ValidatedAttachment validated;
        await using (var fs = new FileStream(partPath, FileMode.Open, FileAccess.Read, FileShare.Read, 81920, useAsync: true))
        {
            if (fs.Length != session.TotalBytes)
            {
                throw new AttachmentValidationException($"Upload incomplete: received {fs.Length} of {session.TotalBytes} bytes.", statusCode: 409);
            }

            // Text types are validated over their full (<= 25 MiB) content; binary types by their magic-byte header.
            var headLength = (int)Math.Min(fs.Length, AttachmentValidator.IsInlineUtf8MediaType(session.MediaType) ? AttachmentValidator.MaxFileAttachmentBytes : 16 * 1024);
            var head = new byte[headLength];
            await fs.ReadExactlyAsync(head, ct).ConfigureAwait(false);
            fs.Seek(0, SeekOrigin.Begin);
            var sha = Convert.ToHexStringLower(await System.Security.Cryptography.SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
            validated = AttachmentValidator.ValidateContent(session.FileName, session.MediaType, head, fs.Length, sha);
        }

        var id = Guid.NewGuid().ToString("N");
        var (blobPath, metaPath) = ResolveItemPaths(ResolveBrainDirectory(ownerBrain), id);
        File.Move(partPath, blobPath);
        File.Delete(sessionPath);
        ConversationId? conversation = ConversationId.TryParse(session.ConversationId ?? string.Empty, out var parsed) ? parsed : null;
        return await WriteMetadataAsync(ownerBrain, id, metaPath, conversation, validated, null, ct).ConfigureAwait(false);
    }

    private (string PartPath, string SessionPath) ResolveStagingPaths(BrainId brain, string uploadId)
    {
        if (!AttachmentValidator.IsValidAttachmentId(uploadId))
        {
            throw new AttachmentValidationException("Invalid upload id.");
        }

        var staging = PathConfinement.ResolveUnder(ResolveBrainDirectory(brain), "staging", refuseLinks: true);
        return (
            PathConfinement.ResolveUnder(staging, uploadId + ".part", refuseLinks: true),
            PathConfinement.ResolveUnder(staging, uploadId + ".json", refuseLinks: true));
    }

    private string ResolveBrainDirectory(BrainId brain)
    {
        if (!BrainScope.IsValidId(brain.Value))
        {
            throw new UnauthorizedAccessException("Invalid brain scope.");
        }

        return PathConfinement.ResolveUnder(_rootDir, brain.Value, refuseLinks: true);
    }

    private static (string BlobPath, string MetaPath) ResolveItemPaths(string brainDir, string id)
    {
        if (!AttachmentValidator.IsValidAttachmentId(id))
        {
            throw new AttachmentValidationException("Invalid attachment id.");
        }

        return (
            PathConfinement.ResolveUnder(brainDir, id + ".bin", refuseLinks: true),
            PathConfinement.ResolveUnder(brainDir, id + ".meta.json", refuseLinks: true));
    }

    private static string ResolveRootDirectory(IConfiguration? configuration)
    {
        var home = configuration?[IntoChatOSNames.HomeKey];
        if (!string.IsNullOrWhiteSpace(home) && !IntoChat.OS.Host.Strategies.SovereignHome.IsAmnesicToken(home))
        {
            return Path.Combine(home, "attachments");
        }

        return Path.Combine(Path.GetTempPath(), "intochat-attachments");
    }
}
