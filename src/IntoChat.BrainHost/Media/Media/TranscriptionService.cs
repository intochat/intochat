using IntoChat.Modules.AI.Voice;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Media;

internal sealed record SpeechTranscriptionResult(string Text, string Model);

internal sealed class TranscriptionService(
    IVoiceClients voiceClients,
    IAudioConverter? audioConverter = null)
{
    private static readonly HashSet<string> OggExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ogg", ".oga", ".opus" };

    public async Task<(SpeechTranscriptionResult? Result, string? Unavailable)> TranscribeAsync(
        string brainId,
        byte[] audioBytes,
        string mediaType,
        string fileName,
        CancellationToken ct)
    {
        var voice = await voiceClients.Hear(brainId, ct).ConfigureAwait(false);
        if (voice.Client is null)
        {
            return (null, voice.Unavailable ?? "Speech recognition is unavailable.");
        }

        using var client = voice.Client;
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            var audioStream = await OpenStreamAsync(
                audioBytes, mediaType, fileName, p => tempInput = p, p => tempWav = p, ct).ConfigureAwait(false);
            await using (audioStream.ConfigureAwait(false))
            {
                var response = await client.GetTextAsync(
                    audioStream, new SpeechToTextOptions { ModelId = voice.Model?.Value }, ct).ConfigureAwait(false);
                var text = response.Text?.Trim() ?? string.Empty;
                var model = !string.IsNullOrWhiteSpace(response.ModelId) ? response.ModelId : voice.Model?.Value ?? string.Empty;
                return (new SpeechTranscriptionResult(text, model), null);
            }
        }
        finally
        {
            DeleteIfPresent(tempWav);
            DeleteIfPresent(tempInput);
        }
    }

    private async Task<Stream> OpenStreamAsync(
        byte[] audioBytes, string mediaType, string fileName,
        Action<string> setInput, Action<string> setWav, CancellationToken ct)
    {
        if (IsOggOrOpus(fileName, mediaType) && audioConverter is not null)
        {
            var ext = Path.GetExtension(fileName);
            if (string.IsNullOrWhiteSpace(ext)) { ext = ".ogg"; }
            var tempInput = Path.Combine(Path.GetTempPath(), $"db_voice_{Guid.NewGuid():N}{ext}");
            setInput(tempInput);
            await File.WriteAllBytesAsync(tempInput, audioBytes, ct).ConfigureAwait(false);
            var tempWav = audioConverter.ConvertToWav(tempInput);
            setWav(tempWav);
            return File.OpenRead(tempWav);
        }

        return new MemoryStream(audioBytes, writable: false);
    }

    private static bool IsOggOrOpus(string fileName, string mediaType)
        => OggExtensions.Contains(Path.GetExtension(fileName))
            || string.Equals(mediaType, "audio/ogg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "audio/opus", StringComparison.OrdinalIgnoreCase);

    private static void DeleteIfPresent(string? path)
    {
        if (path is not null && File.Exists(path)) { File.Delete(path); }
    }
}
