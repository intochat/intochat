namespace IntoChat.AI.Attachments;

internal interface IAttachmentVoiceTranscriber
{
    Task<string?> TranscribeAsync(string brain, ValidatedAttachment validated, byte[] bytes, CancellationToken ct);
}
