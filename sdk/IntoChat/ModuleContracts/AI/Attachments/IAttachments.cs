using DigitalBrain;
using IntoChat.Contracts;

namespace IntoChat.Modules.AI.Attachments;

[NeuronAlias("ai.attachments"), DefaultNeuronType("ai.attachments"), DefaultNeuronKey(DefaultKey)]
public interface IAttachments
{
    const string DefaultKey = "default";
    const int MaxRows = 5000;

    [Orleans.Concurrency.ReadOnly] Task<string[]> Tables(string attachmentId, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<string[]> Columns(string attachmentId, string table, CancellationToken ct = default);
    [Orleans.Concurrency.ReadOnly] Task<string?[][]> Query(string attachmentId, string sql, string?[] parameters, int maxRows, CancellationToken ct = default);
}

[Signal("attachments.stored")]
public sealed record AttachmentStored(string AttachmentId, string FileName, string MediaType, string ConversationKey, string? Sha256 = null) : Signal;
