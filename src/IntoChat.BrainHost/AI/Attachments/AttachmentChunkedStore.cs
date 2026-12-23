using System.Security.Cryptography;
using System.Text.Json;
using IntoChat.Brains;
using IntoChat.Capabilities.Storage.Confinement;
using IntoChat.Chat;

namespace IntoChat.Modules.AI.Attachments;

internal sealed partial class FileAttachmentStore
{
    internal sealed record ChunkedUploadSession(string FileName, string MediaType, long TotalBytes, string? ConversationId, string OwnerBrain);

    public async Task<string> BeginChunkedAsync(BrainId ownerBrain, ChunkedUploadSession session, CancellationToken ct)
    {
        var uploadId = Guid.NewGuid().ToString("N");
        var (partPath, sessionPath) = ResolveStagingPaths(ownerBrain, uploadId);
        Directory.CreateDirectory(Path.GetDirectoryName(partPath)!);
        await File.WriteAllBytesAsync(partPath, [], ct).ConfigureAwait(false);
        await File.WriteAllTextAsync(sessionPath, JsonSerializer.Serialize(session, AttachmentJsonContext.Default.ChunkedUploadSession), ct).ConfigureAwait(false);
        return uploadId;
    }

    public async Task<ChunkedUploadSession?> TryReadChunkedAsync(BrainId ownerBrain, string uploadId, CancellationToken ct)
    {
        if (!BrainScope.IsValidId(ownerBrain.Value) || !AttachmentValidator.IsValidAttachmentId(uploadId)) { return null; }
        var (_, sessionPath) = ResolveStagingPaths(ownerBrain, uploadId);
        if (!File.Exists(sessionPath)) { return null; }
        var session = JsonSerializer.Deserialize(await File.ReadAllTextAsync(sessionPath, ct).ConfigureAwait(false), AttachmentJsonContext.Default.ChunkedUploadSession);
        return session is not null && string.Equals(session.OwnerBrain, ownerBrain.Value, StringComparison.Ordinal) ? session : null;
    }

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

            var headLength = (int)Math.Min(fs.Length, AttachmentValidator.IsInlineUtf8MediaType(session.MediaType) ? AttachmentValidator.MaxFileAttachmentBytes : 16 * 1024);
            var head = new byte[headLength];
            await fs.ReadExactlyAsync(head, ct).ConfigureAwait(false);
            fs.Seek(0, SeekOrigin.Begin);
            var sha = Convert.ToHexStringLower(await SHA256.HashDataAsync(fs, ct).ConfigureAwait(false));
            validated = AttachmentValidator.ValidateContent(session.FileName, session.MediaType, head, fs.Length, sha);
        }

        var id = Guid.NewGuid().ToString("N");
        ConversationId? conversation = ConversationId.TryParse(session.ConversationId ?? string.Empty, out var parsed) ? parsed : null;
        if (_cas is not null)
        {
            var payload = await File.ReadAllBytesAsync(partPath, ct).ConfigureAwait(false);
            var casSha = await _cas.PutContentAsync(ownerBrain, payload, ct).ConfigureAwait(false);
            validated = validated with { Sha256 = casSha };
            File.Delete(partPath);
            File.Delete(sessionPath);
            if (_inMemoryOnly) { return WriteMemoryMetadata(ownerBrain, id, conversation, validated, null); }
            var (_, casMetaPath) = ResolveItemPaths(ResolveBrainDirectory(ownerBrain), id);
            return await WriteMetadataAsync(ownerBrain, id, casMetaPath, conversation, validated, null, ct).ConfigureAwait(false);
        }

        var (blobPath, metaPath) = ResolveItemPaths(ResolveBrainDirectory(ownerBrain), id);
        File.Move(partPath, blobPath);
        File.Delete(sessionPath);
        return await WriteMetadataAsync(ownerBrain, id, metaPath, conversation, validated, null, ct).ConfigureAwait(false);
    }

    private (string PartPath, string SessionPath) ResolveStagingPaths(BrainId brain, string uploadId)
    {
        if (!AttachmentValidator.IsValidAttachmentId(uploadId)) { throw new AttachmentValidationException("Invalid upload id."); }
        var staging = PathConfinement.ResolveUnder(ResolveBrainDirectory(brain), "staging", refuseLinks: true);
        return (
            PathConfinement.ResolveUnder(staging, uploadId + ".part", refuseLinks: true),
            PathConfinement.ResolveUnder(staging, uploadId + ".json", refuseLinks: true));
    }
}
