using System.Globalization;
using System.Text.Json;
using DigitalBrain.Brains;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.AI.Media;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Voice;

internal static class SpeechEndpoint
{
    private const int MaxTextChars = 4_096;
    private const int MaxVoiceChars = 128;
    private const int DefaultPcmSampleRate = 24_000;

    public static async Task<IResult> HandleAsync(
        HttpContext http, IVoiceClients clients, CancellationToken ct, ILogger? logger = null)
    {
        if (AIModule.StampedCaller(http) is not { } caller) { return Results.Unauthorized(); }
        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        SpeechRequest? request;
        try { request = await JsonSerializer.DeserializeAsync(http.Request.Body, PluginsMediaJsonContext.Default.SpeechRequest, ct).ConfigureAwait(false); }
        catch (JsonException) { return Results.Problem("Supply a JSON body with a 'text' string.", statusCode: StatusCodes.Status400BadRequest); }

        if (request is null || string.IsNullOrWhiteSpace(request.Text) || request.Text.Length > MaxTextChars)
        {
            return Results.Problem($"Text must contain between 1 and {MaxTextChars} characters.", statusCode: StatusCodes.Status400BadRequest);
        }

        var (voiceId, voiceError) = await ResolveVoiceAsync(http, caller.Brain, request.Voice, logger, ct).ConfigureAwait(false);
        if (voiceError is not null) { return voiceError; }

        var resolved = await clients.Speak(caller.Brain.Value, ct).ConfigureAwait(false);
        if (resolved.Client is null)
        {
            return Results.Problem(resolved.Unavailable ?? "Speech synthesis is unavailable.", statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var client = resolved.Client;
        return await SynthesizeAudioResultAsync(client, resolved.Model?.Value, request.Text, voiceId, ct).ConfigureAwait(false);
    }

    private static async Task<(string? VoiceId, IResult? Error)> ResolveVoiceAsync(
        HttpContext http, DigitalBrain.BrainId brain, string? requestedVoice, ILogger? logger, CancellationToken ct)
    {
        if (!string.IsNullOrWhiteSpace(requestedVoice))
        {
            var voiceId = requestedVoice.Trim();
            if (voiceId.Length > MaxVoiceChars || voiceId.Any(char.IsControl))
            {
                return (null, Results.Problem("Voice name must contain at most 128 printable characters.", statusCode: StatusCodes.Status400BadRequest));
            }
            return (voiceId, null);
        }

        var persona = await VoiceSettings.ReadVoicePersonaAsync(http.RequestServices.GetService<INeuronProxies>(), brain, ct, logger).ConfigureAwait(false);
        return (persona, null);
    }

    private static async Task<IResult> SynthesizeAudioResultAsync(
        ITextToSpeechClient client, string? modelId, string text, string? voiceId, CancellationToken ct)
    {
        try
        {
            var response = await client.GetAudioAsync(text, new TextToSpeechOptions { ModelId = modelId, VoiceId = voiceId }, ct).ConfigureAwait(false);
            var audio = response.Contents.OfType<DataContent>().FirstOrDefault(static c => !c.Data.IsEmpty);
            if (audio is null) { return Results.Problem("Speech synthesis returned no audio.", statusCode: StatusCodes.Status503ServiceUnavailable); }

            if (audio.MediaType is { Length: > 0 } mt && mt.StartsWith("audio/pcm", StringComparison.OrdinalIgnoreCase))
            {
                return Results.File(Pcm16.Wav(audio.Data.Span, ParsePcmRate(mt)), "audio/wav");
            }

            return Results.File(audio.Data.ToArray(), audio.MediaType ?? "audio/mpeg");
        }
        catch (NotSupportedException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable); }
        catch (ArgumentException error) { return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest); }
    }

    internal static int ParsePcmRate(string mediaType)
    {
        foreach (var part in mediaType.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (part.StartsWith("rate=", StringComparison.OrdinalIgnoreCase)
                && int.TryParse(part[5..], NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed)
                && parsed > 0)
            {
                return parsed;
            }
        }

        return DefaultPcmSampleRate;
    }
}
