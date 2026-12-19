using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Host.Http;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Media;

internal sealed class AiMediaExtension : IAiMediaExtension
{
    private static readonly HashSet<string> OggExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ogg", ".oga", ".opus" };

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapCallsEndpoints();
        MeshDirectCallSignalBroker.MapEndpoints(endpoints);
        endpoints.MapPost("/ai/transcriptions", HandleTranscriptionsAsync);
        endpoints.MapPost("/ai/speech", HandleSpeechAsync);
        endpoints.MapPost("/ai/talk/ticket", HandleTalkTicketAsync);
        endpoints.Map("/ai/talk", (
            HttpContext http, INeuronProxies brain, IVoiceClients voice, IIntoChatOSBrains brains,
            ILoggerFactory loggerFactory, CancellationToken ct)
            => TalkEndpoint.Run(http, brain, voice, brains, ct, loggerFactory))
            .AllowAnonymous()
            .WithMetadata(OptionalSessionMetadata.Instance);
    }

    private static async Task HandleTranscriptionsAsync(HttpContext http)
    {
        var result = await TranscribeAsync(
            http,
            http.RequestServices.GetRequiredService<IVoiceClients>(),
            http.RequestServices.GetService<IAudioConverter>(),
            http.RequestAborted).ConfigureAwait(false);
        await result.ExecuteAsync(http).ConfigureAwait(false);
    }

    private static async Task HandleSpeechAsync(
        HttpContext http, IVoiceClients clients, ILogger<TalkEvent> logger, CancellationToken ct)
    {
        var result = await SpeechEndpoint.HandleAsync(http, clients, ct, logger).ConfigureAwait(false);
        await result.ExecuteAsync(http).ConfigureAwait(false);
    }

    private static async Task HandleTalkTicketAsync(HttpContext http)
    {
        var result = await TalkEndpoint.MintTicketAsync(
            http, http.RequestServices.GetRequiredService<TalkTicketStore>(), http.RequestAborted).ConfigureAwait(false);
        await result.ExecuteAsync(http).ConfigureAwait(false);
    }

    private static async Task<IResult> TranscribeAsync(
        HttpContext http, IVoiceClients clients, IAudioConverter? audioConverter, CancellationToken ct)
    {
        if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        byte[] audioBytes;
        string mediaType;
        string fileName;
        try { (audioBytes, mediaType, fileName) = await ReadAudioUploadAsync(http.Request, ct).ConfigureAwait(false); }
        catch (Exception ex) when (ex is ArgumentException or InvalidDataException)
        {
            return Results.Problem(ex.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        var voice = await clients.Hear(caller.Brain.Value, ct).ConfigureAwait(false);
        if (voice.Client is null)
        {
            return Results.Problem(voice.Unavailable ?? "Speech recognition is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var client = voice.Client;
        return await ExecuteTranscribeAsync(client, voice.Model, audioBytes, mediaType, fileName, audioConverter, ct).ConfigureAwait(false);
    }

    private static async Task<IResult> ExecuteTranscribeAsync(
        ISpeechToTextClient client, ModelId? modelId, byte[] audioBytes, string mediaType,
        string fileName, IAudioConverter? audioConverter, CancellationToken ct)
    {
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            var audioStream = await OpenUploadStreamAsync(audioBytes, mediaType, fileName, audioConverter, p => tempInput = p, p => tempWav = p, ct).ConfigureAwait(false);
            await using (audioStream.ConfigureAwait(false))
            {
                var response = await client.GetTextAsync(audioStream, new SpeechToTextOptions { ModelId = modelId?.Value }, ct).ConfigureAwait(false);
                var text = response.Text?.Trim() ?? string.Empty;
                if (text.Length > 1_000_000) { return Results.Problem("Transcription exceeds the response limit.", statusCode: StatusCodes.Status409Conflict); }
                var model = !string.IsNullOrWhiteSpace(response.ModelId) ? response.ModelId : modelId?.Value ?? string.Empty;
                return Results.Json(new TranscriptionResponse(text, model), PluginsMediaJsonContext.Default.TranscriptionResponse);
            }
        }
        catch (NotSupportedException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest); }
        catch (UnauthorizedAccessException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden); }
        catch (InvalidOperationException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict); }
        finally { DeleteIfPresent(tempWav); DeleteIfPresent(tempInput); }
    }

    private static async Task<Stream> OpenUploadStreamAsync(
        byte[] audioBytes, string mediaType, string fileName, IAudioConverter? audioConverter,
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

    private static async Task<(byte[] Bytes, string MediaType, string FileName)> ReadAudioUploadAsync(HttpRequest request, CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0) { throw new ArgumentException("Audio payload must contain between 1 byte and 8 MiB."); }
            if (file.Length > MediaNeuron.MaxPayloadBytes) { throw new ArgumentException("Media must contain between 1 byte and 8 MiB."); }

            var formFileName = string.IsNullOrWhiteSpace(file.FileName) ? "voice.wav" : file.FileName.Trim();
            ValidateFileName(formFileName);
            await using var stream = file.OpenReadStream();
            return (await ReadBoundedBytesAsync(stream, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false), NormalizeMediaType(file.ContentType), formFileName);
        }

        var rawFileName = request.Query.TryGetValue("fileName", out var values) && !string.IsNullOrWhiteSpace(values.FirstOrDefault())
            ? values.First()!.Trim() : "voice.wav";
        ValidateFileName(rawFileName);
        var rawBytes = await ReadBoundedBytesAsync(request.Body, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false);
        return (rawBytes, NormalizeMediaType(request.ContentType), rawFileName);
    }

    private static void ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Length > 255 || fileName.IndexOfAny(['/', '\\']) >= 0) { throw new ArgumentException("Supply a filename without a path."); }
    }

    private static string NormalizeMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType)) { return "audio/wav"; }
        var semicolon = contentType.IndexOf(';', StringComparison.Ordinal);
        var trimmed = (semicolon >= 0 ? contentType[..semicolon] : contentType).Trim();
        return trimmed.Length > 0 ? trimmed : "audio/wav";
    }

    private static async Task<byte[]> ReadBoundedBytesAsync(Stream stream, int maxBytes, CancellationToken ct)
    {
        using var ms = new MemoryStream();
        var buffer = new byte[16 * 1024];
        var total = 0;
        while (true)
        {
            var read = await stream.ReadAsync(buffer, ct).ConfigureAwait(false);
            if (read == 0) { break; }
            total += read;
            if (total > maxBytes) { throw new ArgumentException("Media must contain between 1 byte and 8 MiB."); }
            ms.Write(buffer, 0, read);
        }

        if (total == 0) { throw new ArgumentException("Media must contain between 1 byte and 8 MiB."); }
        return ms.ToArray();
    }

    private static void DeleteIfPresent(string? path)
    {
        if (path is not null && File.Exists(path)) { File.Delete(path); }
    }
}
