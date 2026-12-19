using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Voice;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Media;

internal sealed partial class AttachmentVoiceTranscriber(
    IVoiceClients voiceClients,
    IAudioConverter? audioConverter = null,
    ILogger<AttachmentVoiceTranscriber>? logger = null) : IAttachmentVoiceTranscriber
{
    public async Task<string?> TranscribeAsync(string brain, ValidatedAttachment validated, byte[] bytes, CancellationToken ct)
    {
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            var voice = await voiceClients.Hear(brain, ct).ConfigureAwait(false);
            if (voice.Client is null) { return null; }

            using var client = voice.Client;
            var audioStream = await OpenAudioStreamAsync(validated, bytes, p => tempInput = p, p => tempWav = p, ct).ConfigureAwait(false);
            await using (audioStream.ConfigureAwait(false))
            {
                var response = await client.GetTextAsync(audioStream, new SpeechToTextOptions { ModelId = voice.Model?.Value }, ct).ConfigureAwait(false);
                var text = response.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text)) { return null; }
                return text.Length > AttachmentValidator.MaxTranscriptChars ? text[..AttachmentValidator.MaxTranscriptChars] : text;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            if (logger is not null) { LogAutoTranscribeFailed(logger, error); }
            return null;
        }
        finally
        {
            DeleteIfPresent(tempWav);
            DeleteIfPresent(tempInput);
        }
    }

    private async Task<Stream> OpenAudioStreamAsync(
        ValidatedAttachment validated, byte[] bytes, Action<string> setInput, Action<string> setWav, CancellationToken ct)
    {
        if (validated.MediaType is "audio/ogg" or "audio/opus" && audioConverter is not null)
        {
            var ext = Path.GetExtension(validated.FileName);
            if (string.IsNullOrWhiteSpace(ext)) { ext = ".ogg"; }
            var tempInput = Path.Combine(Path.GetTempPath(), $"db_voicenote_{Guid.NewGuid():N}{ext}");
            setInput(tempInput);
            await File.WriteAllBytesAsync(tempInput, bytes, ct).ConfigureAwait(false);
            var tempWav = audioConverter.ConvertToWav(tempInput);
            setWav(tempWav);
            return File.OpenRead(tempWav);
        }

        return new MemoryStream(bytes, writable: false);
    }

    private static void DeleteIfPresent(string? path)
    {
        if (path is not null && File.Exists(path)) { File.Delete(path); }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "auto-transcribing uploaded voice-note clip")]
    private static partial void LogAutoTranscribeFailed(ILogger logger, Exception exception);
}
