using IntoChat.Brains;
using IntoChat.Host.Brains;
using IntoChat.Host.Http;
using IntoChat.Modules.AI.Calls.Infrastructure;
using IntoChat.Modules.AI.Calls.Presentation;
using IntoChat.Modules.AI.Voice;
using IntoChat.Capabilities.Identity;
using IntoChat.Neurons;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Media;

internal sealed class AiMediaExtension : IAiMediaExtension
{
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

        var transcription = new TranscriptionService(clients, audioConverter);
        try
        {
            var (result, unavailable) = await transcription.TranscribeAsync(
                caller.Brain.Value, audioBytes, mediaType, fileName, ct).ConfigureAwait(false);
            if (result is null)
            {
                return Results.Problem(unavailable ?? "Speech recognition is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
            }

            if (result.Text.Length > 1_000_000) { return Results.Problem("Transcription exceeds the response limit.", statusCode: StatusCodes.Status409Conflict); }
            return Results.Json(new TranscriptionResponse(result.Text, result.Model), PluginsMediaJsonContext.Default.TranscriptionResponse);
        }
        catch (NotSupportedException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest); }
        catch (UnauthorizedAccessException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden); }
        catch (InvalidOperationException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict); }
    }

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
}
