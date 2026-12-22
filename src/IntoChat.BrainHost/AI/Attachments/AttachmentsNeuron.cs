using IntoChat.Neurons;

namespace IntoChat.Modules.AI.Attachments;

[Neuron("ai.attachments")]
internal sealed class AttachmentsNeuron(FileAttachmentStore files) : Neuron, IAttachments
{
    public Task<string[]> Tables(string attachmentId, CancellationToken ct = default)
    {
        RequireSameBrain();
        _ = files;
        _ = attachmentId;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Array.Empty<string>());
    }

    public Task<string[]> Columns(string attachmentId, string table, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(table);
        _ = attachmentId;
        ct.ThrowIfCancellationRequested();
        return Task.FromResult(Array.Empty<string>());
    }

    public Task<string?[][]> Query(string attachmentId, string sql, string?[] parameters, int maxRows, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentException.ThrowIfNullOrWhiteSpace(sql);
        if (maxRows is < 1 or > IAttachments.MaxRows) { throw new ArgumentOutOfRangeException(nameof(maxRows)); }
        _ = attachmentId;
        _ = parameters;
        ct.ThrowIfCancellationRequested();
        throw new NotSupportedException("SQLite archive queries are handled by data-studio.");
    }
}
