using IntoChat.OS.Modules.AI.Calls.Application;
using IntoChat.OS.Modules.AI.Calls.Domain;
using IntoChat.OS.Modules.AI.Voice;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.AI.Calls.Infrastructure;

internal interface ICallEventSink
{
    Task PublishStateAsync(string state, CancellationToken ct);
    Task PublishToolAsync(string callId, string name, string status, string? label, CancellationToken ct);
    Task PublishErrorAsync(string message, CancellationToken ct);
    Task PublishCapabilitiesAsync(bool answer, bool captions, string? answerReason, CancellationToken ct);
}

internal sealed class RealtimeVoiceTurnEngine(
    CallId roomId,
    string agentIdentity,
    string agentDisplayName,
    IConversation conversation,
    TalkVoice talk,
    IRealtimeClientSession session,
    ICallAudioOutput audioOutput,
    ICallEventSink eventSink,
    ICallTranscriptWriter transcripts,
    TalkToolDispatcher tools,
    CallRecord callRecord,
    TimeProvider clock,
    ILogger logger,
    Func<string?>? lastUtterance = null,
    Func<string, string, Task>? onAssistantReplyFinalAsync = null,
    ConversationFloor? floor = null)
{
    private readonly VoiceSessionTurnCoordinator _coordinator = new(
        session,
        conversation,
        talk,
        audioOutput,
        eventSink,
        tools,
        callRecord,
        clock,
        logger,
        floor: floor,
        outputSampleRate: 24_000,
        turnIdPrefix: "call",
        lastUtterance: lastUtterance,
        onAssistantTextAsync: (turnId, text, isFinal, token) => transcripts.WriteAsync(
            new TranscriptSegment(
                turnId,
                ICallTranscript.AssistantSpeakerId,
                agentDisplayName,
                text,
                isFinal,
                clock.GetUtcNow(),
                SenderIdentity: agentIdentity),
            token),
        onAssistantReplyFinalAsync: onAssistantReplyFinalAsync);

    public bool IsSpeaking => _coordinator.IsSpeaking;

    public void NoteHeardText(string heard, string? speakerId = null)
        => _coordinator.NoteHeardText(heard, speakerId);

    public FloorTransition Interrupt() => _coordinator.Interrupt();

    public Task InterruptAndNotifyAsync(CancellationToken ct) => _coordinator.InterruptAndNotifyAsync(ct);

    public Task RunAsync(CancellationToken ct)
    {
        _ = roomId;
        return _coordinator.RunAsync(ct);
    }

    internal static Task SendCancelSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
        => VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, null, 0, logger, ct);

    internal static Task SendCancelAndTruncateSafeAsync(
        IRealtimeClientSession session, string? interruptedItemId, int playedAudioMs, ILogger logger, CancellationToken ct)
        => VoiceRealtimeSessionCommands.SendCancelAndTruncateSafeAsync(session, interruptedItemId, playedAudioMs, logger, ct);

    internal static Task SendCreateResponseSafeAsync(IRealtimeClientSession session, ILogger logger, CancellationToken ct)
        => VoiceRealtimeSessionCommands.SendCreateResponseSafeAsync(session, logger, ct);

    internal static Task SendUserPromptAndCreateResponseSafeAsync(
        IRealtimeClientSession session, string prompt, ILogger logger, CancellationToken ct)
        => VoiceRealtimeSessionCommands.SendUserPromptAndCreateResponseSafeAsync(session, prompt, logger, ct);

    internal static bool IsBargeInSignal(RealtimeServerMessage message)
        => VoiceRealtimeSessionCommands.IsBargeInSignal(message);
}
