namespace IntoChat.OS.Modules.AI.Attachments;

internal interface IAttachmentVoiceTranscriber
{
    Task<string?> TranscribeAsync(string brain, ValidatedAttachment validated, byte[] bytes, CancellationToken ct);
}
