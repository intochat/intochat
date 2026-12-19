#pragma warning disable MEAI001
using System.ClientModel;
using DigitalBrain.Access;
using DigitalBrain.Brains;
using DigitalBrain.Components;
using DigitalBrain.Modules;
using DigitalBrain.Neurons;
using IntoChat.OS.Host.Brains;
using IntoChat.OS.Modules.AI.Attachments;
using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Calls.Infrastructure;
using IntoChat.OS.Modules.AI.Calls.Presentation;
using IntoChat.OS.Modules.AI.Connections;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Devices.Runtimes.SherpaOnnx;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Realtime;

namespace IntoChat.OS.Modules.AI.Media;

[Module(ManifestName)]
public sealed class MediaModuleHook : DigitalBrain.Modules.Module
{
    internal const string ManifestName = "ai-media";

    public static ModuleManifest Manifest { get; } = new(
        Provides: [],
        Requires: [],
        Needs: [],
        Settings: [],
        Secrets: []);

    public static void ConfigureServices(IServiceCollection services, IConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(services);
        ArgumentNullException.ThrowIfNull(configuration);

        services.TryAddSingleton<ISherpaVoiceEngine, SherpaVoiceEngine>();
        services.TryAddSingleton<IRealtimeClientProvider, RealtimeClientProvider>();
        services.TryAddSingleton<IAudioConverter, OggOpusToWavConverter>();
        services.TryAddSingleton<IPcmAudioDecoder, VoicePcmAudioDecoder>();
        services.TryAddSingleton<IAttachmentVoiceTranscriber, AttachmentVoiceTranscriber>();
        services.TryAddEnumerable(ServiceDescriptor.Singleton<IAiMediaExtension, AiMediaExtension>());

        services.TryAddSingleton<TalkTicketStore>();
        services.TryAddSingleton<IVoiceClients, VoiceClients>();
        services.TryAddSingleton<CallAuthority>(sp => new CallAuthority(
            sp.GetService<IFriendCheck>(),
            sp.GetService<TimeProvider>()));
        services.TryAddSingleton<ICallRoomRepository, NeuronCallRoomRepository>();
        services.TryAddSingleton<LiveKitMediaRoomAdapter>();
        services.TryAddSingleton<MeshDirectCallSignalBroker>();
        services.TryAddSingleton<ICallTransport>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<IMediaRoomPort>(static sp => sp.GetRequiredService<LiveKitMediaRoomAdapter>());
        services.TryAddSingleton<InoLiveKitSessionHost>();
        services.TryAddSingleton<IInoCallAgentHost>(static sp => sp.GetRequiredService<InoLiveKitSessionHost>());
        services.TryAddSingleton<JoinCallHandler>();
        services.TryAddSingleton<StartCallHandler>();
        services.TryAddSingleton<CallArchiveGateway>();
        services.TryAddSingleton<CallMemoryIndexer>();
        services.TryAddSingleton<CallRecordRecorder>();
        services.TryAddSingleton<CallArchiveSync>();
        services.AddHealthChecks().AddCheck<LiveKitHealthCheck>("livekit", tags: ["ready"]);
    }
}

internal sealed class RealtimeClientProvider(ILoggerFactory? loggerFactory = null) : IRealtimeClientProvider
{
    public IRealtimeClient CreateRealtimeClient(RealtimeEndpointSpec spec)
    {
        ArgumentNullException.ThrowIfNull(spec);
        var factory = loggerFactory ?? NullLoggerFactory.Instance;
        if (spec.Provider == AiProvider.Google)
        {
            return new GeminiLiveRealtimeClient(
                spec.ModelId,
                spec.Credential,
                endpoint: spec.Endpoint,
                logger: factory.CreateLogger<GeminiLiveRealtimeSession>());
        }

        if (spec.Provider is AiProvider.OpenAI or AiProvider.AzureFoundry)
        {
#pragma warning disable OPENAI001, OPENAI002
            var sessionLogger = factory.CreateLogger<NativeOpenAiRealtimeSession>();
            if (spec.Endpoint is { } endpoint)
            {
                var rawClient = new RealtimeClient(
                    new ApiKeyCredential(spec.Credential),
                    new RealtimeClientOptions { Endpoint = endpoint });
                return new NativeOpenAiRealtimeClient(rawClient, spec.ModelId, sessionLogger);
            }

            return new NativeOpenAiRealtimeClient(spec.Credential, spec.ModelId, sessionLogger);
#pragma warning restore OPENAI001, OPENAI002
        }

        throw new NotSupportedException($"Provider '{spec.Provider}' does not support realtime voice.");
    }

    public ISpeechToTextClient? CreateGoogleSpeechToText(string modelId, string apiKey)
        => new GeminiSpeechToTextClient(modelId, apiKey);

    public ITextToSpeechClient? CreateGoogleTextToSpeech(string modelId, string apiKey)
        => new GeminiTextToSpeechClient(modelId, apiKey);
}

