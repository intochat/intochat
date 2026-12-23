using IntoChat.Modules.AI.Attachments;
using IntoChat.Modules.AI.Voice;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Media;

internal sealed partial class AttachmentVoiceTranscriber(
    IVoiceClients voiceClients,
    IAudioConverter? audioConverter = null,
    ILogger<AttachmentVoiceTranscriber>? logger = null) : IAttachmentVoiceTranscriber
{
    private readonly TranscriptionService _transcription = new(voiceClients, audioConverter);

    public async Task<string?> TranscribeAsync(string brain, ValidatedAttachment validated, byte[] bytes, CancellationToken ct)
    {
        try
        {
            var (result, _) = await _transcription.TranscribeAsync(
                brain, bytes, validated.MediaType, validated.FileName, ct).ConfigureAwait(false);
            var text = result?.Text;
            if (string.IsNullOrWhiteSpace(text)) { return null; }
            return text.Length > AttachmentValidator.MaxTranscriptChars ? text[..AttachmentValidator.MaxTranscriptChars] : text;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is not null) { LogAutoTranscribeFailed(logger, error); }
            return null;
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "auto-transcribing uploaded voice-note clip")]
    private static partial void LogAutoTranscribeFailed(ILogger logger, Exception exception);
}
