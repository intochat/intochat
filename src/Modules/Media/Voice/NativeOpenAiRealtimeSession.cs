using System.Runtime.CompilerServices;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;
using OpenAI.Realtime;
using RealtimeSessionOptions = Microsoft.Extensions.AI.RealtimeSessionOptions;

namespace IntoChat.OS.Modules.AI.Voice;

internal sealed class NativeOpenAiRealtimeSession(
    RealtimeSessionClient sessionClient,
    RealtimeSessionOptions? options,
    ILogger? logger) : IRealtimeClientSession, IInterruptibleRealtimeSession
{
    private int _disposed;

    public RealtimeSessionOptions? Options => options;

    internal Task ConfigureAsync(RealtimeSessionOptions sessionOptions, CancellationToken ct)
        => sessionClient.ConfigureConversationSessionAsync(BuildNativeSessionOptions(sessionOptions), ct);

    internal static RealtimeConversationSessionOptions BuildNativeSessionOptions(RealtimeSessionOptions sessionOptions)
    {
        var inputAudio = BuildInputAudioOptions(sessionOptions);
        var outputRate = sessionOptions.OutputAudioFormat?.SampleRate is > 0 and var outRate ? outRate : 24_000;
        var native = new RealtimeConversationSessionOptions
        {
            Instructions = string.IsNullOrWhiteSpace(sessionOptions.Instructions) ? null : sessionOptions.Instructions,
            AudioOptions = new RealtimeConversationSessionAudioOptions
            {
                InputAudioOptions = inputAudio,
                OutputAudioOptions = new RealtimeConversationSessionOutputAudioOptions
                {
                    AudioFormat = new RealtimePcmAudioFormat { Rate = outputRate },
                    Voice = string.IsNullOrWhiteSpace(sessionOptions.Voice) ? null : new RealtimeVoice(sessionOptions.Voice),
                },
            },
        };

        if (sessionOptions.Tools is { Count: > 0 } tools)
        {
            foreach (var fn in tools.OfType<AIFunctionDeclaration>()) { native.Tools.Add(fn.AsOpenAIRealtimeFunctionTool()); }
        }
        return native;
    }

    private static RealtimeConversationSessionInputAudioOptions BuildInputAudioOptions(RealtimeSessionOptions sessionOptions)
    {
        var inputRate = sessionOptions.InputAudioFormat?.SampleRate is > 0 and var inRate ? inRate : 24_000;
        var inputAudio = new RealtimeConversationSessionInputAudioOptions { AudioFormat = new RealtimePcmAudioFormat { Rate = inputRate } };
        if (sessionOptions.VoiceActivityDetection is { Enabled: false }) { inputAudio.DisableTurnDetection(); }
        else
        {
            inputAudio.TurnDetection = new RealtimeSemanticVadTurnDetection
            {
                EagernessLevel = RealtimeSemanticVadEagernessLevel.Auto,
                CreateResponseEnabled = true,
                InterruptResponseEnabled = sessionOptions.VoiceActivityDetection?.AllowInterruption ?? true,
            };
        }

        if (sessionOptions.TranscriptionOptions is { } t)
        {
            inputAudio.AudioTranscriptionOptions = new RealtimeAudioTranscriptionOptions
            {
                Model = string.IsNullOrWhiteSpace(t.ModelId) ? "gpt-4o-mini-transcribe" : t.ModelId,
                Language = string.IsNullOrWhiteSpace(t.SpeechLanguage) ? null : t.SpeechLanguage,
                Prompt = string.IsNullOrWhiteSpace(t.Prompt) ? null : t.Prompt,
            };
        }
        return inputAudio;
    }

    public async Task InterruptAndTruncateAsync(string? interruptedItemId, int playedAudioMs, CancellationToken ct)
    {
        if (Volatile.Read(ref _disposed) != 0) { return; }
        await TryRunBargeInStepAsync(() => sessionClient.CancelResponseAsync(ct), "CancelResponseAsync").ConfigureAwait(false);
        await TryRunBargeInStepAsync(() => sessionClient.SendCommandAsync(new RealtimeClientCommandOutputAudioBufferClear(), ct), "OutputAudioBufferClear").ConfigureAwait(false);
        if (!string.IsNullOrWhiteSpace(interruptedItemId))
        {
            await TryRunBargeInStepAsync(
                () => sessionClient.TruncateItemAsync(interruptedItemId, 0, TimeSpan.FromMilliseconds(Math.Max(0, playedAudioMs)), ct),
                "TruncateItemAsync").ConfigureAwait(false);
        }
    }

    private async Task TryRunBargeInStepAsync(Func<Task> action, string step)
    {
        try { await action().ConfigureAwait(false); }
        catch (Exception ex) when (ex is not OperationCanceledException) { logger?.LogDebug(ex, "OpenAI Realtime {Step} notice during barge-in.", step); }
    }

    public async Task SendAsync(RealtimeClientMessage message, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(message);
        if (Volatile.Read(ref _disposed) != 0) { return; }

        switch (message)
        {
            case SessionUpdateRealtimeClientMessage update when update.Options is not null:
                await ConfigureAsync(update.Options, cancellationToken).ConfigureAwait(false);
                return;
            case InputAudioBufferAppendRealtimeClientMessage append when !append.Content.Data.IsEmpty:
                await sessionClient.SendInputAudioAsync(BinaryData.FromBytes(append.Content.Data), cancellationToken).ConfigureAwait(false);
                return;
            case InputAudioBufferCommitRealtimeClientMessage:
                await sessionClient.CommitPendingAudioAsync(cancellationToken).ConfigureAwait(false);
                return;
            case CreateResponseRealtimeClientMessage:
                await sessionClient.StartResponseAsync(cancellationToken).ConfigureAwait(false);
                return;
            case CreateConversationItemRealtimeClientMessage createItem when createItem.Item?.Contents is { Count: > 0 } contents:
                await SendConversationItemAsync(createItem.Item, contents, cancellationToken).ConfigureAwait(false);
                return;
            case RealtimeClientMessage { RawRepresentation: RealtimeClientCommand rawCommand }:
                await sessionClient.SendCommandAsync(rawCommand, cancellationToken).ConfigureAwait(false);
                return;
        }
    }

    private async Task SendConversationItemAsync(RealtimeConversationItem itemModel, IList<AIContent> contents, CancellationToken ct)
    {
        foreach (var result in contents.OfType<FunctionResultContent>())
        {
            await sessionClient.AddItemAsync(RealtimeItem.CreateFunctionCallOutputItem(result.CallId ?? string.Empty, result.Result?.ToString() ?? string.Empty), ct).ConfigureAwait(false);
        }

        var textParts = contents.OfType<TextContent>().Select(static c => c.Text?.Trim()).Where(static t => !string.IsNullOrWhiteSpace(t)).ToArray();
        if (textParts.Length > 0)
        {
            var combined = string.Join(" ", textParts);
            var item = itemModel.Role == ChatRole.System ? RealtimeItem.CreateSystemMessageItem(combined) : RealtimeItem.CreateUserMessageItem(combined);
            await sessionClient.AddItemAsync(item, ct).ConfigureAwait(false);
        }

        foreach (var media in contents.OfType<DataContent>())
        {
            if (!media.Data.IsEmpty && !string.IsNullOrWhiteSpace(media.MediaType) && media.MediaType.StartsWith("image/", StringComparison.OrdinalIgnoreCase))
            {
                var imagePart = new RealtimeInputImageMessageContentPart(new Uri($"data:{media.MediaType};base64,{Convert.ToBase64String(media.Data.Span)}"));
                await sessionClient.AddItemAsync(RealtimeItem.CreateUserMessageItem([imagePart]), ct).ConfigureAwait(false);
            }
        }
    }

    public async IAsyncEnumerable<RealtimeServerMessage> GetStreamingResponseAsync([EnumeratorCancellation] CancellationToken cancellationToken = default)
    {
        await foreach (var update in sessionClient.ReceiveUpdatesAsync(cancellationToken).ConfigureAwait(false))
        {
            if (MapServerUpdate(update) is { } mapped) { yield return mapped; }
        }
    }

    internal static RealtimeServerMessage? MapServerUpdate(RealtimeServerUpdate update) => update switch
    {
        RealtimeServerUpdateInputAudioBufferSpeechStarted started => new RealtimeServerMessage { Type = VoiceRealtimeMessageTypes.Interrupted, MessageId = started.EventId, RawRepresentation = started },
        RealtimeServerUpdateConversationItemInputAudioTranscriptionDelta id when !string.IsNullOrEmpty(id.Delta) => new InputAudioTranscriptionRealtimeServerMessage(RealtimeServerMessageType.InputAudioTranscriptionDelta) { MessageId = id.EventId, ItemId = id.ItemId, Transcription = id.Delta, RawRepresentation = id },
        RealtimeServerUpdateConversationItemInputAudioTranscriptionCompleted ic when !string.IsNullOrWhiteSpace(ic.Transcript) => new InputAudioTranscriptionRealtimeServerMessage(RealtimeServerMessageType.InputAudioTranscriptionCompleted) { MessageId = ic.EventId, ItemId = ic.ItemId, Transcription = ic.Transcript.Trim(), RawRepresentation = ic },
        RealtimeServerUpdateResponseOutputAudioDelta ad when ad.Delta is { } bytes && bytes.ToMemory().Length > 0 => new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioDelta) { MessageId = ad.EventId, ResponseId = ad.ResponseId, ItemId = ad.ItemId, OutputIndex = ad.OutputIndex, ContentIndex = ad.ContentIndex, Audio = Convert.ToBase64String(bytes.ToMemory().Span), RawRepresentation = ad },
        RealtimeServerUpdateResponseOutputAudioTranscriptDelta td when !string.IsNullOrEmpty(td.Delta) => new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputAudioTranscriptionDelta) { MessageId = td.EventId, ResponseId = td.ResponseId, ItemId = td.ItemId, OutputIndex = td.OutputIndex, ContentIndex = td.ContentIndex, Text = td.Delta, RawRepresentation = td },
        RealtimeServerUpdateResponseOutputTextDelta tx when !string.IsNullOrEmpty(tx.Delta) => new OutputTextAudioRealtimeServerMessage(RealtimeServerMessageType.OutputTextDelta) { MessageId = tx.EventId, ResponseId = tx.ResponseId, ItemId = tx.ItemId, OutputIndex = tx.OutputIndex, ContentIndex = tx.ContentIndex, Text = tx.Delta, RawRepresentation = tx },
        RealtimeServerUpdateResponseOutputItemDone itemDone when itemDone.Item is RealtimeFunctionCallItem fn && !string.IsNullOrWhiteSpace(fn.FunctionName) => new ResponseOutputItemRealtimeServerMessage(RealtimeServerMessageType.ResponseOutputItemDone) { MessageId = itemDone.EventId, ResponseId = itemDone.ResponseId, OutputIndex = itemDone.OutputIndex, Item = new RealtimeConversationItem([new FunctionCallContent(fn.CallId ?? fn.Id ?? string.Empty, fn.FunctionName, ParseToolArguments(fn.FunctionArguments))], id: fn.Id), RawRepresentation = itemDone },
        RealtimeServerUpdateResponseDone responseDone => MapResponseDone(responseDone),
        RealtimeServerUpdateError err => MapError(err),
        _ => null,
    };

    private static ResponseCreatedRealtimeServerMessage MapResponseDone(RealtimeServerUpdateResponseDone responseDone)
    {
        var items = new List<RealtimeConversationItem>();
        foreach (var fn in responseDone.Response?.OutputItems?.OfType<RealtimeFunctionCallItem>() ?? [])
        {
            if (!string.IsNullOrWhiteSpace(fn.FunctionName))
            {
                items.Add(new RealtimeConversationItem([new FunctionCallContent(fn.CallId ?? fn.Id ?? string.Empty, fn.FunctionName, ParseToolArguments(fn.FunctionArguments))], id: fn.Id));
            }
        }
        return new ResponseCreatedRealtimeServerMessage(RealtimeServerMessageType.ResponseDone)
        {
            MessageId = responseDone.EventId,
            ResponseId = responseDone.Response?.Id,
            Status = MapResponseStatus(responseDone.Response?.Status),
            Items = items,
            RawRepresentation = responseDone,
        };
    }

    private static ErrorRealtimeServerMessage? MapError(RealtimeServerUpdateError err)
    {
        var code = err.Error?.Code;
        if (string.Equals(code, "response_cancel_not_active", StringComparison.OrdinalIgnoreCase)
            || (string.Equals(code, "invalid_value", StringComparison.OrdinalIgnoreCase)
                && err.Error?.Message?.Contains("already shorter than", StringComparison.OrdinalIgnoreCase) == true))
        {
            return null;
        }
        return new ErrorRealtimeServerMessage
        {
            Type = RealtimeServerMessageType.Error,
            MessageId = err.EventId,
            Error = new ErrorContent(err.Error?.Message ?? "Realtime voice session error.") { ErrorCode = code },
            RawRepresentation = err,
        };
    }

    private static string? MapResponseStatus(OpenAI.Realtime.RealtimeResponseStatus? status)
    {
        if (status is null) { return null; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Completed) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Completed; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Cancelled) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Cancelled; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Failed) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Failed; }
        if (status == OpenAI.Realtime.RealtimeResponseStatus.Incomplete) { return global::Microsoft.Extensions.AI.RealtimeResponseStatus.Incomplete; }
        return status == OpenAI.Realtime.RealtimeResponseStatus.InProgress ? "in_progress" : null;
    }

    private static Dictionary<string, object?>? ParseToolArguments(BinaryData? rawArgs)
    {
        if (rawArgs is null || rawArgs.ToMemory().IsEmpty) { return null; }
        try
        {
            using var doc = JsonDocument.Parse(rawArgs.ToMemory());
            if (doc.RootElement.ValueKind != JsonValueKind.Object) { return null; }
            var dict = new Dictionary<string, object?>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject()) { dict[prop.Name] = prop.Value.Clone(); }
            return dict;
        }
        catch (JsonException) { return null; }
    }

    public object? GetService(Type serviceType, object? serviceKey = null)
    {
        ArgumentNullException.ThrowIfNull(serviceType);
        if (serviceKey is not null) { return null; }
        if (serviceType.IsInstanceOfType(this)) { return this; }
        return serviceType.IsInstanceOfType(sessionClient) ? sessionClient : null;
    }

    public ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) == 0) { sessionClient.Dispose(); }
        return ValueTask.CompletedTask;
    }
}