internal sealed class VoicePcmAudioDecoder : IPcmAudioDecoder
{
    public byte[] DecodeToMonoPcm16(DataContent data, int targetSampleRate)
        => VoiceAudioDecoder.DecodeToMonoPcm16(data, targetSampleRate);
}

internal sealed partial class AttachmentVoiceTranscriber(
    IVoiceClients voiceClients,
    IAudioConverter? audioConverter = null,
    ILogger<AttachmentVoiceTranscriber>? logger = null) : IAttachmentVoiceTranscriber
{
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger.Instance;

    public async Task<string?> TranscribeAsync(string brain, ValidatedAttachment validated, byte[] bytes, CancellationToken ct)
    {
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            var voice = await voiceClients.Hear(brain, ct).ConfigureAwait(false);
            if (voice.Client is null)
            {
                return null;
            }

            using var client = voice.Client;
            Stream audioStream;
            if (validated.MediaType is "audio/ogg" or "audio/opus" && audioConverter is not null)
            {
                var ext = Path.GetExtension(validated.FileName);
                if (string.IsNullOrWhiteSpace(ext)) { ext = ".ogg"; }
                tempInput = Path.Combine(Path.GetTempPath(), $"db_voicenote_{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(tempInput, bytes, ct).ConfigureAwait(false);
                tempWav = audioConverter.ConvertToWav(tempInput);
                audioStream = File.OpenRead(tempWav);
            }
            else
            {
                audioStream = new MemoryStream(bytes, writable: false);
            }

            await using (audioStream.ConfigureAwait(false))
            {
                var response = await client.GetTextAsync(
                    audioStream,
                    new SpeechToTextOptions { ModelId = voice.Model?.Value },
                    ct).ConfigureAwait(false);
                var text = response.Text?.Trim();
                if (string.IsNullOrWhiteSpace(text))
                {
                    return null;
                }

                return text.Length > AttachmentValidator.MaxTranscriptChars
                    ? text[..AttachmentValidator.MaxTranscriptChars]
                    : text;
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            Warn_auto_transcribing_uploaded_voice_not(_logger, error);
            return null;
        }
        finally
        {
            if (tempWav is not null && File.Exists(tempWav)) { File.Delete(tempWav); }
            if (tempInput is not null && File.Exists(tempInput)) { File.Delete(tempInput); }
        }
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "auto-transcribing uploaded voice-note clip")]
    private static partial void Warn_auto_transcribing_uploaded_voice_not(ILogger logger, Exception exception);
}

internal sealed class AiMediaExtension : IAiMediaExtension
{
    private static readonly HashSet<string> OggExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ogg", ".oga", ".opus" };

