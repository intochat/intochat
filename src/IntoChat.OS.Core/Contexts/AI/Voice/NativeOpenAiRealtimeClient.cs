#pragma warning disable MEAI001, OPENAI001, OPENAI002
using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using OpenAI.Realtime;
using RealtimeSessionOptions = Microsoft.Extensions.AI.RealtimeSessionOptions;

namespace IntoChat.OS.Modules.AI.Voice;

/// <summary>
/// Richer control command contract for <see cref="IRealtimeClientSession"/> implementations
/// supporting active response cancellation and exact played-audio item truncation on barge-in.
/// </summary>
internal interface IInterruptibleRealtimeSession
{
    Task InterruptAndTruncateAsync(string? interruptedItemId, int playedAudioMs, CancellationToken ct);
}

/// <summary>
/// Native <see cref="OpenAI.Realtime.RealtimeClient"/> adapter implementing <see cref="IRealtimeClient"/>
/// directly over <see cref="RealtimeSessionClient"/> so OpenAI and Azure AI Foundry voice sessions get:
/// <list type="bullet">
/// <item>Official OpenAI <c>semantic_vad</c> turn detection (eliminates premature pause cutoffs &amp; long silence delays)</item>
/// <item>Live <see cref="RealtimeServerUpdateInputAudioBufferSpeechStarted"/> vocal barge-in events (dropped by MEAI 11.0.1)</item>
/// <item>True <c>response.cancel</c>, <c>output_audio_buffer.clear</c>, and <c>conversation.item.truncate</c> at exact played ms</item>
/// <item>Pinned ISO-639-1 <c>input_audio_transcription.language</c> so Whisper never drifts into Spanish or Finnish</item>
/// </list>
/// </summary>
internal sealed class NativeOpenAiRealtimeClient : IRealtimeClient
{
    private readonly RealtimeClient _client;
    private readonly string _modelId;
    private readonly ILogger _logger;

    public NativeOpenAiRealtimeClient(string apiKey, string modelId, ILogger? logger = null)
        : this(new RealtimeClient(apiKey), modelId, logger)
    {
    }

    public NativeOpenAiRealtimeClient(RealtimeClient client, string modelId, ILogger? logger = null)
    {
        ArgumentNullException.ThrowIfNull(client);
        ArgumentException.ThrowIfNullOrWhiteSpace(modelId);
        _client = client;
        _modelId = modelId.Trim();
        _logger = logger ?? NullLogger.Instance;
    }

    public async Task<IRealtimeClientSession> CreateSessionAsync(
        RealtimeSessionOptions? options = null,
        CancellationToken cancellationToken = default)
    {
        var model = !string.IsNullOrWhiteSpace(options?.Model) ? options.Model.Trim() : _modelId;
        var sessionClient = await _client
            .StartConversationSessionAsync(model, options: null, cancellationToken)
            .ConfigureAwait(false);
        try
        {
            var session = new NativeOpenAiRealtimeSession(sessionClient, options, _logger);
            if (options is not null)
            {
                await session.ConfigureAsync(options, cancellationToken).ConfigureAwait(false);
            }

            return session;
        }
        catch
        {
            sessionClient.Dispose();
            throw;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType.IsInstanceOfType(this)) { return this; }
        if (serviceType.IsInstanceOfType(_client)) { return _client; }
        return null;
    }

    public void Dispose() { }
}

