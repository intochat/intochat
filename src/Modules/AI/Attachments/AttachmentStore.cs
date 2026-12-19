using System.Collections.Concurrent;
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
[JsonSerializable(typeof(FileAttachmentStore.ChunkedUploadSession))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitRequest))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedInitResponse))]
[JsonSerializable(typeof(AttachmentEndpoints.ChunkedProgressResponse))]
internal sealed partial class AttachmentJsonContext : JsonSerializerContext;

internal sealed partial class FileAttachmentStore
{
    private readonly string _rootDir;
    private readonly TimeProvider _clock;
    private readonly DigitalBrain.State.IBrainCasStore? _cas;
    private readonly bool _inMemoryOnly;
    private readonly ConcurrentDictionary<string, StoredAttachmentMetadata> _memoryMeta = new(StringComparer.Ordinal);
    private readonly ConcurrentDictionary<string, byte[]> _fallbackMemoryBlobs = new(StringComparer.Ordinal);

    public FileAttachmentStore(
        IConfiguration? configuration = null,
        TimeProvider? clock = null,
        DigitalBrain.State.IBrainCasStore? cas = null)
        : this(
            ResolveRootDirectory(configuration),
            clock,
            cas,
            inMemoryOnly: Host.Strategies.SovereignHome.IsAmnesicToken(configuration?[IntoChatOSNames.HomeKey]))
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
            if (_inMemoryOnly) { return WriteMemoryMetadata(ownerBrain, id, conversationId, validated, redactedTranscript); }
        }

        if (_inMemoryOnly) { return WriteMemoryMetadata(ownerBrain, id, conversationId, validated, redactedTranscript, bytes); }

        var brainDir = ResolveBrainDirectory(ownerBrain);
        Directory.CreateDirectory(brainDir);
        var (blobPath, metaPath) = ResolveItemPaths(brainDir, id);
        if (_cas is null) { await File.WriteAllBytesAsync(blobPath, bytes, ct).ConfigureAwait(false); }
        return await WriteMetadataAsync(ownerBrain, id, metaPath, conversationId, validated, redactedTranscript, ct).ConfigureAwait(false);
    }

    internal async Task<AttachmentRef> WriteMetadataAsync(
        BrainId ownerBrain,
        string id,
        string metaPath,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        string? redactedTranscript,
        CancellationToken ct)
    {
        var metadata = BuildMetadata(ownerBrain, id, conversationId, validated, redactedTranscript);
        var metaBytes = JsonSerializer.SerializeToUtf8Bytes(metadata, AttachmentJsonContext.Default.StoredAttachmentMetadata);
        await File.WriteAllBytesAsync(metaPath, metaBytes, ct).ConfigureAwait(false);
        return ToAttachmentRef(id, metadata);
    }

    private AttachmentRef WriteMemoryMetadata(
        BrainId ownerBrain,
        string id,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        string? redactedTranscript,
        byte[]? rawBytes = null)
    {
        var metadata = BuildMetadata(ownerBrain, id, conversationId, validated, redactedTranscript);
        _memoryMeta[$"{ownerBrain.Value}:{id}"] = metadata;
        if (rawBytes is not null) { _fallbackMemoryBlobs[$"{ownerBrain.Value}:{id}"] = rawBytes; }
        return ToAttachmentRef(id, metadata);
    }

    private StoredAttachmentMetadata BuildMetadata(
        BrainId ownerBrain,
        string id,
        ConversationId? conversationId,
        ValidatedAttachment validated,
        string? redactedTranscript)
        => new(id, ownerBrain.Value, conversationId?.Value, validated.Kind, validated.FileName,
            validated.MediaType, validated.SizeBytes, validated.Sha256, validated.DurationMs, redactedTranscript, _clock.GetUtcNow());

    private static AttachmentRef ToAttachmentRef(string id, StoredAttachmentMetadata m)
        => new(id, m.Kind, m.FileName, m.MediaType, m.SizeBytes, $"/ai/attachments/{id}", m.DurationMs, m.Transcript, m.Sha256);

    public async Task<StoredAttachment?> TryReadAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        var metadata = await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false);
        if (metadata is null) { return null; }

        if (_cas is not null && !string.IsNullOrWhiteSpace(metadata.Sha256))
        {
            var unsealed = await _cas.GetContentAsync(callerBrain, metadata.Sha256, ct).ConfigureAwait(false);
            if (unsealed is not null) { return new StoredAttachment(metadata, unsealed); }
        }

        if (_inMemoryOnly)
        {
            return _fallbackMemoryBlobs.TryGetValue($"{callerBrain.Value}:{id}", out var memBytes)
                ? new StoredAttachment(metadata, memBytes)
                : null;
        }

        var (blobPath, _) = ResolveItemPaths(ResolveBrainDirectory(callerBrain), id);
        return File.Exists(blobPath)
            ? new StoredAttachment(metadata, await File.ReadAllBytesAsync(blobPath, ct).ConfigureAwait(false))
            : null;
    }

    public async Task<bool> OwnsAsync(BrainId callerBrain, string id, CancellationToken ct)
        => await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false) is not null;

    internal async Task<StoredAttachmentMetadata?> TryReadMetadataAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        if (!BrainScope.IsValidId(callerBrain.Value) || !AttachmentValidator.IsValidAttachmentId(id)) { return null; }
        if (_inMemoryOnly) { return _memoryMeta.TryGetValue($"{callerBrain.Value}:{id}", out var memMeta) ? memMeta : null; }

        var (_, metaPath) = ResolveItemPaths(ResolveBrainDirectory(callerBrain), id);
        if (!File.Exists(metaPath)) { return null; }

        var metaBytes = await File.ReadAllBytesAsync(metaPath, ct).ConfigureAwait(false);
        var metadata = JsonSerializer.Deserialize(metaBytes, AttachmentJsonContext.Default.StoredAttachmentMetadata);
        return metadata is not null && string.Equals(metadata.OwnerBrain, callerBrain.Value, StringComparison.Ordinal)
            ? metadata
            : null;
    }

    public async Task<string?> TryResolveBlobPathAsync(BrainId callerBrain, string id, CancellationToken ct)
    {
        if (await TryReadMetadataAsync(callerBrain, id, ct).ConfigureAwait(false) is null) { return null; }
        var (blobPath, _) = ResolveItemPaths(ResolveBrainDirectory(callerBrain), id);
        return File.Exists(blobPath) ? blobPath : null;
    }

    private string ResolveBrainDirectory(BrainId brain)
    {
        if (!BrainScope.IsValidId(brain.Value)) { throw new UnauthorizedAccessException("Invalid brain scope."); }
        return PathConfinement.ResolveUnder(_rootDir, brain.Value, refuseLinks: true);
    }

    private static (string BlobPath, string MetaPath) ResolveItemPaths(string brainDir, string id)
    {
        if (!AttachmentValidator.IsValidAttachmentId(id)) { throw new AttachmentValidationException("Invalid attachment id."); }
        return (
            PathConfinement.ResolveUnder(brainDir, id + ".bin", refuseLinks: true),
            PathConfinement.ResolveUnder(brainDir, id + ".meta.json", refuseLinks: true));
    }

    private static string ResolveRootDirectory(IConfiguration? configuration)
    {
        var home = configuration?[IntoChatOSNames.HomeKey];
        if (!string.IsNullOrWhiteSpace(home) && !Host.Strategies.SovereignHome.IsAmnesicToken(home))
        {
            return Path.Combine(home, "attachments");
        }
        return Path.Combine(Path.GetTempPath(), "intochat-attachments");
    }
}