    public void MapEndpoints(IEndpointRouteBuilder endpoints)
    {
        ArgumentNullException.ThrowIfNull(endpoints);
        endpoints.MapCallsEndpoints();
        MeshDirectCallSignalBroker.MapEndpoints(endpoints);
        endpoints.MapPost("/ai/transcriptions", async http =>
        {
            var result = await TranscribeAsync(
                http,
                http.RequestServices.GetRequiredService<IVoiceClients>(),
                http.RequestServices.GetService<IAudioConverter>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapPost("/ai/speech", async (
            HttpContext http,
            IVoiceClients clients,
            ILogger<TalkEvent> logger,
            CancellationToken ct) =>
        {
            var result = await SpeechEndpoint.HandleAsync(
                http,
                clients,
                ct,
                logger).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.MapPost("/ai/talk/ticket", async http =>
        {
            var result = await TalkEndpoint.MintTicketAsync(
                http,
                http.RequestServices.GetRequiredService<TalkTicketStore>(),
                http.RequestAborted).ConfigureAwait(false);
            await result.ExecuteAsync(http).ConfigureAwait(false);
        });
        endpoints.Map("/ai/talk", (
            HttpContext http,
            INeuronProxies brain,
            IVoiceClients voice,
            IIntoChatOSBrains brains,
            ILoggerFactory loggerFactory,
            CancellationToken ct) => TalkEndpoint.Run(
            http,
            brain,
            voice,
            brains,
            ct,
            loggerFactory))
            .AllowAnonymous()
            .WithMetadata(IntoChat.OS.Host.Http.OptionalSessionMetadata.Instance);
    }

    private static async Task<IResult> TranscribeAsync(
        HttpContext http,
        IVoiceClients clients,
        IAudioConverter? audioConverter,
        CancellationToken ct)
    {
        if (AIModule.StampedCaller(http) is not { } caller)
        {
            return Results.Unauthorized();
        }

        if (!caller.IsPersonInPerson(caller.Brain) || GuestSurface.Is(caller) || !BrainScope.IsValidId(caller.Brain.Value))
        {
            return Results.StatusCode(StatusCodes.Status403Forbidden);
        }

        byte[] audioBytes;
        string mediaType;
        string fileName;
        try
        {
            (audioBytes, mediaType, fileName) = await ReadAudioUploadAsync(http.Request, ct).ConfigureAwait(false);
        }
        catch (ArgumentException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (InvalidDataException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }

        var voice = await clients.Hear(caller.Brain.Value, ct).ConfigureAwait(false);
        if (voice.Client is null)
        {
            return Results.Problem(
                voice.Unavailable ?? "Speech recognition is unavailable.",
                statusCode: StatusCodes.Status503ServiceUnavailable);
        }

        using var client = voice.Client;
        string? tempInput = null;
        string? tempWav = null;
        try
        {
            Stream audioStream;
            if (IsOggOrOpus(fileName, mediaType) && audioConverter is not null)
            {
                var ext = Path.GetExtension(fileName);
                if (string.IsNullOrWhiteSpace(ext)) { ext = ".ogg"; }
                tempInput = Path.Combine(Path.GetTempPath(), $"db_voice_{Guid.NewGuid():N}{ext}");
                await File.WriteAllBytesAsync(tempInput, audioBytes, ct).ConfigureAwait(false);
                tempWav = audioConverter.ConvertToWav(tempInput);
                audioStream = File.OpenRead(tempWav);
            }
            else
            {
                audioStream = new MemoryStream(audioBytes, writable: false);
            }

            await using (audioStream.ConfigureAwait(false))
            {
                var speechOptions = new SpeechToTextOptions { ModelId = voice.Model?.Value };
                var response = await client.GetTextAsync(audioStream, speechOptions, ct).ConfigureAwait(false);
                var text = response.Text?.Trim() ?? string.Empty;
                if (text.Length > 1_000_000)
                {
                    return Results.Problem("Transcription exceeds the response limit.", statusCode: StatusCodes.Status409Conflict);
                }

                var model = !string.IsNullOrWhiteSpace(response.ModelId)
                    ? response.ModelId
                    : voice.Model?.Value ?? string.Empty;
                return Results.Json(new TranscriptionResponse(text, model), TalkJson.Default.TranscriptionResponse);
            }
        }
        catch (NotSupportedException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status503ServiceUnavailable);
        }
        catch (ArgumentException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status400BadRequest);
        }
        catch (UnauthorizedAccessException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status403Forbidden);
        }
        catch (InvalidOperationException error)
        {
            return Results.Problem(error.Message, statusCode: StatusCodes.Status409Conflict);
        }
        finally
        {
            if (tempWav is not null && File.Exists(tempWav)) { File.Delete(tempWav); }
            if (tempInput is not null && File.Exists(tempInput)) { File.Delete(tempInput); }
        }
    }

    private static bool IsOggOrOpus(string fileName, string mediaType)
        => OggExtensions.Contains(Path.GetExtension(fileName))
            || string.Equals(mediaType, "audio/ogg", StringComparison.OrdinalIgnoreCase)
            || string.Equals(mediaType, "audio/opus", StringComparison.OrdinalIgnoreCase);

    private static async Task<(byte[] Bytes, string MediaType, string FileName)> ReadAudioUploadAsync(
        HttpRequest request,
        CancellationToken ct)
    {
        if (request.HasFormContentType)
        {
            var form = await request.ReadFormAsync(ct).ConfigureAwait(false);
            var file = form.Files.GetFile("file") ?? form.Files.FirstOrDefault();
            if (file is null || file.Length == 0)
            {
                throw new ArgumentException("Audio payload must contain between 1 byte and 8 MiB.");
            }
            if (file.Length > MediaNeuron.MaxPayloadBytes)
            {
                throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
            }

            var formFileName = string.IsNullOrWhiteSpace(file.FileName) ? "voice.wav" : file.FileName.Trim();
            ValidateFileName(formFileName);
            await using var stream = file.OpenReadStream();
            var bytes = await ReadBoundedBytesAsync(stream, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false);
            var mediaType = NormalizeMediaType(file.ContentType);
            return (bytes, mediaType, formFileName);
        }

        var rawFileName = request.Query.TryGetValue("fileName", out var fileNameValues)
            && !string.IsNullOrWhiteSpace(fileNameValues.FirstOrDefault())
            ? fileNameValues.First()!.Trim()
            : "voice.wav";
        ValidateFileName(rawFileName);
        var rawBytes = await ReadBoundedBytesAsync(request.Body, MediaNeuron.MaxPayloadBytes, ct).ConfigureAwait(false);
        return (rawBytes, NormalizeMediaType(request.ContentType), rawFileName);
    }

    private static void ValidateFileName(string fileName)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(fileName);
        if (fileName.Length > 255 || fileName.IndexOfAny(['/', '\\']) >= 0)
        {
            throw new ArgumentException("Supply a filename without a path.");
        }
    }

    private static string NormalizeMediaType(string? contentType)
    {
        if (string.IsNullOrWhiteSpace(contentType))
        {
            return "audio/wav";
        }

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
            if (read == 0)
            {
                break;
            }

            total += read;
            if (total > maxBytes)
            {
                throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
            }

            ms.Write(buffer, 0, read);
        }

        if (total == 0)
        {
            throw new ArgumentException("Media must contain between 1 byte and 8 MiB.");
        }

        return ms.ToArray();
    }
}