internal sealed class NativeOpenAiRealtimeSession(
    RealtimeSessionClient sessionClient,
    RealtimeSessionOptions? options,
    ILogger logger) : IRealtimeClientSession, IInterruptibleRealtimeSession
{
    private int _disposed;

    public RealtimeSessionOptions? Options => options;

    internal Task ConfigureAsync(RealtimeSessionOptions sessionOptions, CancellationToken ct)
    {
        var nativeOptions = BuildNativeSessionOptions(sessionOptions);
        return sessionClient.ConfigureConversationSessionAsync(nativeOptions, ct);
    }

    internal static RealtimeConversationSessionOptions BuildNativeSessionOptions(RealtimeSessionOptions sessionOptions)
    {
        var inputRate = sessionOptions.InputAudioFormat?.SampleRate is > 0 and var inRate ? inRate : 24_000;
        var outputRate = sessionOptions.OutputAudioFormat?.SampleRate is > 0 and var outRate ? outRate : 24_000;

        var inputAudio = new RealtimeConversationSessionInputAudioOptions
        {
            AudioFormat = new RealtimePcmAudioFormat { Rate = inputRate },
        };

        if (sessionOptions.VoiceActivityDetection is { Enabled: false })
        {
            inputAudio.DisableTurnDetection();
        }
        else
        {
            var allowInterrupt = sessionOptions.VoiceActivityDetection?.AllowInterruption ?? true;
            inputAudio.TurnDetection = new RealtimeSemanticVadTurnDetection
            {
                EagernessLevel = RealtimeSemanticVadEagernessLevel.Auto,
                CreateResponseEnabled = true,
                InterruptResponseEnabled = allowInterrupt,
            };
        }

        if (sessionOptions.TranscriptionOptions is { } transcription)
        {
            inputAudio.AudioTranscriptionOptions = new RealtimeAudioTranscriptionOptions
            {
                Model = string.IsNullOrWhiteSpace(transcription.ModelId) ? "gpt-4o-mini-transcribe" : transcription.ModelId,
                Language = string.IsNullOrWhiteSpace(transcription.SpeechLanguage) ? null : transcription.SpeechLanguage,
                Prompt = string.IsNullOrWhiteSpace(transcription.Prompt) ? null : transcription.Prompt,
            };
        }

        var outputAudio = new RealtimeConversationSessionOutputAudioOptions
        {
            AudioFormat = new RealtimePcmAudioFormat { Rate = outputRate },
            Voice = string.IsNullOrWhiteSpace(sessionOptions.Voice) ? null : new RealtimeVoice(sessionOptions.Voice),
        };

        var native = new RealtimeConversationSessionOptions
        {
            Instructions = string.IsNullOrWhiteSpace(sessionOptions.Instructions) ? null : sessionOptions.Instructions,
            AudioOptions = new RealtimeConversationSessionAudioOptions
            {
                InputAudioOptions = inputAudio,
                OutputAudioOptions = outputAudio,
            },
        };

        if (sessionOptions.Tools is { Count: > 0 } tools)
        {
            foreach (var fn in tools.OfType<AIFunctionDeclaration>())
            {
                native.Tools.Add(fn.AsOpenAIRealtimeFunctionTool());
            }
        }

        return native;
    }

    public async Task InterruptAndTruncateAsync(string? interruptedItemId, int playedAudioMs, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        try
        {
            await sessionClient.CancelResponseAsync(ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "OpenAI Realtime CancelResponseAsync notice during barge-in.");
        }

        try
        {
            await sessionClient.SendCommandAsync(new RealtimeClientCommandOutputAudioBufferClear(), ct).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "OpenAI Realtime OutputAudioBufferClear notice during barge-in.");
        }

        if (!string.IsNullOrWhiteSpace(interruptedItemId))
        {
            try
            {
                var safeDuration = TimeSpan.FromMilliseconds(Math.Max(0, playedAudioMs));
                await sessionClient
                    .TruncateItemAsync(interruptedItemId, contentPartIndex: 0, safeDuration, ct)
                    .ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                logger.LogDebug(ex, "OpenAI Realtime TruncateItemAsync notice for item {ItemId}.", interruptedItemId);
            }
        }
    }

    public async Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Volatile.Read(ref _disposed) != 0)
        {
            return;
        }

        switch (message)
        {
            case SessionUpdateRealtimeClientMessage update when update.Options is not null:
                await ConfigureAsync(update.Options, cancellationToken).ConfigureAwait(false);
                return;

            case InputAudioBufferAppendRealtimeClientMessage append when !append.Content.Data.IsEmpty:
                await sessionClient
                    .SendInputAudioAsync(BinaryData.FromBytes(append.Content.Data), cancellationToken)
                    .ConfigureAwait(false);
                return;

            case InputAudioBufferCommitRealtimeClientMessage:
                await sessionClient.CommitPendingAudioAsync(cancellationToken).ConfigureAwait(false);
                return;

            case CreateResponseRealtimeClientMessage:
                await sessionClient.StartResponseAsync(cancellationToken).ConfigureAwait(false);
                return;

            case CreateConversationItemRealtimeClientMessage createItem when createItem.Item?.Contents is { Count: > 0 } contents:
                var toolResults = contents.OfType<FunctionResultContent>().ToArray();
                foreach (var result in toolResults)
                {
                    var callId = result.CallId ?? string.Empty;
                    var output = result.Result?.ToString() ?? string.Empty;
                    await sessionClient
                        .AddItemAsync(RealtimeItem.CreateFunctionCallOutputItem(callId, output), cancellationToken)
                        .ConfigureAwait(false);
                }

                var textParts = contents
                    .OfType<TextContent>()
                    .Select(static c => c.Text?.Trim())
                    .Where(static t => !string.IsNullOrWhiteSpace(t))
                    .ToArray();
                if (textParts.Length > 0)
                {
                    var combined = string.Join(" ", textParts);
                    var item = createItem.Item.Role == ChatRole.System
                        ? RealtimeItem.CreateSystemMessageItem(combined)
                        : RealtimeItem.CreateUserMessageItem(combined);
                    await sessionClient.AddItemAsync(item, cancellationToken).ConfigureAwait(false);
                }

                foreach (var media in contents.OfType<DataContent>())
                {
                    if (!media.Data.IsEmpty
                        && !string.IsNullOrWhiteSpace(media.MediaType)
                        && media.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
                    {
                        var dataUri = new Uri($"data:{media.MediaType};base64,{Convert.ToBase64String(media.Data.Span)}");
                        var imagePart = new RealtimeInputImageMessageContentPart(dataUri);
                        var imageItem = RealtimeItem.CreateUserMessageItem([imagePart]);
                        await sessionClient.AddItemAsync(imageItem, cancellationToken).ConfigureAwait(false);
                    }
                }
                return;

            case RealtimeClientMessage { RawRepresentation: RealtimeClientCommand rawCommand }:
                await sessionClient.SendCommandAsync(rawCommand, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync(
        [EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in sessionClient.ReceiveUpdatesAsync(cancellationToken).ConfigureAwait(false))
        {
            if (MapServerUpdate(update) is { } mapped)
            {
                yield return mapped;
            }
        }
    }

    internal static RealtimeServerMessage? MapServerUpdate(RealtimeServerUpdate update)
    {
        switch (update)
        {
            case RealtimeServerUpdateInputAudioBufferSpeechStarted started:
                return new RealtimeServerMessage
                {
                    Type = VoiceRealtimeMessageTypes.Interrupted,
                    MessageId = started.EventId,
                    RawRepresentation = started,
                };

            case RealtimeServerUpdateConversationItemInputAudioTranscriptionDelta inputDelta
                when !string.IsNullOrEmpty(inputDelta.Delta):
                return new InputAudioTranscriptionRealtimeServerMessage(
                    RealtimeServerMessageType.InputAudioTranscriptionDelta)
                {
                    MessageId = inputDelta.EventId,
                    ItemId = inputDelta.ItemId,
                    Transcription = inputDelta.Delta,
                    RawRepresentation = inputDelta,
                };

            case RealtimeServerUpdateConversationItemInputAudioTranscriptionCompleted inputDone
                when !string.IsNullOrWhiteSpace(inputDone.Transcript):
                return new InputAudioTranscriptionRealtimeServerMessage(
                    RealtimeServerMessageType.InputAudioTranscriptionCompleted)
                {
                    MessageId = inputDone.EventId,
                    ItemId = inputDone.ItemId,
                    Transcription = inputDone.Transcript.Trim(),
                    RawRepresentation = inputDone,
                };

            case RealtimeServerUpdateResponseOutputAudioDelta audioDelta
                when audioDelta.Delta is { } bytes && bytes.ToMemory().Length > 0:
                return new OutputTextAudioRealtimeServerMessage(
                    RealtimeServerMessageType.OutputAudioDelta)
                {
                    MessageId = audioDelta.EventId,
                    ResponseId = audioDelta.ResponseId,
                    ItemId = audioDelta.ItemId,
                    OutputIndex = audioDelta.OutputIndex,
                    ContentIndex = audioDelta.ContentIndex,
                    Audio = Convert.ToBase64String(bytes.ToMemory().Span),
                    RawRepresentation = audioDelta,
                };

            case RealtimeServerUpdateResponseOutputAudioTranscriptDelta transcriptDelta
                when !string.IsNullOrEmpty(transcriptDelta.Delta):
                return new OutputTextAudioRealtimeServerMessage(
                    RealtimeServerMessageType.OutputAudioTranscriptionDelta)
                {
                    MessageId = transcriptDelta.EventId,
                    ResponseId = transcriptDelta.ResponseId,
                    ItemId = transcriptDelta.ItemId,
                    OutputIndex = transcriptDelta.OutputIndex,
                    ContentIndex = transcriptDelta.ContentIndex,
                    Text = transcriptDelta.Delta,
                    RawRepresentation = transcriptDelta,
                };

            case RealtimeServerUpdateResponseOutputTextDelta textDelta
                when !string.IsNullOrEmpty(textDelta.Delta):
                return new OutputTextAudioRealtimeServerMessage(
                    RealtimeServerMessageType.OutputTextDelta)
                {
                    MessageId = textDelta.EventId,
                    ResponseId = textDelta.ResponseId,
                    ItemId = textDelta.ItemId,
                    OutputIndex = textDelta.OutputIndex,
                    ContentIndex = textDelta.ContentIndex,
                    Text = textDelta.Delta,
                    RawRepresentation = textDelta,
                };

            case RealtimeServerUpdateResponseOutputItemDone itemDone
                when itemDone.Item is RealtimeFunctionCallItem fnItem
                    && !string.IsNullOrWhiteSpace(fnItem.FunctionName):
                return new ResponseOutputItemRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseOutputItemDone)
                {
                    MessageId = itemDone.EventId,
                    ResponseId = itemDone.ResponseId,
                    OutputIndex = itemDone.OutputIndex,
                    Item = new RealtimeConversationItem(
                        [new FunctionCallContent(fnItem.CallId ?? fnItem.Id ?? string.Empty, fnItem.FunctionName, ParseToolArguments(fnItem.FunctionArguments))],
                        id: fnItem.Id),
                    RawRepresentation = itemDone,
                };

            case RealtimeServerUpdateResponseDone responseDone:
                var status = MapResponseStatus(responseDone.Response?.Status);
                var items = new List<RealtimeConversationItem>();
                if (responseDone.Response?.OutputItems is { Count: > 0 } outputItems)
                {
                    foreach (var fn in outputItems.OfType<RealtimeFunctionCallItem>())
                    {
                        if (!string.IsNullOrWhiteSpace(fn.FunctionName))
                        {
                            items.Add(new RealtimeConversationItem(
                                [new FunctionCallContent(fn.CallId ?? fn.Id ?? string.Empty, fn.FunctionName, ParseToolArguments(fn.FunctionArguments))],
                                id: fn.Id));
                        }
                    }
                }

                return new ResponseCreatedRealtimeServerMessage(
                    RealtimeServerMessageType.ResponseDone)
                {
                    MessageId = responseDone.EventId,
                    ResponseId = responseDone.Response?.Id,
                    Status = status,
                    Items = items,
                    RawRepresentation = responseDone,
                };

            case RealtimeServerUpdateError err:
                var code = err.Error?.Code;
                if (string.Equals(code, "response_cancel_not_active", StringComparison.OrdinalIgnoreCase)
                    || string.Equals(code, "invalid_value", StringComparison.OrdinalIgnoreCase)
                        && (err.Error?.Message?.Contains("already shorter than", StringComparison.OrdinalIgnoreCase) == true))
                {
                    // Benign race when user barges in right as a response completes or before audio played.
                    return null;
                }

                return new ErrorRealtimeServerMessage
                {
                    Type = RealtimeServerMessageType.Error,
                    MessageId = err.EventId,
                    Error = new ErrorContent(err.Error?.Message ?? "Realtime voice session error.")
                    {
                        ErrorCode = err.Error?.Code,
                    },
                    RawRepresentation = err,
                };

            default:
                return null;
        }
    }

    private static string? MapResponseStatus(OpenAI.Realtime.RealtimeResponseStatus? status)
    {
        if (status is null) { return null; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Completed) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Completed; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Cancelled) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Cancelled; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Failed) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Failed; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Incomplete) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Incomplete; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.InProgress) { return "in_progress"; }
        return null;
    }

    private static Dictionary<string, object?>? ParseToolArguments(BinaryData? rawArgs)
    {
        if (rawArgs is null || rawArgs.ToMemory().IsEmpty)
        {
            return null;
        }

        try
        {
            using var doc = JsonDocument.Parse(rawArgs.ToMemory());
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
            {
                return null;
            }

            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
            {
                dict[prop.Name] = prop.Value.Clone();
            }

            return dict;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType.IsInstanceOfType(this)) { return this; }
        if (serviceType.IsInstanceOfType(sessionClient)) { return sessionClient; }
        return null;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0)
        {
            sessionClient.Dispose();
        }

        return ValueTask.CompletedTask;
    }
}
