using DigitalBrain;
using IntoChat.OS.Modules.AI.Attachments;

namespace IntoChat.OS.Modules.AI.Memory;

internal sealed class SqliteArchiveFactory(FileAttachmentStore? files = null) : ISqliteArchiveFactory
{
    public async Task<SqliteArchive> OpenAsync(BrainId brain, string attachmentId, Func<IAttachments> fallback, CancellationToken ct)
        => files is not null && await files.TryReadMetadataAsync(brain, attachmentId, ct).ConfigureAwait(true) is { } m
            && AttachmentValidator.IsSqliteMediaType(m.MediaType) && await files.TryResolveBlobPathAsync(brain, attachmentId, ct).ConfigureAwait(true) is { } p
                ? SqliteArchive.FromFile(p)
                : SqliteArchive.FromAttachments(fallback(), attachmentId);
}
