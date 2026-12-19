using DigitalBrain;
using DigitalBrain.Contracts;

namespace IntoChat.OS.Modules.AI.Attachments;

[NeuronAlias("ai.attachments"), DefaultNeuronType("ai.attachments"), DefaultNeuronKey(DefaultKey)]
public interface IAttachments
{
    const string DefaultKey = "default";
    const int MaxRows = 5000;

    [ReadOnlyCall] Task<string[]> Tables(string attachmentId, CancellationToken ct = default);
    [ReadOnlyCall] Task<string[]> Columns(string attachmentId, string table, CancellationToken ct = default);
    [ReadOnlyCall] Task<string?[][]> Query(string attachmentId, string sql, string?[] parameters, int maxRows, CancellationToken ct = default);
}

[Signal("attachments.stored")]
public sealed record AttachmentStored(string AttachmentId, string FileName, string MediaType, string ConversationKey, string? Sha256 = null) : Signal;
