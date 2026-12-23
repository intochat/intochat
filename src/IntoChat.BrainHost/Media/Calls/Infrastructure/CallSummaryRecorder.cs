using IntoChat.Chat;
using IntoChat.Modules.AI.Calls.Application;
using IntoChat.Modules.AI.Calls.Domain;
using IntoChat.Modules.AI.Conversations;
using IntoChat.Modules.AI.Voice;
using IntoChat.Modules.Apps;
using IntoChat.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.Modules.AI.Calls.Infrastructure;

internal static partial class CallSummaryRecorder
{
    public static async Task PostVoiceSessionSummaryAsync(
        ChatThreadHandle conversation, CallRecord callRecord, Voice.CallTranscriptLine[] lines, string hostBrainId,
        string conversationId, DateTimeOffset startedAt, TimeProvider clock, CallRecordRecorder? recordRecorder, ILogger logger)
    {
        var elapsed = clock.GetElapsedTime(callRecord.Started);
        var endedAt = clock.GetUtcNow();
        var callId = $"voice-call-{callRecord.Started}";
        try
        {
            var assistantName = await ResolveAssistantNameAsync(conversation).ConfigureAwait(false);
            if (callRecord.BuildSummary(callId, elapsed, endedAt, assistantName) is { } summary)
            {
                await conversation.PostCallSummaryAsync(summary, callId).ConfigureAwait(false);
            }

            if (recordRecorder is not null && lines.Length > 0 && !string.IsNullOrWhiteSpace(hostBrainId))
            {
                var p = new CallRecordParticipantDto(hostBrainId, hostBrainId, hostBrainId, CallRecordParticipantDto.RoleHost);
                var mapped = lines.Select(static l => new CallTranscriptLine(l.TurnId, l.SpeakerId, l.SpeakerName, l.Text, l.At, l.IsFinal)).ToArray();
                await recordRecorder.RecordAsync(
                    new BrainId(hostBrainId), callId, conversationId, "voice", startedAt, endedAt, [p], mapped,
                    $"Voice call · {Math.Max(1, (int)Math.Round(elapsed.TotalSeconds))} s", hostBrainId, CancellationToken.None).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is not OperationCanceledException) { WarnPostSummaryFailed(logger, ex); }
    }

    private static async Task<string> ResolveAssistantNameAsync(ChatThreadHandle conversation)
    {
        var view = await conversation.ReadAsync().ConfigureAwait(false);
        var agent = view.Entries.OfType<Said>().LastOrDefault(static s => s.By is IntoChat.Chat.Participant.Assistant)?.Sender?.DisplayName;
        return string.IsNullOrWhiteSpace(agent) ? "Assistant" : agent;
    }

    public static async Task PostLiveKitSummaryAsync(
        ChatThreadHandle conversation, BrainId hostBrain, CallId roomId, string conversationId, bool videoEnabled,
        string assistantName, CallRecord callRecord, ICallTranscript transcript, INeuronProxies neuronProxies,
        string hostAccount, IReadOnlyDictionary<string, string>? observedHumans, TimeProvider clock, CallRecordRecorder? recordRecorder, ILogger logger)
    {
        try
        {
            var lines = await transcript.Read(0, 2_000, CancellationToken.None).ConfigureAwait(false);
            if (lines.Length == 0) { return; }

            var elapsed = clock.GetElapsedTime(callRecord.Started);
            var endedAt = clock.GetUtcNow();
            var mode = videoEnabled ? "video" : "voice";
            var draft = callRecord.BuildSummary(roomId.Value, elapsed, endedAt, assistantName, mode);
            if (draft is null) { return; }

            var summary = draft with { Transcript = [.. lines.Select(static l => new CallTranscriptLineDto(l.Speaker, l.Text, l.At, l.SpeakerId))] };
            await conversation.PostCallSummaryAsync(summary, $"livekit-call-{roomId.Value}-{callRecord.Started}").ConfigureAwait(false);
            if (recordRecorder is null) { return; }

            await SaveLiveKitArchiveAsync(
                hostBrain, roomId, conversationId, mode, videoEnabled, elapsed, endedAt,
                lines, neuronProxies, hostAccount, observedHumans, recordRecorder).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger.LogDebug(ex, "Failed to post LiveKit call summary for room {RoomId}.", roomId.Value);
        }
    }

    private static async Task SaveLiveKitArchiveAsync(
        BrainId hostBrain, CallId roomId, string conversationId, string mode, bool videoEnabled,
        TimeSpan elapsed, DateTimeOffset endedAt, CallTranscriptLine[] lines, INeuronProxies neuronProxies,
        string hostAccount, IReadOnlyDictionary<string, string>? observedHumans, CallRecordRecorder recordRecorder)
    {
        var room = await neuronProxies.Get<ICallRoom>(ICallRoom.IdOf(hostBrain, roomId.Value)).GetSnapshotAsync(CancellationToken.None).ConfigureAwait(false);
        var label = videoEnabled ? "Video call" : "Voice call";
        await recordRecorder.RecordAsync(
            hostBrain, roomId.Value, conversationId, mode, endedAt - elapsed, endedAt,
            LiveKitRoomParticipantTracker.BuildRecordParticipants(room, hostBrain, hostAccount, observedHumans),
            lines, $"{label} · {Math.Max(1, (int)Math.Round(elapsed.TotalSeconds))} s", hostAccount, CancellationToken.None).ConfigureAwait(false);
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "posting the voice call summary into the conversation")]
    private static partial void WarnPostSummaryFailed(ILogger logger, Exception exception);
}
